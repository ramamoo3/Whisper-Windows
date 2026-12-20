using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using RadioButton = System.Windows.Controls.RadioButton;

namespace WhisperWindows;

internal sealed class TextRules
{
    private readonly Dictionary<string,string> _words;
    private readonly Regex? _pattern;

    internal static bool Phrase(string? s)=>s is {Length:>0 and <=64} && s.Trim()==s &&
        Regex.IsMatch(s,@"\A[\p{L}\p{M}\p{N} .'+#&’_-]+\z") && TranscriptClipboard.HasWords(s);

    internal static bool Valid(Dictionary<string,string>? words)=>words is {Count:<=128} &&
        words.All(x=>Phrase(x.Key) && Phrase(x.Value) && x.Key!=x.Value) &&
        words.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()==words.Count;

    internal TextRules(Dictionary<string,string> words)
    {
        _words=new(words,StringComparer.OrdinalIgnoreCase);
        if(words.Count>0)
        {
            var terms=string.Join("|",words.Keys.OrderByDescending(k=>k.Length).Select(Regex.Escape));
            _pattern=new Regex(@"(?<![\w@])(?:"+terms+@")(?![\w@])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
    }
    internal string Correct(string text)=>_pattern?.Replace(text,m=>_words.GetValueOrDefault(m.Value,m.Value))??text;

    // Count each candidate once per dictation. Never add a spelling automatically.
    internal static string[] Suggest(IEnumerable<string> recent,Dictionary<string,string> known)
    {
        var skip=known.Keys.Concat(known.Values).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return recent.Take(50).SelectMany(t=>Regex.Matches(t,@"(?<=[\p{Ll},] )\p{Lu}[\p{L}’'-]{2,39}\b")
            .Select(m=>m.Value).Distinct(StringComparer.OrdinalIgnoreCase))
            .Where(w=>!skip.Contains(w)).GroupBy(w=>w,StringComparer.OrdinalIgnoreCase)
            .Where(g=>g.Count()>=2).OrderByDescending(g=>g.Count()).Take(6).Select(g=>g.Key).ToArray();
    }

    internal static string Cleanup(string text,int level)
    {
        if(level==0) return text;
        text=level==1 ? Notes.RemoveFillers(text) : Notes.Clean(text);
        if(level<3) return text;
        // Limit de-stuttering to repeated starts. Keep emphasis, numbers and negations.
        return Regex.Replace(text,@"(?i)\b(i|we|the|a|an|it|they|you|he|she)(?:,?\s+\1\b)+","$1");
    }
}

public partial class MainWindow
{
    private void Utility_Click(object sender,RoutedEventArgs e)
    {
        CancelShortcutChange();
        _search?.Cancel();
        HomePage.Visibility=SettingsPage.Visibility=LibraryPage.Visibility=AnalyticsPage.Visibility=Visibility.Collapsed;
        bool keys=sender==KeysNav;
        KeysPage.Visibility=keys?Visibility.Visible:Visibility.Collapsed;
        DocsPage.Visibility=sender==DocsNav?Visibility.Visible:Visibility.Collapsed;
        DictionaryPage.Visibility=sender==DictionaryNav?Visibility.Visible:Visibility.Collapsed;
        PageTitle.Text=keys?"Shortcuts":sender==DictionaryNav?"Dictionary":"Help & docs";
    }

    private bool _loadingPreferences;
    private void InitTextOptions()
    {
        _loadingPreferences=true;
        if(!_settings.CountUsage) _speechCosts.Clear();
        ((RadioButton)Cleanup.Children[_settings.CleanupLevel]).IsChecked=true;
        AutoCutoff.ItemsSource=Cutoffs.Select(CutoffLabel).ToArray();
        AutoCutoff.SelectedIndex=Math.Max(0,Array.IndexOf(Cutoffs,_settings.AutoCutoffMinutes));
        IdleTimeout.ItemsSource=IdleChoices.Select(CutoffLabel).ToArray();
        IdleTimeout.SelectedIndex=Math.Max(0,Array.IndexOf(IdleChoices,_settings.IdleMinutes));
        FollowCursor.IsChecked=_settings.FollowCursor;
        CompactIndicator.IsChecked=_settings.CompactIndicator;
        ApplyIndicator();
        ResetIdleTimer();
        SpokenLists.IsChecked=_settings.SpokenLists;
        SmartFormat.IsChecked=_settings.SmartFormat;
        SmartEdit.IsChecked=_settings.SmartEdit;
        LibraryPersist.IsChecked=Persist.IsChecked=_settings.Persist;
        RuleCount.Text=_settings.Spellings.Count==0 ? "No saved spellings yet" : $"Saved spellings · {_settings.Spellings.Count}";
        Rules.ItemsSource=_settings.Spellings.OrderBy(x=>x.Key).Select(x=>new Rule(x.Key,x.Value)).ToList();
        _loadingPreferences=false;
    }

    internal static readonly int[] IdleChoices=[0,1,5,10,15,30,60];

    private void IdleTimeout_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(_loadingPreferences || IdleTimeout.SelectedIndex<0) return;
        _settings.IdleMinutes=IdleChoices[IdleTimeout.SelectedIndex];
        ResetIdleTimer();
        if(!_layoutOnly && !SaveSettings()) SettingsMessage.Text="Could not save idle timeout.";
    }

    private void ApplyIndicator()
    {
        _overlay.FollowPointer=_settings.FollowCursor;
        _overlay.Compact=_settings.CompactIndicator;
        _overlay.Ribbon.Preset=_settings.CompactIndicator ? FeedbackTheme.TheOG : _preset;
        _overlay.RefreshStyle();
    }

    private void Indicator_Click(object sender,RoutedEventArgs e)
    {
        _settings.FollowCursor=FollowCursor.IsChecked==true;
        _settings.CompactIndicator=CompactIndicator.IsChecked==true;
        ApplyIndicator();
        if(!_layoutOnly && !SaveSettings()) SettingsMessage.Text="Could not save indicator options.";
    }

    internal static readonly int[] Cutoffs=[0,15,30,45,60,90,120,180,240];
    internal static string CutoffLabel(int minutes)=>minutes switch
    {
        0=>"Off",1=>"1 minute",60=>"1 hour",90=>"1 hour 30 min",_ when minutes%60==0=>$"{minutes/60} hours",_=>$"{minutes} minutes"
    };

    private void Cutoff_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(_loadingPreferences || AutoCutoff.SelectedIndex<0) return;
        _settings.AutoCutoffMinutes=Cutoffs[AutoCutoff.SelectedIndex];
        CutoffHint.Text=SaveSettings() ? "Stop and save new meetings after this time." : "Could not save this setting.";
    }

