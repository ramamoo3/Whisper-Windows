using WhisperWindows;

internal static class SummarySpeechChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const string header="# Meeting\nRecorded in Berlin\n## My notes\n- [00:00:02] personal bookmark";
        const string transcript="\n## Transcript\n[00:00:03] PC · Sam: raw audio\n## Summary\nfake summary";
        var note=Notes.WithDraft(header+transcript,"""
            ## Attendees
            Mic · Taylor, PC · Sam
            ## Summary
            **agreed** · Release version 3.5 [E2 00:00:02 PC · Sam; E3 00:00:04 Mic · Taylor]
            ## Key discussion points
            - **Open question** · Which region? [E4 00:00:05 PC · Sam]
            ## Action items
            - Check the logs · Owner: PC · Sam · Due: Friday [E5 00:00:06 PC · Sam]
            """);
        var speech=SummarySpeech.Extract(note.Replace("\n","\r\n"));
        foreach(string label in new[]{"Speaker 1","Rae"})
        {
            var tasks=SummarySpeech.Sections(NoteSharingChecks.TwinOwners(label).Replace("\n","\r\n")).Last();
            check(tasks.Title=="Action items" && tasks.Text.Contains($"Owner: Mic, {label}, Due: Friday.") &&
                tasks.Text.Contains($"Owner: PC, {label}, Due: Friday.") && !tasks.Text.Contains("[E"),
                "read-aloud distinguishes matching owners on different tracks · "+label);
        }
        check(speech=="Summary.\nagreed, Release version 3.5.\nKey discussion points.\nOpen question, Which region?\nAction items.\nCheck the logs, Owner: Sam, Due: Friday.",
            "speech reads decisions, questions and assigned tasks without attendees, annotations, citations or transcript");

        var edited=note.Replace("Release version 3.5","Older edited draft");
        var regenerated=Notes.WithDraft(edited,"""
            ## Source excerpts
            Summary unavailable. Check the transcript for missing topics.
            “Enviar el informe.” [E12 00:00:12 File · Speaker 1]
            ## Introductions to review
            - “I'm Casey.” [E13 00:00:13 File · Speaker 1]
            ## Decisions to review
            - [00:00:15] File · “We'll wait.”
            ## Questions to review
            - “Is there a delay?” [E14 00:00:16 File · overlap]
            ## Action items and reminders
            - “Call on Monday.” [E15 00:00:17 File]
            """);
        check(SummarySpeech.Extract(regenerated)=="Source excerpts.\nEnviar el informe.\nDecisions to review.\nWe'll wait.\nQuestions to review.\nIs there a delay?\nAction items and reminders.\nCall on Monday.",
            "speech chooses only the newest source excerpt draft and strips old and new references");
        check(SummarySpeech.Extract(header+transcript)=="" && SummarySpeech.Extract("## Action items\nPersonal to-do")=="" &&
              SummarySpeech.Extract("## Summary\n## Action items\nNo verified action items.")=="" &&
              SummarySpeech.Extract(note.Replace("<!-- /whisper-draft -->",""))=="",
            "speech stays unavailable without a summary or when a managed draft is incomplete");

        const string legacy="""
            ## Key takeaways
            - Read [the plan](https://example.invalid) by Friday.
            ~~~
            hidden code
            ~~~
            <!--
            hidden metadata
            -->
            ## Private
            internal only
            ## Summary
            東京で会いましょう。 [E2]
            ## Key discussion points
            No additional verified points.
            ## Action items
            - [ ] **Review** the <em>report</em>
            _Draft · Verify names and commitments against the transcript._
            extra metadata
            """;
        check(SummarySpeech.Extract(legacy+transcript)=="Key takeaways.\nRead the plan by Friday.\nSummary.\n東京で会いましょう。\nAction items.\nReview the report.",
            "speech handles legacy Markdown, omits empty sections and never follows URLs or speaks markup");
        check(SummarySpeech.Extract("## My notes\n## Action items\nPrivate\n## Summary\nS1 proposed Gemma E2B. E6\n### Transcript\n## Action items\nPrivate")==
            "Summary.\na speaker proposed Gemma E2B.","speech omits raw IDs and tasks outside summary boundaries");

        var sections=SummarySpeech.Sections(regenerated);
        check(sections.Select(s=>s.Title).SequenceEqual(["Source excerpts","Decisions to review","Questions to review","Action items and reminders"]) &&
              sections[^1].Text=="Action items and reminders.\nCall on Monday.",
              "per-section playback isolates only the latest verified actions and reminders");
        var japanese=string.Concat(Enumerable.Repeat("東京で会いましょう。",600));
        var longText="## Summary\n"+new string('A',1189)+"📓"+japanese+"\n"+string.Concat(Enumerable.Repeat("Agenda item. ",520))+transcript;
        var section=SummarySpeech.Sections(longText).Single();
        var parts=section.Parts();
        check(parts.Length>6 && string.Concat(parts)==section.Text && !section.Text.Contains("raw audio") &&
              parts.All(part=>part.Length is >0 and <=SummarySpeech.Section.MaxPart && !char.IsHighSurrogate(part[^1]) && !char.IsLowSurrogate(part[0])),
              "large multilingual summaries preserve every character in bounded parts");
        check(SummarySpeech.Sections("## Summary\nStatus.\n## Action items\nNo verified action items.").Single().Title=="Summary",
              "empty actions have no playback control");
    }
}
