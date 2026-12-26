using System.IO;

namespace WhisperWindows;

// One in-memory history shared by Library and the reader. Never write a second
// archive of private meeting data. Adjacent steps share their common snapshot.
internal sealed class TranscriptHistory
{
    internal sealed record Spelling(string Heard,string Replacement);
    internal sealed record Step(string Before,string After,Spelling? Learned);
    private readonly List<Step> steps=[];
    private int cursor;
    internal string? Path { get; private set; }

    internal void Clear()
    {
        steps.Clear();
        Path=null;
        cursor=0;
    }

    internal Step? Next(string path,string text,bool redo)
    {
        int index=redo ? cursor : cursor-1;
        if(Path!=path || index<0 || index>=steps.Count) return null;
        var step=steps[index];
        return (redo ? step.Before : step.After)==text ? step : null;
    }

    internal void Record(string path,string before,string after,Spelling? learned)
    {
        if(Next(path,before,false)==null && Next(path,before,true)==null) Clear();
        Path=path;
        steps.RemoveRange(cursor,steps.Count-cursor);
        steps.Add(new(cursor==0 ? before : steps[^1].After,after,learned));
        // Retain the latest operation even for an unusually large transcript.
        while(steps.Count>1 && (steps.Count>24 ||
              steps.Sum(s=>(long)s.Before.Length)+after.Length>4_000_000))
            steps.RemoveAt(0);
        cursor=steps.Count;
    }

    internal void Advance(bool redo,bool keepRule)
    {
        int index=redo ? cursor : cursor-1;
        if(!keepRule) steps[index]=steps[index] with { Learned=null };
        cursor+=redo ? 1 : -1;
    }
}

public partial class MainWindow
{
    private readonly TranscriptHistory _edits=new();
    internal bool CanRestoreEdit(Entry entry,string text,bool redo) =>
        _edits.Next(entry.Path,text,redo)!=null;

    internal string? ExistingRule(string heard) =>
        _settings.Spellings.FirstOrDefault(p=>p.Key.Equals(heard,StringComparison.OrdinalIgnoreCase)).Value;

    // A Dictionary update is an explicit second effect of a correction. Never
    // replace another spelling or undo a later independent Dictionary edit.
    private bool ApplyRule(TranscriptHistory.Spelling rule,bool add)
    {
        var words=new Dictionary<string,string>(_settings.Spellings,StringComparer.OrdinalIgnoreCase);
        if(add)
        {
            if(!words.TryAdd(rule.Heard,rule.Replacement) || !TextRules.Valid(words)) return false;
        }
        else if(!words.Remove(rule.Heard,out var value) || value!=rule.Replacement) return false;
        return SaveRules(words,add ? "Learned from a meeting." : "Spelling removed by Undo.");
    }

    internal async Task<(string Text,string Status)> CommitTranscript(Entry entry,string snapshot,string updated,
        string status,TranscriptHistory.Spelling? learn=null)
    {
        if(updated==snapshot) throw new ArgumentException("Choose a different speaker or spelling.");
        if(learn!=null && ExistingRule(learn.Heard) is string current)
        {
            if(current!=learn.Replacement)
                throw new ArgumentException($"Dictionary already uses “{current}”. Choose Replace once or change the rule in Dictionary.");
            learn=null;
            status="Replaced once. Dictionary already has this spelling.";
        }
        updated=Notes.FlagSummary(updated);
        await SaveNoteEdit(entry,snapshot,updated);
        if(learn!=null)
        {
            if(ApplyRule(learn,true)) status="Replaced once and added to Dictionary.";
            else { learn=null; status="Text saved. Could not add the spelling. Check Dictionary and available space."; }
        }
        _edits.Record(entry.Path,snapshot,updated,learn);
        return (updated,status);
    }

    internal async Task<(string Text,string Status)> RestoreEdit(Entry entry,string snapshot,bool redo)
    {
        var step=_edits.Next(entry.Path,snapshot,redo) ?? throw new IOException("Reopen the latest note before editing.");
        var updated=redo ? step.After : step.Before;
        await SaveNoteEdit(entry,snapshot,updated);
        bool ruleOk=step.Learned==null || ApplyRule(step.Learned,redo);
        _edits.Advance(redo,ruleOk);
        var status=redo ? "Edit restored." : "Edit undone.";
        if(!ruleOk) status+=" Dictionary unchanged. Check the spelling separately.";
        else if(step.Learned!=null) status+=redo ? " Spelling restored." : " Learned spelling removed.";
        return (updated,status);
    }

    internal void RefreshPreview(Entry entry,string text)
    {
        if(Files.SelectedItems.Count==1 && Files.SelectedItem is Entry visible && visible.Path==entry.Path)
        {
            CloseReview();
            ShowNote(text,true);
        }
    }
}
