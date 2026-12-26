using System.Text;
using WhisperWindows;

internal static class ExportChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const string note="""
            # Meeting
            ## My notes
            [00:00:01] PC: private annotation
            ## Summary
            private draft
            ## Transcript

            [00:00:05] File · overlap: <b>A & B</b> --> {\i1}ok
            [00:00:02] Mic · Li Wei: First
            [00:00:02] PC · Speaker 2: Second
            [00:99:99] File: invalid
            [00:00:09] PC:
            [00:00:13] File: Last
            ## Private notes
            [00:00:16] PC: private footer
            """;
        var text=TranscriptExport.Format(note,".TXT");
        check(text.Omitted==2 && !text.Text.Contains("private") && text.Text.Contains(@"<b>A & B</b> --> {\i1}ok") &&
              text.Text.Contains("[00:00:02] Mic · Li Wei: First") && text.Text.Contains("[00:00:13] File: Last"),
              "TXT keeps literal transcript text, source labels and names while excluding summary, annotations, footer and invalid rows");
        var srt=TranscriptExport.Format(note.ReplaceLineEndings("\r\n"),".srt").Text.ReplaceLineEndings("\n");
        check(srt.StartsWith("1\n00:00:02,000 --> 00:00:04,400\nMic · Li Wei: First\nPC · Speaker 2: Second\n\n2\n00:00:05,000") &&
              srt.Contains("\n3\n00:00:13,000 --> 00:00:15,400\nFile: Last\n\n"),
              "SRT uses numbered chronological cues with stable simultaneous speakers and bounded last cue");
        var vtt=TranscriptExport.Format(note,".vtt").Text.ReplaceLineEndings("\n");
        check(vtt.StartsWith("WEBVTT\n\n1\n00:00:02.000 --> 00:00:04.400\n") &&
              vtt.Contains(@"File · overlap: &lt;b&gt;A &amp; B&lt;/b&gt; --&gt; &#123;\i1}ok") &&
              !vtt.Contains("private") && !vtt.Contains("invalid") && vtt.Split("-->").Length==4,
              "WebVTT header, dot fractions and escaped cue markup keep transcript text out of metadata");
        string close=TranscriptExport.Format(Notes.Divider+"[24:01:58] File: One\n[24:01:59] Mic: Two",".vtt").Text;
        check(close.Contains("24:01:58.000 --> 24:01:59.000") && close.Contains("24:01:59.000 --> 24:02:01.400"),
              "adjacent subtitle cues do not overlap or wrap at 24 hours");
        string longText=string.Concat(Enumerable.Repeat("📖你好",60));
        var split=TranscriptExport.Format(Notes.Divider+"[00:00:00] File: "+longText,".srt").Text;
        check(split.Split("-->").Length==4 &&
              string.Concat(split.Split('\n').Where(s=>s.StartsWith("File: ")).Select(s=>s[6..].Trim()))==longText &&
              !split.Contains('\uFFFD'),"split long unspaced subtitles without losing Unicode text");

        var root=Directory.CreateTempSubdirectory("WhisperExport-");
        try
        {
            var original=Path.Combine(root.FullName,"original.md");
            File.WriteAllText(original,note);
            var target=Path.Combine(root.FullName,"new.vtt");
            static bool Refused(string content,string path)
            {
                try { TranscriptExport.Save(content,path); return false; }
                catch(Exception ex) when(ex is IOException or InvalidDataException) { return true; }
            }
            check(TranscriptExport.Save(note,target)==2 &&
                  File.ReadAllBytes(target).SequenceEqual(Encoding.UTF8.GetBytes(TranscriptExport.Format(note,".vtt").Text)),
                  "transcript export writes UTF-8 to a new local file");
            var before=File.ReadAllText(target);
            check(Refused(note,original) && Refused(note.Replace("First","changed"),target) &&
                  Refused(note,original+":stream.txt") && Refused("No transcript",Path.Combine(root.FullName,"empty.txt")) &&
                  Refused(note,Path.Combine(root.FullName,"script.cmd")) &&
                  File.ReadAllText(original)==note && File.ReadAllText(target)==before && root.GetFiles().Length==2,
                  "export preserves notes and prior exports, refuses alternate streams and invalid files, cleans temporary output");
        }
        finally { root.Delete(true); }
    }
}
