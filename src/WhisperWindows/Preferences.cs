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

    // Feed learned Dictionary spellings into Whisper's initial prompt (bounded to ~200 chars).
    internal static string? BuildWhisperPrompt(IReadOnlyDictionary<string,string>? spellings)
    {
        if (spellings is null || spellings.Count == 0) return null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = new List<string>();
        int length = 0;
        foreach (var value in spellings.Values)
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            var term = value.Trim();
            if (!seen.Add(term)) continue;
            int add = term.Length + (parts.Count == 0 ? 0 : 2);
            if (length + add > 200) break;
            parts.Add(term);
            length += add;
        }
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    // Count each candidate once per dictation. Never add a spelling automatically.
    internal static string[] Suggest(IEnumerable<string> recent,Dictionary<string,string> known)
    {
        var skip=known.Keys.Concat(known.Values).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return recent.Take(50).SelectMany(t=>Regex.Matches(t,@"(?<=[\p{Ll},] )\p{Lu}[\p{L}’'-]{2,39}\b")
            .Select(m=>m.Value).Distinct(StringComparer.OrdinalIgnoreCase))
            .Where(w=>!skip.Contains(w)).GroupBy(w=>w,StringComparer.OrdinalIgnoreCase)
            .Where(g=>g.Count()>=2).OrderByDescending(g=>g.Count()).Take(6).Select(g=>g.Key).ToArray();
    }

    internal static string Cleanup(string text,int level,string? language=null,int lean=0)
    {
        if(level==0) return text;
        text=level==1 ? Notes.RemoveFillers(text,language,lean) : Notes.Clean(text,language,lean);
        if(level<3) return text;
        // Limit de-stuttering to repeated starts. Keep emphasis, numbers and negations.
        return Regex.Replace(text,@"(?i)\b(i|we|the|a|an|it|they|you|he|she)(?:,?\s+\1\b)+","$1");
    }

    internal static string NormalizeRepeatKey(string s)
    {
        var sb=new System.Text.StringBuilder(s.Length);
        bool prevSpace=false;
        foreach(var ch in s.Trim())
        {
            if(char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
                prevSpace=false;
            }
            else if(char.IsWhiteSpace(ch) && !prevSpace && sb.Length>0)
            {
                sb.Append(' ');
                prevSpace=true;
            }
        }
        return sb.ToString().TrimEnd();
    }

    private static int RepeatWordCount(string normalizedKey)
    {
        if(normalizedKey.Length==0) return 0;
        int words=1;
        foreach(var ch in normalizedKey)
            if(ch==' ') words++;
        return words;
    }

    // Collapse only exact consecutive multi-word repeats long enough not to be intentional emphasis.
    internal static bool IsRepeatedLoop(string normalizedKey,int count)
    {
        int words=RepeatWordCount(normalizedKey);
        return (words>=6 && count>=2) || (words>=3 && count>=3);
    }

    internal static string CollapseRepeatedSegments(IReadOnlyList<string> segments)
    {
        if(segments.Count==0) return "";
        var sb=new System.Text.StringBuilder();
        int i=0;
        while(i<segments.Count)
        {
            var key=NormalizeRepeatKey(segments[i]);
            int j=i+1;
            if(key.Length>0)
            {
                while(j<segments.Count && NormalizeRepeatKey(segments[j])==key) j++;
            }
            if(j-i>1 && IsRepeatedLoop(key,j-i))
                sb.Append(segments[i]);
            else
                for(int k=i;k<j;k++) sb.Append(segments[k]);
            i=j;
        }
        return CollapseRepeatedSentences(sb.ToString().Trim());
    }

    internal static string CollapseRepeatedSentences(string text)
    {
        if(string.IsNullOrEmpty(text)) return text;
        var matches=Regex.Matches(text,@"\S[^.!?]*(?:[.!?]+|$)");
        if(matches.Count<2) return text;
        var keys=new string[matches.Count];
        for(int m=0;m<matches.Count;m++) keys[m]=NormalizeRepeatKey(matches[m].Value);
        var sb=new System.Text.StringBuilder(text.Length);
        int cursor=0,i=0;
        bool changed=false;
        while(i<matches.Count)
        {
            var key=keys[i];
            int j=i+1;
            if(key.Length>0)
            {
                while(j<matches.Count && keys[j]==key) j++;
            }
            if(j-i>1 && IsRepeatedLoop(key,j-i))
            {
                sb.Append(text,cursor,matches[i].Index+matches[i].Length-cursor);
                cursor=matches[j-1].Index+matches[j-1].Length;
                changed=true;
            }
            i=j;
        }
        if(!changed) return text;
        sb.Append(text,cursor,text.Length-cursor);
        return sb.ToString().Trim();
    }
}

