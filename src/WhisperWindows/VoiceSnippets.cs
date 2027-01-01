using System.Text.RegularExpressions;
using System.Windows;

namespace WhisperWindows;

// A snippet is plain text, never an executable command. Only match the whole
// recognition result, before cleanup, spoken edits or spelling substitutions.
internal static class VoiceSnippets
{
    private const int Limit=64;
    private static readonly StringComparer Comparer=StringComparer.OrdinalIgnoreCase;

    private static string Key(string phrase)
    {
        string text=phrase.Trim();
        if(text.Length!=0 && text[^1] is '.' or '!' or '?' or '。' or '！' or '？' or '।' or '؟')
            text=text[..^1].TrimEnd();
        return Regex.Replace(text.Replace('’','\''),@"\p{Zs}+"," ");
    }

    private static bool ValidTrigger(string text) =>
        text.Length is >=4 and <=64 && Regex.IsMatch(text,@"\A[\p{L}\p{M}\p{N} '-]+\z") &&
        text.Count(char.IsLetter)>=3;

    private static bool ValidBody(string? text) =>
        text is {Length:>0 and <=4096} && !string.IsNullOrWhiteSpace(text) &&
        !text.Any(c=>char.IsControl(c) && c is not ('\r' or '\n'));

    // Recreate the case-insensitive index after JSON deserialization. Ambiguous
    // or corrupt local data must never activate a different expansion.
    internal static Dictionary<string,string> Load(Dictionary<string,string>? saved)
    {
        var result=new Dictionary<string,string>(Comparer);
        if(saved is not {Count:<=Limit}) return result;
        foreach(var (trigger,body) in saved)
        {
            if(!ValidTrigger(trigger) || trigger!=Key(trigger) || !ValidBody(body) ||
               !result.TryAdd(trigger,body)) return new(Comparer);
        }
        return result;
    }

    internal static string? Prepare(Dictionary<string,string> current,string? editing,string trigger,string body,
        out Dictionary<string,string> updated)
    {
        updated=new(current,Comparer);
        var phrase=Key(trigger);
        if(!ValidTrigger(phrase)) return "Use 4–64 characters with at least three letters. Spaces, numbers, hyphens and apostrophes are OK.";
        if(!ValidBody(body)) return "Enter up to 4,096 characters of plain text without tabs or control characters.";
        if(editing!=null) updated.Remove(editing);
        if(updated.Count>=Limit) return "Delete a snippet before adding another.";
        if(!updated.TryAdd(phrase,body)) return "That phrase is already in use. Choose another phrase or edit the saved snippet.";
        return null;
    }

    internal static (string Text,bool IsSnippet) Format(string raw,MainWindow.UserSettings settings,string? language=null)
    {
        if(settings.Snippets.Count>0 && settings.Snippets.TryGetValue(Key(raw),out var expansion))
            return (expansion,true);
        var text=TextRules.Cleanup(raw,settings.CleanupLevel,language);
        text=SpokenText.Apply(text,settings.SpokenLists,settings.SmartFormat,settings.SmartEdit,language);
        return (new TextRules(settings.Spellings).Correct(text),false);
    }

}

public partial class MainWindow
{
    private string? _editingSnippet;

    private void RefreshSnippets()
    {
        var phrases=_settings.Snippets.Keys;
        SnippetFilterRow.Visibility=phrases.Count>6 ? Visibility.Visible : Visibility.Collapsed;
        var query=phrases.Count>6 ? SnippetFilter.Text.Trim() : "";
        var found=phrases.Where(key=>key.Contains(query,StringComparison.OrdinalIgnoreCase))
                         .Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
        SnippetList.ItemsSource=found;
        SnippetCount.Text=phrases.Count==0 ? "No snippets yet" : found.Length==0 ? "No matching phrases" :
            query.Length==0 ? $"Saved phrases · {phrases.Count}" : $"Matches · {found.Length} of {phrases.Count}";
    }

    private void SnippetFilter_Changed(object sender,System.Windows.Controls.TextChangedEventArgs e)
    {
        SnippetStatus.Text="";
        RefreshSnippets();
    }

    private void EditSnippet_Click(object sender,RoutedEventArgs e)
    {
        _editingSnippet=sender==NewSnippet ? null : (sender as FrameworkElement)?.DataContext as string;
        SnippetStatus.Text="";
        SnippetPhrase.Text=_editingSnippet??"";
        SnippetBody.Text=_editingSnippet==null ? "" : _settings.Snippets[_editingSnippet];
        SaveSnippet.Content=_editingSnippet==null ? "Save snippet" : "Save changes";
        SnippetBrowse.Visibility=Visibility.Collapsed;
        SnippetEditor.Visibility=Visibility.Visible;
        DictionaryPage.ScrollToTop();
        SnippetPhrase.Focus();
    }

    private void CloseSnippetEditor()
    {
        _editingSnippet=null;
        // Keep Ctrl+Z useful during editing without exposing a previous body
        // to someone opening a new snippet later in the session.
        SnippetPhrase.IsUndoEnabled=SnippetBody.IsUndoEnabled=false;
        SnippetPhrase.Clear();
        SnippetBody.Clear();
        SnippetPhrase.IsUndoEnabled=SnippetBody.IsUndoEnabled=true;
        SnippetEditor.Visibility=Visibility.Collapsed;
        SnippetBrowse.Visibility=Visibility.Visible;
        DictionaryPage.ScrollToTop();
        NewSnippet.Focus();
    }

    private void CancelSnippet_Click(object sender,RoutedEventArgs e)
    {
        CloseSnippetEditor();
        SnippetStatus.Text="";
    }

    private bool StoreSnippets(Dictionary<string,string> updated,string message)
    {
        var previous=_settings.Snippets;
        _settings.Snippets=updated;
        if(!SaveSettings())
        {
            _settings.Snippets=previous;
            SnippetStatus.Text="Could not save snippets. Your previous snippets are unchanged.";
            return false;
        }
        SnippetFilter.Clear();
        RefreshSnippets();
        SnippetStatus.Text=message;
        return true;
    }

    private void SaveSnippet_Click(object sender,RoutedEventArgs e)
    {
        var error=VoiceSnippets.Prepare(_settings.Snippets,_editingSnippet,SnippetPhrase.Text,SnippetBody.Text,out var updated);
        if(error!=null) SnippetStatus.Text=error;
        else if(StoreSnippets(updated,"Saved. Say the phrase on its own to insert your text.")) CloseSnippetEditor();
        SnippetStatus.BringIntoView();
    }

    private async void DeleteSnippet_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not FrameworkElement {DataContext:string phrase} ||
            !await ConfirmAsync("Delete snippet?",$"Remove “{phrase}” and its saved text from this PC?","Delete") || _closing) return;
        var updated=new Dictionary<string,string>(_settings.Snippets,StringComparer.OrdinalIgnoreCase);
        updated.Remove(phrase);
        StoreSnippets(updated,"Snippet deleted.");
        SnippetStatus.BringIntoView();
    }

    private async void CopySnippet_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not FrameworkElement {DataContext:string phrase} ||
           !_settings.Snippets.TryGetValue(phrase,out var body) || _state==State.Processing) return;
        SnippetStatus.Text=await TryCopyAsync(body,CancellationToken.None) ? "Snippet copied." : "Could not verify clipboard text. Try Copy again.";
        SnippetStatus.BringIntoView();
    }
}
