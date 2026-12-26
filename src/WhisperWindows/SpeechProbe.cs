using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WhisperWindows;

// Only the fixed, non-personal English probe has a known reference. File tests
// remain speed-only and never store the transcript, even in session history.
internal sealed record SpeechProbe(int Edits,int Words)
{
    internal const string Script="Please send the revised budget to the team by Friday. "+
        "We agreed to review the next steps after the morning meeting.";

    internal static bool IsEnglish(string languageIds) =>
        int.TryParse(languageIds.Split(';')[0],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out int lang)
        && (lang & 0x3ff)==9;

    internal static float[] Samples(byte[] pcm)
    {
        if(pcm.Length is <64000 or >960000 || pcm.Length%2!=0) throw new InvalidDataException();
        ReadOnlySpan<short> input=MemoryMarshal.Cast<byte,short>(pcm);
        var result=new float[input.Length];
        for(int i=0;i<input.Length;i++) result[i]=input[i]/32768f;
        return result;
    }

    internal string Result=>$"{Edits} word {(Edits==1?"edit":"edits")} against {Words} words";
    internal static SpeechProbe Score(string recognized)
    {
        static string[] Tokens(string text)=>Regex.Matches(text.ToLowerInvariant(),@"[\p{L}\p{N}]+")
            .Select(m=>m.Value).ToArray();
        var reference=Tokens(Script);
        var row=Enumerable.Range(0,reference.Length+1).ToArray();
        foreach(var word in Tokens(recognized))
        {
            int diagonal=row[0]++;
            for(int i=1;i<row.Length;i++)
            {
                int above=row[i];
                row[i]=Math.Min(Math.Min(above,row[i-1])+1,diagonal+(reference[i-1]==word ? 0 : 1));
                diagonal=above;
            }
        }
        return new(row[^1],reference.Length);
    }
}