public partial class MainWindow
{
    private void Utility_Click(object sender,RoutedEventArgs e)
    {
        CancelShortcutChange();
        _search?.Cancel();
        HomePage.Visibility=SettingsPage.Visibility=LibraryPage.Visibility=AnalyticsPage.Visibility=Visibility.Collapsed;
        DocsPage.Visibility=sender==DocsNav?Visibility.Visible:Visibility.Collapsed;
        DictionaryPage.Visibility=sender==DictionaryNav?Visibility.Visible:Visibility.Collapsed;
        PageTitle.Text=sender==DictionaryNav?"Dictionary":"Help & docs";
    }

    private bool _loadingPreferences;
    private void InitTextOptions()
    {
        _loadingPreferences=true;
        if(!_settings.CountUsage) _speechCosts.Clear();
        ((RadioButton)Cleanup.Children[_settings.CleanupLevel]).IsChecked=true;
        AutoCutoff.ItemsSource=Cutoffs.Select(CutoffLabel).ToArray();
        AutoCutoff.SelectedIndex=Math.Max(0,Array.IndexOf(Cutoffs,_settings.AutoCutoffMinutes));
        IdleTimeout.ItemsSource=IdleChoices.Select(value=>value==0?"Always ready":CutoffLabel(value)).ToArray();
        IdleTimeout.SelectedIndex=Math.Max(0,Array.IndexOf(IdleChoices,_settings.IdleMinutes));
        ApplyIdlePreference();
        SpokenLists.IsChecked=_settings.SpokenLists;
        SmartFormat.IsChecked=_settings.SmartFormat;
        SmartEdit.IsChecked=_settings.SmartEdit;
        LibraryPersist.IsChecked=Persist.IsChecked=_settings.Persist;
        RuleCount.Text=_settings.Spellings.Count==0 ? "No saved spellings yet" : $"Saved spellings · {_settings.Spellings.Count}";
        Rules.ItemsSource=_settings.Spellings.OrderBy(x=>x.Key).Select(x=>new Rule(x.Key,x.Value)).ToList();
        RefreshSnippets();
        _loadingPreferences=false;
    }

    internal static readonly int[] IdleChoices=[0,1,5,10,15,30,60];

