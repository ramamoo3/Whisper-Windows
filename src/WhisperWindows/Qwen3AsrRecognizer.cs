using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WhisperWindows;

// The server owns the model. This adapter has no word clock. Every result
// covers the real PCM interval sent to the server, including its VAD padding.
internal sealed class Qwen3AsrRecognizer(HttpClient client,string alias,string language,bool cpu,
    Action<string>? detected=null) : ISpeechRecognizer
{
    public bool CoarseTiming=>true;
    public void Dispose() { }

    internal static int Budget(int samples)=>Math.Clamp(32+(int)Math.Ceiling(10d*samples/16000),64,232);

    internal static byte[] Wave(float[] samples)
    {
        using var data=new MemoryStream(44+samples.Length*2);
        using var writer=new BinaryWriter(data);
        writer.Write("RIFF"u8);
        writer.Write(36+samples.Length*2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(16000);
        writer.Write(32000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(samples.Length*2);
        foreach(float x in samples) writer.Write((short)Math.Round(Math.Clamp(x,-1,1)*32767));
        return data.ToArray();
    }

    internal static object Request(float[] samples,string model,string language)
    {
        List<object> messages=[new {role="user",content=new[]{new {type="input_audio",
            input_audio=new {format="wav",data=Convert.ToBase64String(Wave(samples))}}}}];
        // b13146 continues a final assistant message. The bundled template
        // consumes a language name before <asr_text>, not a Whisper code.
        if(language!="auto")
        {
            string name=CultureInfo.GetCultureInfo(language).EnglishName.Split(" (")[0];
            messages.Add(new {role="assistant",content="language "+name+"<asr_text>"});
        }
        return new {model,messages,temperature=0,max_tokens=Budget(samples.Length),language=language=="auto"?null:language};
    }

    internal static string TrimLoop(string text)
    {
        // Require four consecutive copies of a multi-word phrase or eight
        // identical tokens. Only remove a repetitive tail.
        var tokens=Regex.Matches(text,@"\S+");
        for(int n=1;n<=Math.Min(16,tokens.Count/4);n++)
        {
            int start=tokens.Count-n;
            while(start>=n && Enumerable.Range(0,n).All(j=>string.Equals(
                tokens[start+j].Value,tokens[start-n+j].Value,StringComparison.OrdinalIgnoreCase))) start-=n;
            if((tokens.Count-start)/n>=(n==1?8:4)) return text[..tokens[start+n-1].Index]+tokens[start+n-1].Value;
        }
        // Also catch scripts without whitespace and repeated punctuation.
        return Regex.Replace(text,@"([^\s]{2,16}?)\1{5,}\z","$1",RegexOptions.None,TimeSpan.FromMilliseconds(100));
    }

    internal static (string Text,string? Language) Parse(JsonElement response)
    {
        var choice=response.GetProperty("choices")[0];
        var message=choice.GetProperty("message");
        string text=message.GetProperty("content").GetString()?.Trim()??"";
        string? label=null;
        if(message.TryGetProperty("reasoning_content",out var reasoning) && reasoning.ValueKind==JsonValueKind.String)
        {
            var match=Regex.Match(reasoning.GetString()!.Trim(),@"(?i)^language\s+([\p{L} -]{1,48})$");
            if(match.Success) label=match.Groups[1].Value;
        }
        text=Regex.Replace(text,@"(?is)^\s*<think>.*?</think>\s*","");
        var header=Regex.Match(text,@"(?i)^(?:language\s+([\p{L} -]{1,48}))?(?:<asr_text>|\r?\n)\s*");
        if(header.Success)
        {
            if(header.Groups[1].Success) label=header.Groups[1].Value;
            text=text[header.Length..];
        }
        if(Regex.IsMatch(text,@"(?i)<(?:\||/?think|asr_text)|^language\s+[\p{L}-]+$"))
            throw new InvalidDataException("Unexpected Qwen3-ASR response. Try Whisper for this recording.");
        text=Regex.Replace(text,@"\s+"," ").Trim();
        string cleaned=TrimLoop(text);
        if(choice.GetProperty("finish_reason").GetString()!="stop" && text==cleaned)
            throw new InvalidDataException("Qwen3-ASR reached its output limit. Try Whisper for this recording.");
        return (cleaned,label);
    }

    public async Task<List<SpeechSegment>> Decode(float[] samples,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(samples.Length==0 || !samples.AsSpan().ContainsAnyExceptInRange(-.00001f,.00001f)) return [];
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            using var response=await client.PostAsJsonAsync("chat/completions",Request(samples,alias,language),deadline.Token);
            if(!cpu && !response.IsSuccessStatusCode && ((int)response.StatusCode>=500 ||
                Regex.IsMatch(await response.Content.ReadAsStringAsync(deadline.Token),@"(?i)out.of.(device.)?memory|failed to allocate|\bOOM\b")))
                throw new Notes.BackendFailure(new HttpRequestException("GPU allocation failed."));
            response.EnsureSuccessStatusCode();
            var result=Parse(await response.Content.ReadFromJsonAsync<JsonElement>(deadline.Token));
            if(result.Language!=null) detected?.Invoke(result.Language);
            return result.Text.Length==0 ? [] : [new(0,samples.Length/16000d,result.Text,[])];
        }
        catch(Exception ex) when(!cpu && !token.IsCancellationRequested &&
            ex is HttpRequestException {StatusCode:null} or HttpIOException or OperationCanceledException)
        { throw new Notes.BackendFailure(ex); }
        catch(OperationCanceledException) when(!token.IsCancellationRequested)
        { throw new TimeoutException("Qwen3-ASR timed out. Try a different meeting model in Settings."); }
    }
}
