using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WhisperWindows;

// Runs Cohere Transcribe 2 through the private llama.cpp server. The converted
// weights have no alignment head, so each result covers its whole audio chunk.
internal sealed class CohereLargeSpeech(HttpClient client,string alias,string language,bool cpu) : ISpeechRecognizer
{
    public bool CoarseTiming=>true;
    public void Dispose() { }

    internal static int Budget(int samples)=>Math.Clamp(48+(int)Math.Ceiling(14d*samples/SpeechChunk.Rate),96,448);

    internal static MultipartFormDataContent Request(float[] samples,string model,string language)
    {
        var audio=new ByteArrayContent(Qwen3AsrRecognizer.Wave(samples));
        audio.Headers.ContentType=new MediaTypeHeaderValue("audio/wav");
        var form=new MultipartFormDataContent();
        form.Add(new StringContent(model),"model");
        // An empty language asks the model to detect it.
        form.Add(new StringContent(language=="auto" ? "" : language),"language");
        form.Add(new StringContent("0"),"temperature");
        form.Add(new StringContent("json"),"response_format");
        form.Add(new StringContent(Budget(samples.Length).ToString(CultureInfo.InvariantCulture)),"max_tokens");
        form.Add(audio,"file","audio.wav");
        return form;
    }

    internal static string Parse(JsonElement response,int budget)
    {
        string raw=Regex.Replace(response.GetProperty("text").GetString()??"",@"\s+"," ").Trim();
        string text=Qwen3AsrRecognizer.TrimLoop(raw);
        // The endpoint reports token use instead of a finish reason.
        bool full=response.TryGetProperty("usage",out var usage) && usage.TryGetProperty("output_tokens",out var used) &&
            used.GetInt32()>=budget;
        if(full && text==raw)
            throw new InvalidDataException("Cohere Transcribe 2 reached its output limit. Try another meeting model for this recording.");
        return text;
    }

    public async Task<List<SpeechSegment>> Decode(float[] samples,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(samples.Length==0 || !samples.AsSpan().ContainsAnyExceptInRange(-.00001f,.00001f)) return [];
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            using var form=Request(samples,alias,language);
            using var response=await client.PostAsync("audio/transcriptions",form,deadline.Token);
            if(!cpu && !response.IsSuccessStatusCode && ((int)response.StatusCode>=500 ||
                Regex.IsMatch(await response.Content.ReadAsStringAsync(deadline.Token),@"(?i)out.of.(device.)?memory|failed to allocate|\bOOM\b")))
                throw new Notes.BackendFailure(new HttpRequestException("GPU allocation failed."));
            response.EnsureSuccessStatusCode();
            string text=Parse(await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token),Budget(samples.Length));
            return text.Length==0 ? [] : [new(0,samples.Length/(double)SpeechChunk.Rate,text,[])];
        }
        catch(Exception ex) when(!cpu && !token.IsCancellationRequested &&
            ex is HttpRequestException {StatusCode:null} or HttpIOException or OperationCanceledException)
        { throw new Notes.BackendFailure(ex); }
        catch(OperationCanceledException) when(!token.IsCancellationRequested)
        { throw new TimeoutException("Cohere Transcribe 2 timed out. Try a different meeting model in Settings."); }
    }
}