    private void IdleTimeout_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(_loadingPreferences || IdleTimeout.SelectedIndex<0) return;
        _settings.IdleMinutes=IdleChoices[IdleTimeout.SelectedIndex];
        ApplyIdlePreference();
        if(!_layoutOnly && !SaveSettings()) SettingsMessage.Text="Could not save idle timeout.";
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
        CutoffHint.Text=SaveSettings() ? "" : "Could not save this setting.";
    }

    private static string CleanupAdvice(int level)=>level switch
    {
        1=>"Remove fillers such as “um” and “uh”.",
        2=>"Remove fillers and short corrections like “Tuesday, sorry, no, Friday”.",
        3=>"Also collapse repeated starts like “I, I”. Review wording before sharing.",
        _=>"Keep fillers, corrections and repeated words."
    };

    private void Cleanup_Changed(object sender,RoutedEventArgs e)
    {
        int level=Cleanup.Children.IndexOf((RadioButton)sender);
        if(level<0) return;
        CleanupHint.Text=CleanupAdvice(level);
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
        SpellingsTab.IsChecked=true;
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
        public string? MeetingSpeech {get;init;}
        public bool? QwenAsr {get;init;}
        public bool? CohereAsr {get;init;}
        public string? CohereLanguage {get;init;}
        [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
        public string? TinyLanguage {get;init;}
        public bool? Parakeet {get;init;}
        public string? Language {get;init;}
        public int? IdleMinutes {get;init;}
        public bool FollowCursor {get;init;}
        public bool CompactIndicator {get;init;}
        public int AutoCutoffMinutes {get;init;}
        public string? OverlayStyle {get;init;}
        public string? OverlayPosition {get;init;}
        public int? BarSize {get;init;}
        public string? IndicatorTheme {get;init;}
        public string? ProcessingTheme {get;init;}
        public bool? DirectType {get;init;}
        private static readonly JsonSerializerOptions Options=new()
        {
            WriteIndented=true,RespectRequiredConstructorParameters=true,
            UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties=false
        };
        internal static Portable From(UserSettings s)=>new(1,s.Appearance,ParseAnimation(s.Animation).ToString(),
            s.Shortcut,s.MeetingShortcut,s.CleanupLevel,s.SpokenLists,s.SmartFormat,s.SmartEdit,
            s.Persist,s.CountUsage,new(s.Spellings))
        {
            MeetingSpeech=s.MeetingSpeech,QwenAsr=s.QwenAsr,Parakeet=s.Parakeet,CohereAsr=s.CohereAsr,CohereLanguage=s.CohereLanguage,TinyLanguage=s.TinyLanguage,
            Language=s.Language,IdleMinutes=s.IdleMinutes,FollowCursor=s.FollowCursor,CompactIndicator=s.CompactIndicator,
            AutoCutoffMinutes=s.AutoCutoffMinutes,
            OverlayStyle=ParseOverlayStyle(s.OverlayStyle).ToString(),
            OverlayPosition=ParseOverlayPosition(s.OverlayPosition).ToString(),
            BarSize=ParseBarSize(s.BarSize),
            IndicatorTheme=NormalizeIndicatorTheme(s.IndicatorTheme),
            ProcessingTheme=NormalizeIndicatorTheme(s.ProcessingTheme),
            DirectType=s.DirectType
        };

        // Backups made before 0.68 only have the three switches.
        private MeetingBundle? MeetingModel=>MeetingSpeech!=null ? MeetingChoice.Find(MeetingSpeech).Bundle :
            CohereAsr==true ? MeetingBundle.Cohere : QwenAsr==true ? MeetingBundle.Qwen :
            Parakeet==true ? MeetingBundle.Parakeet : null;
        private bool HasMeetingModel=>MeetingSpeech!=null || QwenAsr.HasValue || Parakeet.HasValue || CohereAsr.HasValue;
        internal string MeetingLabel=>HasMeetingModel ? MeetingChoice.Find(MeetingModel?.Name).Label : "Keep current";

        internal string Export()=>JsonSerializer.Serialize(this,Options);
        internal static Portable Read(string json)
        {
            var p=JsonSerializer.Deserialize<Portable>(json,Options);
            if(p==null || p.Version!=1 || p.Appearance is not ("System" or "Dark" or "Light") ||
                p.Language!=null && !Regex.IsMatch(p.Language,@"\A(?:auto|[a-z]{2,3})\z") ||
                p.MeetingSpeech!=null && !MeetingBundle.All.Any(b=>b.Name==p.MeetingSpeech) ||
                p.CohereLanguage!=null && !CohereOptions.Any(x=>x.Code==p.CohereLanguage) ||
                p.TinyLanguage!=null && !TinySpeech.Supports(p.TinyLanguage) ||
                ParseAnimation(p.Animation).ToString()!=p.Animation ||
                (p.OverlayStyle!=null && ParseOverlayStyle(p.OverlayStyle).ToString()!=p.OverlayStyle) ||
                (p.OverlayPosition!=null && ParseOverlayPosition(p.OverlayPosition).ToString()!=p.OverlayPosition) ||
                (p.BarSize is int size && ParseBarSize(size)!=size) ||
                (p.IndicatorTheme!=null && !IsValidIndicatorTheme(p.IndicatorTheme)) ||
                (p.ProcessingTheme!=null && !IsValidIndicatorTheme(p.ProcessingTheme)) ||
                !p.Dictation.IsValid || !p.Meeting.IsValid ||
                p.Dictation==p.Meeting || p.Cleanup is <0 or >3 || p.IdleMinutes is int idle && !IdleChoices.Contains(idle) ||
                !Cutoffs.Contains(p.AutoCutoffMinutes) || !TextRules.Valid(p.Spellings))
                throw new InvalidDataException("Invalid preferences.");
            return p;
        }

        internal void Apply(UserSettings s)
        {
            s.Appearance=Appearance; s.Animation=Animation;
            if(CohereLanguage!=null && CohereOptions.Any(x=>x.Code==CohereLanguage)) s.CohereLanguage=CohereLanguage;
            if(TinyLanguage!=null) s.TinyLanguage=TinyLanguage;
            if(HasMeetingModel) s.MeetingSpeech=MeetingModel?.Name;
            if(Language!=null) s.Language=Language;
            if(OverlayStyle!=null) s.OverlayStyle=OverlayStyle;
            if(OverlayPosition!=null) s.OverlayPosition=OverlayPosition;
            if(BarSize is int size) s.BarSize=size;
            if(IndicatorTheme!=null) s.IndicatorTheme=IndicatorTheme;
            if(ProcessingTheme!=null) s.ProcessingTheme=ProcessingTheme;
            if(DirectType is bool dt) s.DirectType=dt;
            s.TriggerVirtualKey=Dictation.Key; s.TriggerModifiers=Dictation.Modifiers;
            s.MeetingVirtualKey=Meeting.Key; s.MeetingModifiers=Meeting.Modifiers;
            s.AutoCutoffMinutes=AutoCutoffMinutes;
            if(IdleMinutes is int idle) s.IdleMinutes=idle;
            s.FollowCursor=FollowCursor; s.CompactIndicator=CompactIndicator;
            s.CleanupLevel=Cleanup; s.SpokenLists=Lists; s.SmartFormat=Format; s.SmartEdit=Edit;
            s.Persist=Persist; s.CountUsage=CountUsage; s.Spellings=new(Spellings);
        }
    }

    internal static bool IsSettingsPath(string folder,string path)
    {
        string full=Path.GetFullPath(path).TrimEnd(' ','.');
        return new[]{"settings.json","settings.lastgood.json","settings.json.corrupt.bak"}
            .Any(file=>string.Equals(full,Path.GetFullPath(Path.Combine(folder,file)),StringComparison.OrdinalIgnoreCase));
    }

    private void Backup_Click(object sender,RoutedEventArgs e)
    {
        var picker=new Microsoft.Win32.SaveFileDialog{FileName="Whisper-Windows-settings.json",Filter="Settings backup (*.json)|*.json"};
        if(picker.ShowDialog(this)!=true || _closing) return;
        try
        {
            if(IsSettingsPath(_data,picker.FileName))
            { BackupStatus.Text="Choose another file to protect your settings and recovery copy."; return; }
            var temp = picker.FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, Portable.From(_settings).Export());
                File.Move(temp, picker.FileName, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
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
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or ArgumentException)
        { BackupStatus.Text="Cannot read this backup. Choose a valid Whisper Windows settings file."; return; }
        var transcribingLabel=p.ProcessingTheme switch { null=>"Keep current", "Match"=>"Match style", _=>p.ProcessingTheme };
        if(!await ConfirmAsync("Restore settings?",$"Replace your portable preferences and learned spellings?\n\nIndicator   {p.OverlayStyle ?? "Keep current"} · {p.OverlayPosition ?? "Keep current"}\nTranscribing   {transcribingLabel}\nDictation   {p.Dictation.Display()}\nMeeting   {p.Meeting.Display()}\nTranscript model   {p.MeetingLabel}\nAuto-stop   {(p.AutoCutoffMinutes==0?"Off":CutoffLabel(p.AutoCutoffMinutes))}\nLearned spellings   {p.Spellings.Count}\nSave new dictations   {(p.Persist?"On":"Off")}\nCount activity   {(p.CountUsage?"On":"Off")}",
            "Restore")) return;
        if(!Restore.IsEnabled || _closing) return;
        var old=Portable.From(_settings);
        var prevDict=_registeredShortcut;
        var prevMeet=_registeredMeeting;
        if(!BindPair(p))
        {
            RestoreHotkeys(old,prevDict,prevMeet);
            UpdateShortcutLabel();
            BackupStatus.Text="Shortcut conflict. Check Settings → Shortcuts and retry. Preferences were kept.";
            return;
        }
        p.Apply(_settings);
        _settings.MigrateIndicatorOptions();
        if(!SaveSettings())
        {
            old.Apply(_settings);
            RestoreHotkeys(old,prevDict,prevMeet);
            UpdateShortcutLabel();
            BackupStatus.Text="Could not save. Preferences were kept.";
            return;
        }
        RefreshMeetingAsr();
        if(_activeSpeech!=null) UpdateLanguage();
        _loadingPreferences=true;
        try
        {
            Theme.SelectedItem=p.Appearance;
            AnimationChoice.SelectedIndex=(int)ParseAnimation(p.Animation);
            SetOverlayStyleSelection(ParseOverlayStyle(_settings.OverlayStyle));
            SetOverlayPositionSelection(ParseOverlayPosition(_settings.OverlayPosition));
            BarSizeChoice.Value=ParseBarSize(_settings.BarSize);
            IndicatorThemeChoice.SelectedIndex=IndicatorThemeIndex(_settings.IndicatorTheme);
            if(p.ProcessingTheme!=null) ProcessingThemeChoice.SelectedIndex=IndicatorThemeIndex(p.ProcessingTheme);
            if(p.DirectType is bool dt) DirectTypeCheckbox.IsChecked=dt;
        }
        finally { _loadingPreferences=false; }
        InitTextOptions();
        UpdateShortcutLabel();
        UpdateControls();
        Heard.Clear(); Spelling.Clear(); LearnStatus.Text="";
        Candidates.ItemsSource=null;
        UpdateStorageHint();
        BackupStatus.Text="Settings restored.";
    }

    private void RestoreHotkeys(Portable old,DictationShortcut? prevDict,DictationShortcut? prevMeet)
    {
        if(_windowSource==null) return;
        if(prevDict==null && _registeredShortcut!=null) { UnregisterHotKey(_windowSource.Handle,_hotkeyId); _registeredShortcut=null; }
        if(prevMeet==null && _registeredMeeting!=null) { UnregisterHotKey(_windowSource.Handle,_meetingHotkeyId); _registeredMeeting=null; }
        if(prevDict!=null && prevMeet!=null) BindPair(old);
        else if(prevDict!=null) TryRegisterShortcut(prevDict.Value,false);
        else if(prevMeet!=null) TryRegisterShortcut(prevMeet.Value,true);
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