    private void Cleanup_Changed(object sender,RoutedEventArgs e)
    {
        int level=Cleanup.Children.IndexOf((RadioButton)sender);
        if(level<0) return;
        CleanupHint.Text="Dictation and meetings · "+(level switch
        {
            1=>"Remove fillers such as “um” and “uh”.",
            2=>"Remove fillers and short corrections like “Tuesday, sorry, no, Friday”.",
            3=>"Also collapse repeated starts like “I, I”. Review wording before sharing.",
            _=>"Keep fillers, corrections and repeated words."
        });
        if(_loadingPreferences) return;
        _settings.CleanupLevel=level;
        if(!SaveSettings()) CleanupHint.Text+=" Could not save this setting.";
    }

    private sealed record Rule(string Heard,string Use)
    {
        public string Label=>Heard+"  →  "+Use;
    }

    private void Suggest_Click(object sender,RoutedEventArgs e)
    {
        var candidates=TextRules.Suggest(_history.Select(x=>x.Transcript),_settings.Spellings);
        Candidates.ItemsSource=candidates;
        LearnStatus.Text=candidates.Length==0 ? "No repeated capitalized names found in this session." :
            "Select a possible mishearing and check both spellings.";
    }

    private void UseCandidate_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not FrameworkElement {DataContext:string word}) return;
        Heard.Text=word;
        Spelling.Clear();
        Spelling.Focus();
    }

    private void Teach_Click(object sender,RoutedEventArgs e)
    {
        var selected=Preview.Selection.Text.Trim();
        DictionaryNav.IsChecked=true;
        Candidates.ItemsSource=null;
        Heard.Text=TextRules.Phrase(selected)?selected:"";
        Spelling.Clear();
        LearnStatus.Text="";
        DictionaryPage.ScrollToTop();
        (Heard.Text.Length==0 ? Heard : Spelling).Focus();
    }

    private void Learn_Click(object sender,RoutedEventArgs e)
    {
        var from=Heard.Text.Trim();
        var to=Spelling.Text.Trim();
        if(!TextRules.Phrase(from) || !TextRules.Phrase(to) || from==to)
        {
            LearnStatus.Text="Enter two different short spellings using letters, numbers or name punctuation.";
            return;
        }
        var words=new Dictionary<string,string>(_settings.Spellings,StringComparer.OrdinalIgnoreCase);
        if(words.Count>=128 && !words.ContainsKey(from)) { LearnStatus.Text="Forget a spelling before adding another."; return; }
        words.Remove(from);
        words.Add(from,to);
        if(SaveRules(words,"Learned for future recordings.")) { Heard.Clear(); Spelling.Clear(); }
    }

    private void Forget_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not FrameworkElement { DataContext:Rule rule }) return;
        var words=new Dictionary<string,string>(_settings.Spellings);
        words.Remove(rule.Heard);
        SaveRules(words,"Spelling forgotten.");
    }

    private bool SaveRules(Dictionary<string,string> words,string message)
    {
        var previous=_settings.Spellings;
        _settings.Spellings=words;
        if(!SaveSettings()) { _settings.Spellings=previous; LearnStatus.Text="Could not save spellings."; return false; }
        InitTextOptions();
        Candidates.ItemsSource=null;
        LearnStatus.Text=message;
        return true;
    }

    // Portable, explicit allowlist. Never import ownership, filesystem or startup settings.
    internal sealed record Portable(int Version,string Appearance,string Animation,DictationShortcut Dictation,
        DictationShortcut Meeting,int Cleanup,bool Lists,bool Format,bool Edit,bool Persist,bool CountUsage,
        Dictionary<string,string> Spellings)
    {
        public bool? QwenAsr {get;init;}
        public bool? Parakeet {get;init;}
        public string? Language {get;init;}
        public int IdleMinutes {get;init;}
        public bool FollowCursor {get;init;}
        public bool CompactIndicator {get;init;}
        public int AutoCutoffMinutes {get;init;}
        private static readonly JsonSerializerOptions Options=new()
        {
            WriteIndented=true,RespectRequiredConstructorParameters=true,
            UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties=false
        };
        internal static Portable From(UserSettings s)=>new(1,s.Appearance,ParseAnimation(s.Animation).ToString(),
            s.Shortcut,s.MeetingShortcut,s.CleanupLevel,s.SpokenLists,s.SmartFormat,s.SmartEdit,
            s.Persist,s.CountUsage,new(s.Spellings)){AutoCutoffMinutes=s.AutoCutoffMinutes,
                QwenAsr=s.QwenAsr,Parakeet=s.Parakeet,Language=s.Language,IdleMinutes=s.IdleMinutes,FollowCursor=s.FollowCursor,CompactIndicator=s.CompactIndicator};

        internal string Export()=>JsonSerializer.Serialize(this,Options);
        internal static Portable Read(string json)
        {
            var p=JsonSerializer.Deserialize<Portable>(json,Options);
            if(p==null || p.Version!=1 || p.Appearance is not ("System" or "Dark" or "Light") ||
                p.Language!=null && !Regex.IsMatch(p.Language,@"\A(?:auto|[a-z]{2,3})\z") ||
                ParseAnimation(p.Animation).ToString()!=p.Animation || !p.Dictation.IsValid || !p.Meeting.IsValid ||
                p.Dictation==p.Meeting || p.Cleanup is <0 or >3 || !IdleChoices.Contains(p.IdleMinutes) || !Cutoffs.Contains(p.AutoCutoffMinutes) || !TextRules.Valid(p.Spellings))
                throw new InvalidDataException("Invalid preferences.");
            return p;
        }

        internal void Apply(UserSettings s)
        {
            s.Appearance=Appearance; s.Animation=Animation;
            if(QwenAsr.HasValue || Parakeet.HasValue)
            {
                s.QwenAsr=QwenAsr==true;
                s.Parakeet=!s.QwenAsr && Parakeet==true;
            }
            if(Language!=null) s.Language=Language;
            s.TriggerVirtualKey=Dictation.Key; s.TriggerModifiers=Dictation.Modifiers;
            s.MeetingVirtualKey=Meeting.Key; s.MeetingModifiers=Meeting.Modifiers;
            s.AutoCutoffMinutes=AutoCutoffMinutes;
            s.IdleMinutes=IdleMinutes; s.FollowCursor=FollowCursor; s.CompactIndicator=CompactIndicator;
            s.CleanupLevel=Cleanup; s.SpokenLists=Lists; s.SmartFormat=Format; s.SmartEdit=Edit;
            s.Persist=Persist; s.CountUsage=CountUsage; s.Spellings=new(Spellings);
        }
    }

    private void Backup_Click(object sender,RoutedEventArgs e)
    {
        var picker=new Microsoft.Win32.SaveFileDialog{FileName="Whisper-Windows-settings.json",Filter="Settings backup (*.json)|*.json"};
        if(picker.ShowDialog(this)!=true || _closing) return;
        try
        {
            if(string.Equals(Path.GetFullPath(picker.FileName),Path.Combine(_data,"settings.json"),StringComparison.OrdinalIgnoreCase))
            { BackupStatus.Text="Choose a different file from the live settings."; return; }
            File.WriteAllText(picker.FileName,Portable.From(_settings).Export());
            BackupStatus.Text="Settings backed up. Keep this file private.";
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { BackupStatus.Text="Could not write the backup. Choose another folder."; }
    }

    private async void Restore_Click(object sender,RoutedEventArgs e)
    {
        var picker=new Microsoft.Win32.OpenFileDialog{Filter="Settings backup (*.json)|*.json"};
        if(picker.ShowDialog(this)!=true || _closing) return;
        Portable p;
        try
        {
            using var stream=File.OpenRead(picker.FileName);
            if(stream.Length>262144) throw new InvalidDataException();
            using var reader=new StreamReader(stream);
            p=Portable.Read(reader.ReadToEnd());
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        { BackupStatus.Text="Cannot read this backup. Choose a valid Whisper Windows settings file."; return; }
        if(!await ConfirmAsync("Restore settings?",$"Replace your portable preferences and learned spellings?\n\nDictation   {p.Dictation.Display()}\nMeeting   {p.Meeting.Display()}\nLearned spellings   {p.Spellings.Count}\nSave new dictations   {(p.Persist?"On":"Off")}\nCount activity   {(p.CountUsage?"On":"Off")}",
            "Restore")) return;
        if(!Restore.IsEnabled || _closing) return;
        var old=Portable.From(_settings);
        if(!BindPair(p))
        {
            BindPair(old);
            UpdateShortcutLabel();
            BackupStatus.Text="Shortcut conflict. Check Shortcuts and retry. Preferences were kept.";
            return;
        }
        p.Apply(_settings);
        if(!SaveSettings())
        {
            old.Apply(_settings);
            BindPair(old);
            UpdateShortcutLabel();
            BackupStatus.Text="Could not save. Preferences were kept.";
            return;
        }
        RefreshMeetingAsr();
        if(_activeSpeech!=null) UpdateLanguage();
        AnimationChoice.SelectedIndex=ThemeIndex;
        InitTextOptions();
        UpdateShortcutLabel();
        Heard.Clear(); Spelling.Clear(); LearnStatus.Text="";
        Candidates.ItemsSource=null;
        UpdateStorageHint();
        BackupStatus.Text="Settings restored.";
    }

    private bool BindPair(Portable p)
    {
        if(_windowSource==null) return false;
        if(p.Dictation==_registeredMeeting && p.Meeting==_registeredShortcut)
        {
            (_registeredShortcut,_registeredMeeting)=(_registeredMeeting,_registeredShortcut);
            (_hotkeyId,_meetingHotkeyId)=(_meetingHotkeyId,_hotkeyId);
            return true;
        }
        if(p.Dictation==_registeredMeeting)
            return TryRegisterShortcut(p.Meeting,true) && TryRegisterShortcut(p.Dictation,false);
        return TryRegisterShortcut(p.Dictation,false) && TryRegisterShortcut(p.Meeting,true);
    }
}
