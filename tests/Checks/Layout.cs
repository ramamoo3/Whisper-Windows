using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WhisperWindows;
using System.Windows.Documents;
using System.Windows.Threading;
using System.Windows.Input;

static class Layout
{
    // Exercise actual WPF commands, including async file callbacks, in an isolated profile.
    private static void CheckEditors()
    {
        var window=new MainWindow(true);
        var settings=(MainWindow.UserSettings)typeof(MainWindow).GetField("_settings",
            System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
        var root=Directory.CreateTempSubdirectory("WhisperEdit-");
        settings.Folder=root.FullName;
        var file=Path.Combine(root.FullName,$"Whisper Meeting 2026-12-12 12-00-00 {Guid.NewGuid():N}.md");
        static void Click(System.Windows.Controls.Primitives.ButtonBase button)
        {
            if(!button.IsEnabled) throw new Exception($"Disabled editor control {button.Name}");
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
        void Choose(System.Windows.Controls.MenuItem item)
        {
            Click(window.LibraryMore);
            var menu=window.LibraryMore.ContextMenu;
            if(!menu.IsOpen || !menu.Items.Contains(item) || item.Visibility!=Visibility.Visible || !item.IsEnabled)
                throw new Exception($"More menu is missing {item.Name}");
            menu.IsOpen=false;
            item.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        }
        static async Task Until(Func<bool> ready,string message)
        {
            for(int i=0;i<250;i++) { if(ready()) return; await Task.Delay(20); }
            throw new Exception(message);
        }
        var frame=new DispatcherFrame();
        Exception? error=null;
        window.Dispatcher.InvokeAsync(async ()=>{
            try
            {
                string note=Notes.WithDraft("# Memo · Dec 12"+Notes.Divider+
                    "[00:00:01] Mic · Speaker 1: Test test.\n[00:00:05] PC · Speaker 1: OK.\n"+
                    "[00:00:07] Mic · Speaker 3: Hello.\n[00:00:08] Mic · unknown: Yes. Budget 12.5% unclear.\n",
                    "## Attendees\n\nMic · Speaker 1, PC · Speaker 1, Mic · Speaker 3\n\n## Summary\n\nHello [E3 00:00:07 Mic · Speaker 3]").Replace("\n","\r\n");
                File.WriteAllText(file,note);
                window.LibraryNav.IsChecked=true;
                await Until(()=>window.Preview.Document.Tag as string==note,"Meeting failed to load");
                if(window.LibraryTemplate.SelectedIndex!=(int)Notes.Template.Personal || window.CopyRecap.Visibility!=Visibility.Visible)
                    throw new Exception("Memo template or recap missing");
                Choose(window.CopyRecap);
                if(window.ConfirmInput.Text.Replace("\r\n","\n")!="Summary\nHello") throw new Exception("Unsafe copy preview");
                window.ConfirmInput.Text="Unsaved edit";
                Click(window.ConfirmCancel);
                await Until(()=>window.Shell.IsEnabled,"Cancel recap");
                if(window.ConfirmInput.Text!="" || File.ReadAllText(file)!=note) throw new Exception("Recap edit leaked into note");
                await FollowUpChecks.Editor(window,file);
                var pending=new FollowUpList(note).Write([new("Check the budget")]);
                File.WriteAllText(file,pending);
                window.LibraryFilter.SelectedIndex=3;
                await Until(()=>window.Files.SelectedItem is MainWindow.Entry {PendingTasks:1} &&
                    window.Preview.Document.Tag as string==pending,"Open tasks filter failed");
                window.Query.Text="missing";
                await Until(()=>window.LibraryEmpty.Visibility==Visibility.Visible && window.Files.Items.Count==0,
                    "Library filter ignored search");
                File.WriteAllText(file,note);
                window.Query.Clear();
                window.LibraryFilter.SelectedIndex=2;
                await Until(()=>window.Preview.Document.Tag as string==note,"Memo filter failed");
                window.LibraryFilter.SelectedIndex=0;
                await Until(()=>window.LibraryStatus.Text=="1 note" && window.Preview.Document.Tag as string==note,
                    "Clearing memo filter failed");
                Console.WriteLine("PASS filters, task counts, empty states and query reset");
                Choose(window.DeleteNote);
                if(window.ConfirmTitle.Text!="Delete this note?") throw new Exception("Delete skipped confirmation");
                Click(window.ConfirmCancel);
                await Until(()=>window.Shell.IsEnabled,"Cancel delete");
                if(!File.Exists(file)) throw new Exception("Canceled delete removed the note");
                Choose(window.NameNote);
                window.ConfirmInput.Text="Weekly review";
                Click(window.ConfirmAccept);
                await Until(()=>window.Files.SelectedItem is MainWindow.Entry {DisplayName:"Weekly review"} && window.Preview.Document.Tag!=null,"Rename did not refresh Library");
                if(File.ReadAllText(file)!=NoteHeading.Rename(note,"Weekly review")) throw new Exception("Title edit modified note body");
                Console.WriteLine("PASS voice memo title, local recap preview and cancellation");
                var entry=(MainWindow.Entry)window.Files.SelectedItem;
                Click(window.ReviewSpeakers);
                await Until(()=>window.ReviewTurns.Items.Count==4,"Missing speaker rows");
                // Saving must stay off until the editor holds the text now on disk. Otherwise a quick
                // second edit is refused as if another app had changed the note.
                int early=0,ready=0;
                var shown=typeof(MainWindow).GetField("_reviewSnapshot",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                window.ApplyLabel.IsEnabledChanged+=(_,e)=>
                {
                    if(e.NewValue is not true || shown.GetValue(window) is not string text) return;
                    if(text==File.ReadAllText(file)) ready++; else early++;
                };
                window.ReviewTurns.SelectedIndex=2;
                if(window.AllTurns.IsChecked==true) throw new Exception("Unexpected bulk scope");
                window.AllTurns.IsChecked=true;
                window.SpeakerName.Text="Speaker 1";
                Click(window.ApplyLabel);
                await Until(()=>window.ApplyLabel.IsEnabled && window.RememberLimit.Visibility==Visibility.Visible,
                    "Merging a duplicate speaker should offer a local preset limit");
                if(settings.SpeakerLimits?.Count>0 || File.ReadAllText(file).Contains("Speaker 3"))
                    throw new Exception("Merge changed settings without consent or left a stale label");
                Click(window.RememberLimit);
                var presetMenu=window.RememberLimit.ContextMenu;
                var podcast=(System.Windows.Controls.MenuItem)presetMenu.Items[(int)Notes.Template.Podcast];
                podcast.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                presetMenu.IsOpen=false;
                if(settings.SpeakerLimitFor((int)Notes.Template.Podcast)!=2 || window.VoiceLimit.SelectedIndex!=0)
                    throw new Exception("Speaker merge saved to the wrong preset");
                window.NoteStyle.SelectedIndex=(int)Notes.Template.Podcast;
                if(window.VoiceLimit.SelectedIndex!=2) throw new Exception("Missing remembered speaker limit");
                window.VoiceLimit.SelectedIndex=0;
                window.NoteStyle.SelectedIndex=(int)Notes.Template.Automatic;
                if(settings.SpeakerLimitFor((int)Notes.Template.Podcast)!=0) throw new Exception("Auto did not clear limit");
                Console.WriteLine("PASS merge duplicate speakers, opt in to a preset limit, reset to automatic");
                window.ReviewTurns.SelectedIndex=3;
                if(window.AllTurns.IsEnabled || window.AllTurns.IsChecked==true) throw new Exception("Bulk edit on unknown");
                window.ReviewTurns.SelectedIndex=0;
                if(window.AllTurns.IsChecked==true || !window.AllTurns.Content.ToString()!.Contains("2 matching")) throw new Exception("Unsafe Library speaker scope");
                var beforeSpeaker=File.ReadAllText(file);
                window.SpeakerName.Text="One";
                Click(window.ApplyLabel);
                await Until(()=>window.UndoSpeaker.IsEnabled,"Missing speaker undo");
                var one=File.ReadAllText(file);
                if(!Notes.Review(one).Select(r=>r.Label).SequenceEqual(["One","Speaker 1","Speaker 1","unknown"]))
                    throw new Exception("Library changed a different turn");
                Click(window.UndoSpeaker);
                await Until(()=>window.RedoSpeaker.IsEnabled,"Library undo stalled");
                if(File.ReadAllText(file)!=beforeSpeaker) throw new Exception("Library undo did not restore exact file");
                Click(window.RedoSpeaker);
                await Until(()=>window.ApplyLabel.IsEnabled,"Library redo stalled");
                if(File.ReadAllText(file)!=one) throw new Exception("Library redo did not restore single turn");
                Click(window.UndoSpeaker);
                await Until(()=>window.ApplyLabel.IsEnabled,"Library second undo stalled");
                if(early!=0 || ready<5) throw new Exception($"Speaker editing was offered before the saved text was shown ({early} early, {ready} ready)");
                Console.WriteLine("PASS default individual Library assignment, exact undo and redo");
                window.AllTurns.IsChecked=true;
                window.SpeakerName.Text="Rae";
                Click(window.ApplyLabel);
                await Until(()=>window.ApplyLabel.IsEnabled,"Library save stalled");
                var saved=File.ReadAllText(file);
                if(!Notes.Review(saved).Select(r=>r.Label).SequenceEqual(["Rae","Speaker 1","Rae","unknown"]) ||
                    !saved.Contains("Mic · Rae, PC · Speaker 1")) throw new Exception("Library rename failed "+window.LibraryStatus.Text);
                var reader=window.PrepareReader(entry,saved);
                VoiceChecks.Controls(window.LibraryAudio,reader.ReaderAudio,Click);
                var citation=reader.Article.Document.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines.OfType<Hyperlink>()).Single();
                if(citation.NavigateUri!=null) throw new Exception("Citations must never navigate externally");
                citation.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
                if(reader.Article.Selection.Text!="Hello.") throw new Exception("Source link selected "+reader.Article.Selection.Text);
                Click(reader.ShowFind);
                reader.Query.Text="TEST";
                Click(reader.FindNext);
                if(reader.Article.Selection.Text!="test" || reader.ResultCount.Text!="2 of 2") throw new Exception("Find next");
                reader.FindSpeaker.SelectedItem="PC · Speaker 1";
                if(reader.ResultCount.Text!="No matches") throw new Exception("Speaker filter leaked microphone text");
                reader.Query.Clear();
                if(reader.Article.Selection.Text!="OK.") throw new Exception("Find speaker");
                void SelectFirst(bool correct)
                {
                    var line=reader.Article.Document.Blocks.OfType<Paragraph>().First(p=>p.Tag is Notes.ReviewLine);
                    var run=(Run)line.Inlines.LastInline;
                    var start=run.ContentStart.GetPositionAtOffset(5);
                    reader.Article.Selection.Select(start,correct?start.GetPositionAtOffset(4):start);
                    reader.BeginEdit(correct);
                    if(reader.Editing.Visibility!=Visibility.Visible) throw new Exception(reader.Notice.Text);
                }
                var other=Path.Combine(root.FullName,$"Whisper Meeting 2026-12-11 12-00-00 {Guid.NewGuid():N}.md");
                try
                {
                    File.WriteAllText(other,Notes.Divider+"[00:00:01] PC · Lina: Hi.\n[00:00:03] PC · Speaker 9: OK.");
                    await reader.SuggestNames(new(other,"Other meeting",true));
                }
                finally { File.Delete(other); }
                SelectFirst(false);
                if(!reader.SpeakerName.Items.Contains("Lina") || reader.SpeakerName.Items.Contains("Speaker 9") ||
                   reader.EveryTurn.IsChecked==true || reader.SpeakerName.Text!="Rae" ||
                   reader.SpeakerName.Items.Contains("Speaker 1") || !reader.SpeakerName.Items.Contains("overlap") ||
                   !reader.EveryTurn.Content.ToString()!.Contains("2 matching")) throw new Exception("Reader scope");
                reader.EveryTurn.IsChecked=true;
                reader.SpeakerName.Text="Sam";
                Click(reader.ApplyEdit);
                await Until(()=>reader.Editing.IsEnabled,"Reader save stalled");
                saved=File.ReadAllText(file);
                if(!Notes.Review(saved).Select(r=>r.Label).SequenceEqual(["Sam","Speaker 1","Sam","unknown"]) ||
                    !saved.Contains("Mic · Sam]") || window.Preview.Document.Tag as string!=saved)
                    throw new Exception("Reader rename failed "+reader.Notice.Text);
                reader.Close();
                reader=window.PrepareReader(entry,File.ReadAllText(file));
                SelectFirst(false);
                if(reader.SpeakerName.Items.Contains("Lina")) throw new Exception("Imported names survived closing a note");
                Click(reader.CancelEdit);
                Console.WriteLine("PASS optional name suggestions stay in this reader and exclude numbered labels");
                async Task Save(System.Windows.Controls.Button action)
                {
                    Click(action);
                    await Until(()=>reader.Editing.IsEnabled,"Reader action stalled");
                    if(reader.Editing.Visibility==Visibility.Visible) throw new Exception(reader.Notice.Text);
                }
                reader.HandleShortcut(Key.Z,ModifierKeys.Control);
                await Until(()=>reader.Editing.IsEnabled,"Keyboard undo stalled");
                if(!File.ReadAllText(file).Contains("Mic · Rae]")) throw new Exception("History lost on reopen");
                reader.HandleShortcut(Key.Y,ModifierKeys.Control);
                await Until(()=>reader.Editing.IsEnabled,"Keyboard redo stalled");
                if(File.ReadAllText(file)!=saved) throw new Exception("Keyboard redo did not restore saved edit");
                reader.HandleShortcut(Key.F,ModifierKeys.Control);
                reader.FindSpeaker.SelectedIndex=1;
                if(reader.Article.Selection.Text!="Yes. Budget 12.5% unclear." || reader.ResultCount.Text!="1 of 1") throw new Exception("Uncertain turn filter");
                reader.FindSpeaker.SelectedIndex=2;
                if(reader.Article.Selection.Text!="12.5%" || reader.ResultCount.Text!="1 of 2") throw new Exception("Review numbers");
                reader.BeginEdit(true);
                if(reader.LearnChoice.IsEnabled || reader.NewText.Text!="12.5%") throw new Exception("Unsafe learned percentage");
                reader.NewText.Text="15%";
                await Save(reader.ApplyEdit);
                if(!File.ReadAllText(file).Contains("Budget 15% unclear.")) throw new Exception("Numeric correction failed");
                await Save(reader.UndoEdit);
                Click(reader.FindNext);
                if(reader.Article.Selection.Text!="unclear") throw new Exception("Unclear word navigation");
                reader.FindSpeaker.SelectedIndex=0;
                reader.Query.Text="test";
                Click(reader.FindNext);
                reader.HandleShortcut(Key.F2,ModifierKeys.None);
                if(!reader.HasEditor || reader.SpeakerName.Text!="Sam" || reader.HandleShortcut(Key.Z,ModifierKeys.Control))
                    throw new Exception("Keyboard editing swallowed local Undo");
                reader.HandleShortcut(Key.Escape,ModifierKeys.None);
                reader.HandleShortcut(Key.H,ModifierKeys.Control);
                if(reader.NewText.Text!="test") throw new Exception("Keyboard correction lost the selection");
                Console.WriteLine("PASS reading shortcuts for find, assignment, cancel, correction, saved undo and redo");
                if(reader.Scope.SelectedIndex!=0 || !reader.Bulk.Content.ToString()!.Contains("(2)")) throw new Exception("Replacement scope or count");
                reader.NewText.Text="text";
                await Save(reader.ApplyEdit);
                if(!File.ReadAllText(file).Contains("Sam: Test text.") || settings.Spellings.ContainsKey("test") ||
                   reader.FindBar.Visibility!=Visibility.Visible || reader.Query.Text!="test" || reader.ResultCount.Text!="1 of 1" ||
                   window.LibraryReviewHint.Visibility!=Visibility.Visible || reader.ReviewHint.Visibility!=Visibility.Visible)
                    throw new Exception("One-time correction, search continuity or refresh warning");
                await Save(reader.UndoEdit);
                if(File.ReadAllText(file)!=saved) throw new Exception("Correction undo lost original text");
                SelectFirst(true);
                reader.Scope.SelectedIndex=1;
                reader.NewText.Text="text";
                await Save(reader.ApplyEdit);
                if(!File.ReadAllText(file).Contains("Sam: text text.") || settings.Spellings.ContainsKey("test"))
                    throw new Exception("Bulk correction changed Dictionary");
                await Save(reader.UndoEdit);
                SelectFirst(false);
                Click(reader.CancelEdit);
                reader.BeginStructure(true);
                await Save(reader.ApplyEdit);
                if(Notes.Review(File.ReadAllText(file)).Count!=5) throw new Exception("Split failed");
                SelectFirst(false);
                Click(reader.CancelEdit);
                reader.BeginStructure(false);
                await Save(reader.ApplyEdit);
                if(File.ReadAllText(file)!=saved) throw new Exception("Split and join lost data");
                Console.WriteLine("PASS reader search continuity, uncertain turns, replace once, replace all, split and join");
                SelectFirst(true);
                reader.Scope.SelectedIndex=2;
                reader.NewText.Text="text";
                Click(reader.ApplyEdit);
                await Until(()=>reader.Editing.IsEnabled,"Correction stalled");
                saved=File.ReadAllText(file);
                if(!saved.Contains("Sam: Test text.") || settings.Spellings["test"]!="text")
                    throw new Exception("Correction failed "+reader.Notice.Text);
                await Save(reader.UndoEdit);
                if(settings.Spellings.ContainsKey("test")) throw new Exception("Learned rule leaked after undo");
                await Save(reader.RedoEdit);
                if(settings.Spellings["test"]!="text" || File.ReadAllText(file)!=saved) throw new Exception("Redo lost rule");
                var first=reader.Article.Document.Blocks.OfType<Paragraph>().First(p=>p.Tag is Notes.ReviewLine);
                if(!TranscriptSelection.SelectWord(reader.Article,((Run)first.Inlines.LastInline).ContentStart.GetPositionAtOffset(2)) ||
                   reader.Article.Selection.Text!="Test") throw new Exception("Double-click word selection");
                reader.BeginEdit(true);
                reader.Scope.SelectedIndex=2;
                reader.NewText.Text="other";
                Click(reader.ApplyEdit);
                await Until(()=>reader.Editing.IsEnabled,"Conflicting correction stalled");
                if(File.ReadAllText(file)!=saved || settings.Spellings["test"]!="text" || !reader.Notice.Text.Contains("already"))
                    throw new Exception("Correction silently replaced an existing rule");
                Click(reader.CancelEdit);
                Console.WriteLine("PASS explicit Dictionary learning, undo, redo and conflict protection");
                var preview=(Run)window.Preview.Document.Blocks.OfType<Paragraph>().First(p=>p.Tag is Notes.ReviewLine).Inlines.LastInline;
                window.Preview.Selection.Select(preview.ContentStart.GetPositionAtOffset(5),preview.ContentStart.GetPositionAtOffset(9));
                var correction=window.Preview.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>()
                    .Single(item=>item.Header as string=="Correct text");
                correction.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                if(reader.NewText.Text!="text" || reader.Scope.SelectedIndex!=0) throw new Exception("Preview selection mapping");
                reader.NewText.Text="unfinished";
                Click(window.ReviewSpeakers);
                if(reader.NewText.Text!="unfinished" || !reader.HasEditor || !window.LibraryStatus.Text.Contains("Finish the open edit"))
                    throw new Exception("Library discarded the pending reader correction");
                Click(reader.CancelEdit);
                var assign=reader.Article.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>()
                    .Single(item=>item.Header as string=="Edit speaker");
                assign.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
                if(reader.SpeakerName.Text!="Sam" || reader.EveryTurn.IsChecked==true) throw new Exception("Reader context menu scope");
                Click(reader.CancelEdit);
                Choose(window.CopyRecap);
                if(!window.ConfirmDetails.Text.Contains("transcript changed")) throw new Exception("Stale recap copied without notice");
                Click(window.ConfirmCancel);
                await Until(()=>window.Shell.IsEnabled,"Cancel stale recap");
                Console.WriteLine("PASS Library and reader transcript context menus and stale recap warning");
                var ambiguous=window.RenderNote(saved.Replace("Sam: Hello.","Sam: Hello.\r\n[00:00:07] Mic · Sam: More."),true,true);
                if(ambiguous.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines.OfType<Hyperlink>()).Any())
                    throw new Exception("An ambiguous citation jumped to the wrong split turn");
                SelectFirst(false);
                File.AppendAllText(file,"external edit");
                reader.SpeakerName.Text="Stale";
                Click(reader.ApplyEdit);
                await Until(()=>reader.Editing.IsEnabled,"Stale save stalled");
                if(File.ReadAllText(file)!=saved+"external edit" || !reader.Notice.Text.Contains("changed on disk"))
                    throw new Exception("Stale edits must be rejected");
                Click(reader.CancelEdit);
                await Save(reader.UndoEdit);
                if(File.ReadAllText(file)!=saved+"external edit" || !reader.Notice.Text.Contains("changed on disk") ||
                   settings.Spellings["test"]!="text") throw new Exception("Undo overwrote an external change or discarded a rule");
                reader.Close();
                window.Heard.Text="desine";
                window.Spelling.Text="design";
                Click(window.LearnButton);
                if(settings.Spellings["desine"]!="design") throw new Exception("Dictionary did not learn");
                await SnippetChecks.CheckEditor(window, settings);
                window.HomeNavButton.IsChecked=true;
                window.SettingsNavButton.IsChecked=true;
                Click(window.GoSpeechPanel);
                window.HardwareGuide.IsExpanded=true;
                window.PlanLanguage.SelectedIndex=1;
                window.PlanGoal.SelectedIndex=3;
                Click(window.ReviewPlan);
                if(window.Tour.Visibility!=Visibility.Visible || window.TourModel.SelectedItem is not SpeechChoice {Name:"ggml-base.bin"} ||
                    window.TourAsr.SelectedIndex!=0 || window.TourVoice.SelectedIndex!=1 || !window.TourNotice.Text.Contains("Source excerpts"))
                    throw new Exception("Review did not stage local choices");
                Click(window.SkipTour);
                if(window.Tour.Visibility!=Visibility.Collapsed || settings.Speech!=null) throw new Exception("Review cancellation changed speech");
                window.SettingsNavButton.IsChecked=true;
                Click(window.GoGeneralPanel);
                var removalHint=window.UninstallStatus.Text;
                Click(window.UninstallButton);
                await Until(()=>!window.Shell.IsEnabled && window.ConfirmTitle.Text.Contains("uninstaller"),"Missing uninstall warning");
                Click(window.ConfirmCancel);
                await Until(()=>window.Shell.IsEnabled,"Uninstall cancellation stalled");
                if(window.UninstallStatus.Text!=removalHint) throw new Exception("Cancellation started removal");
                Click(window.UninstallButton);
                await Until(()=>!window.Shell.IsEnabled,"Uninstall retry failed");
                Click(window.ConfirmAccept);
                await Until(()=>window.Shell.IsEnabled && window.UninstallStatus.Text.Contains("Nothing removed"),"Uninstall confirmation stalled");
                Console.WriteLine("PASS Uninstall button, cancel, retry and confirmed handoff in isolated layout mode");
                window.HomeNavButton.IsChecked=true;
                await WorkflowChecks.Dictation(window,settings);
                settings.ActivityDays=[new(DateOnly.FromDateTime(DateTime.Today),2,42,60,1,120)];
                window.AnalyticsNav.IsChecked=true;
                if(window.TotalWords.Text!="42" || window.MeetingCount.Text!="1" || window.SpeechRate.Text!="42")
                    throw new Exception("Analytics totals");
                Console.WriteLine("PASS Library and reader rename, reopen, correction, stale save, Dictionary and Analytics");
                // Refresh goes through EndWork, which correctly marks speech unconfigured
                // on a machine with no loaded recognizer. Run it after the Ready-state checks.
                settings.Excerpts=true;
                reader=window.PrepareReader(entry,saved);
                Click(reader.RefreshDraft);
                await Until(()=>reader.Editing.IsEnabled,"Stale refresh stalled");
                if(!reader.Notice.Text.Contains("changed on disk") || File.ReadAllText(file)!=saved+"external edit")
                    throw new Exception("Stale refresh replaced the note");
                File.WriteAllText(file,saved);
                reader=window.PrepareReader(entry,saved);
                Click(reader.RefreshDraft);
                await Until(()=>reader.Editing.IsEnabled,"Refreshing excerpts stalled");
                saved=File.ReadAllText(file);
                if(Notes.NeedsSummaryReview(saved) || !saved.Contains("## Source excerpts") || !saved.Contains("Sam: Test text.") ||
                    reader.ReviewHint.Visibility==Visibility.Visible) throw new Exception("Refresh failed "+reader.Notice.Text);
                reader.Close();
                settings.Excerpts=false;
                Console.WriteLine("PASS Library to reader selection, stale refresh protection and local draft refresh");
                await SleepChecks.MissingOnStartup(window,settings);
            }
            catch(Exception ex) { error=ex; }
            finally { frame.Continue=false; }
        });
        Dispatcher.PushFrame(frame);
        File.Delete(file);
        root.Delete();
        if(error!=null) throw new Exception("Editor checks",error);
    }

    internal static void CheckScreens(string theme)
    {
        Directory.CreateDirectory(".local-build");
        var app=new App {ResourcesOnly=true};
        app.InitializeComponent();
#pragma warning disable WPF0001
        app.ThemeMode=theme=="light"? ThemeMode.Light : ThemeMode.Dark;
#pragma warning restore WPF0001
        CheckEditors();
        ReliabilityChecks.CheckWindow();
        var window=new MainWindow(true);
        if(window.TryFindResource("TextFillColorPrimaryBrush") is not SolidColorBrush ink ||
            (ink.Color.R>128)!=(theme=="dark")) throw new Exception("Theme changed during dispatcher checks");
        using(var menu=new System.Windows.Forms.ContextMenuStrip())
        {
            var update=window.ConfigureQuickMenu(menu);
            window.MicrophoneSelector.Items.Add(new System.Windows.Controls.ComboBoxItem{Content="Default",Tag=-1});
            window.MicrophoneSelector.Items.Add(new System.Windows.Controls.ComboBoxItem{Content="USB & audio",Tag=0});
            window.MicrophoneSelector.SelectedIndex=0;
            for(int pass=0;pass<40;pass++) update();
            var mic=(System.Windows.Forms.ToolStripMenuItem)menu.Items[0];
            var level=(System.Windows.Forms.ToolStripMenuItem)menu.Items[1];
            if(mic.DropDownItems.Count!=2 || level.DropDownItems.Count!=4 || menu.Items[2].Text!="Open notes folder")
                throw new Exception("Incorrect quick menu");
            mic.DropDownItems[1].PerformClick();
            level.DropDownItems[3].PerformClick();
            update();
            if(window.MicrophoneSelector.SelectedIndex!=1 || !((System.Windows.Forms.ToolStripMenuItem)mic.DropDownItems[1]).Checked ||
                !((System.Windows.Forms.ToolStripMenuItem)level.DropDownItems[3]).Checked ||
                ((System.Windows.Controls.RadioButton)window.Cleanup.Children[3]).IsChecked!=true)
                throw new Exception("Tray and settings disagree");
            window.MicrophoneSelector.SelectedIndex=0;
        }
        // Illustrate the default bindings without registering global shortcuts.
        window.MeetingHint.Text=DictationShortcut.MeetingDefault.Display();
        window.HotkeyHint.Text=DictationShortcut.Default.Display();
        var content=(FrameworkElement)window.Content;
        foreach(var size in new[]{new Size(1120,760),new Size(968,720),new Size(844,440),new Size(720,440)})
        {
            window.Tour.Visibility=Visibility.Collapsed;
            window.Shell.Visibility=Visibility.Visible;
            window.HomeNavButton.IsChecked=true;
            Render("home");
            int originalPreset=window.NoteStyle.SelectedIndex;
            int originalMode=window.VoiceMode.SelectedIndex;
            window.NoteStyle.SelectedIndex=(int)Notes.Template.Podcast;
            window.VoiceMode.SelectedIndex=2;
            window.VoiceLimit.SelectedIndex=2;
            Render("podcast-limit");
            if(window.VoiceLimit.ActualWidth<90 || !window.VoiceLimit.IsEnabled) throw new Exception("Speaker limit clipped or disabled");
            window.VoiceMode.SelectedIndex=3;
            if(window.VoiceLimit.IsEnabled) throw new Exception("Speaker limit active with labels off");
            window.VoiceMode.SelectedIndex=originalMode;
            window.NoteStyle.SelectedIndex=(int)Notes.Template.Meeting;
            if(window.VoiceLimit.SelectedIndex!=0) throw new Exception("Podcast limit leaked into meetings");
            window.NoteStyle.SelectedIndex=(int)Notes.Template.Podcast;
            if(window.VoiceLimit.SelectedIndex!=2) throw new Exception("Preset limit lost after mode change");
            window.VoiceLimit.SelectedIndex=0;
            window.NoteStyle.SelectedIndex=originalPreset;
            FrameworkElement[] sidebar=[window.HomeNavButton,window.HistoryNav,window.LibraryNav,window.DictionaryNav,window.AnalyticsNav,
                window.SettingsNavButton,window.PrivacyQuick,window.DocsNav,window.VersionText];
            double below=0;
            foreach(var entry in sidebar)
            {
                double top=entry.TranslatePoint(new Point(),content).Y;
                if(top<below-1 || entry!=window.VersionText && entry.ActualHeight<24 || top+entry.ActualHeight>size.Height+1)
                    throw new Exception($"Sidebar entry {entry.Name} clipped at {size}");
                below=top+entry.ActualHeight;
            }
            window.SkipHistory.IsChecked=true;
            window.LivePreview.IsChecked=true;
            window.DraftPanel.Visibility=Visibility.Visible;
            window.LiveDraft.Text="Can you share the updated design with the team before Friday?";
            window.HomePage.UpdateLayout();
            window.DraftPanel.BringIntoView();
            Render("live-draft");
            window.DraftPanel.Visibility=Visibility.Collapsed;
            window.LivePreview.IsChecked=false;
            window.SkipHistory.IsChecked=false;
            window.HomePage.ScrollToTop();
            content.UpdateLayout();
            double Left(FrameworkElement element)=>element.TranslatePoint(new Point(),content).X;
            if(Math.Abs(Left(window.DictationHeading)-Left(window.MeetingHeading))>1 ||
               window.DictationHeading.FontSize!=window.MeetingHeading.FontSize ||
               window.DictationHeading.FontWeight!=window.MeetingHeading.FontWeight)
                throw new Exception("Record headers differ");
            if(Math.Abs(window.HotkeyHint.ActualHeight-window.MeetingHint.ActualHeight)>1)
                throw new Exception("Misaligned dictation controls");
            foreach(var preset in Enum.GetValues<FeedbackTheme>().Skip(1))
            {
                window.AnimationChoice.SelectedIndex=(int)preset;
                Render("theme-"+preset);
                if(preset is FeedbackTheme.Psychedelic or FeedbackTheme.PointCloud)
                {
                    var expected=window.Resources["AccentFillColorDefaultBrush"] as SolidColorBrush;
                    var applied=window.Resources["AccentButtonBackground"] as SolidColorBrush;
                    if(expected==null || applied==null || expected.Color!=applied.Color)
                        throw new Exception($"AccentButtonBackground not themed for {preset}");
                }
                var button=window.MeetingToggle;
                var label=button.Content?.ToString();
                if(label!="Record meeting" || button.ActualWidth<170 || button.ActualHeight<44 ||
                   button.TranslatePoint(new Point(),window.Stage).Y<window.Stage.ActualHeight)
                    throw new Exception($"Record button overlaps art or lost its label in {preset}");
                var glyph=(System.Windows.Controls.Border)button.Template.FindName("Glyph",button);
                if(glyph.Visibility!=Visibility.Visible || glyph.CornerRadius.TopLeft!=7)
                    throw new Exception("Missing record circle");
                button.Tag="stop";
                window.MeetingAction.Text="Stop meeting";
                content.UpdateLayout();
                if(glyph.CornerRadius.TopLeft!=2 || button.Content?.ToString()!="Stop meeting")
                    throw new Exception("Stop action did not update");
                foreach(double x in new[]{.15,.5,.85})
                {
                    var point=button.TranslatePoint(new Point(button.ActualWidth*x,button.ActualHeight/2),content);
                    // Raw visual hit tests also see the collapsed tour left by the previous size.
                    DependencyObject? hit=null;
                    VisualTreeHelper.HitTest(content,
                        element=>element is UIElement ui && (ui.Visibility!=Visibility.Visible || !ui.IsHitTestVisible)
                            ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
                        result=>{ hit=result.VisualHit; return HitTestResultBehavior.Stop; },
                        new PointHitTestParameters(point));
                    if(hit==null || (hit!=button && !button.IsAncestorOf(hit)))
                        throw new Exception($"Unreachable meeting control in {preset} at {size} {x} {point} hit={hit} {(hit as FrameworkElement)?.Name} enabled={button.IsEnabled}");
                }
                button.Tag="record";
                window.MeetingAction.Text="Record meeting";
            }
            window.AnimationChoice.SelectedIndex=0;
            content.UpdateLayout();
            if(window.Stage.Visibility==Visibility.Visible || window.LeftWave.Visibility!=Visibility.Visible ||
                window.MeetingAction.Visibility!=Visibility.Visible || window.MeetingToggle.Width!=80)
                throw new Exception("Default recorder not restored");
            FrameworkElement[] pickers=[window.NoteStyle,window.VoiceLimit];
            var bounds=pickers.Select(p=>new Rect(p.TranslatePoint(new Point(),window.MeetingOptions),p.RenderSize)).ToArray();
            if(bounds.Max(r=>r.Top)-bounds.Min(r=>r.Top)>1 || bounds.First().Left<0 ||
                bounds.Last().Right>window.MeetingOptions.ActualWidth || bounds[0].Right>bounds[1].Left || window.MeetingOptions.ActualHeight>80)
                throw new Exception($"Meeting options misaligned at {size} · {string.Join(", ",bounds)}");
            window.HomePage.Visibility=Visibility.Collapsed;
            window.LibraryNav.IsChecked=true;
            if(window.LibraryPersist.Visibility!=Visibility.Collapsed) throw new Exception("Auto-save visible on meetings");
            if(new FrameworkElement[]{window.DeleteNotes,window.NotesFolderButton,window.RefreshHistory}.Any(x=>x.Visibility==Visibility.Visible) ||
                window.LibraryMore.Visibility!=Visibility.Visible || window.DeleteNote.Visibility==Visibility.Visible)
                throw new Exception("Library actions should be under More");
            window.LibraryPage.Visibility=Visibility.Visible;
            window.LibraryResults.Visibility=Visibility.Visible;
            window.PageTitle.Text="Library";
            window.Files.ItemsSource=new[]{new MainWindow.Entry("","Meeting 2026-12-12 17-12-12",true){Heading=new(false,"","Pilot review")},
                new MainWindow.Entry("","Meeting 2026-12-12 15-10-09",true){Heading=new(true,"","Next steps")}};
            window.ShowNote("# Meeting · Dec 12, 2026\n\n## Attendees\n\nMic · Speaker 1\n\n## Summary\n\nThe team chose a smaller speech model for laptops after comparing memory use and speed. They will review feedback before expanding the trial.\n\n## Key discussion points\n\n- **Agreed** · Start with a small group. [E1 00:00:00 Mic · Speaker 1]\n\n## Action items\n\n- Confirm the test schedule · Owner: Unassigned · Due: Friday\n\n## Transcript\n\n[00:00:00] Mic · Speaker 1: We decided to use a smaller model on the laptops.",true);
            window.ReviewSpeakers.Visibility=window.LibraryTemplate.Visibility=window.RetrySummary.Visibility=Visibility.Visible;
            window.LibraryTemplate.SelectedIndex=5;
            var demo=((string)window.Preview.Document.Tag).Split(Notes.Divider);
            string shareable=Notes.WithDraft("# Meeting · Dec 12, 2026 · Pilot review"+Notes.Divider+demo[1],
                demo[0][demo[0].IndexOf("## Attendees",StringComparison.Ordinal)..].Trim());
            window.ShowNote(shareable,true);
            window.LibraryTemplate.SelectedIndex=1;
            Render("library");
            double edge=Left(window.PageTitle)+window.PageTitle.ActualWidth;
            foreach(FrameworkElement part in new FrameworkElement[]{window.Query,window.LibraryFilter,window.ExportTranscript,window.ReadNote,window.LibraryMore})
            {
                if(Left(part)<edge-1 || part.ActualWidth<(part==window.Query ? 120 : 36) || Left(part)+part.ActualWidth>size.Width)
                    throw new Exception($"Library actions overlap at {size} · {part.Name} {Left(part)} {part.ActualWidth} after {edge}");
                edge=Left(part)+part.ActualWidth;
            }
            FollowUpChecks.Layout(window,()=>Render("tasks"));
            if(window.CopyRecap.Visibility!=Visibility.Visible) throw new Exception("Review copy control hidden");
            // This screenshot pass arranges the content without a real Window.
            // Keep the fixture independent of the debounced asynchronous file search.
            window.ShowConfirmation("Review recap","Check quotes, names and sensitive details. Edits here affect only the clipboard.",
                "Copy",Notes.Recap(shareable),true,size.Height);
            Render("recap");
            window.HideConfirmation();
            content.UpdateLayout();
            VoiceChecks.Preview(window.LibraryAudio,()=>Render("listening"),()=>Render("listening-actions"));
            if(window.ReadNote.Visibility!=Visibility.Visible || window.ExportTranscript.Visibility!=Visibility.Visible || window.Preview.Document.Tag is not string note)
                throw new Exception("Reading mode missing");
            var reader=window.PrepareReader(new MainWindow.Entry("","Meeting demo",true),note);
            var page=(FrameworkElement)reader.Content;
            void ReaderShot(string name,Size viewport)
            {
                page.Measure(viewport);
                page.Arrange(new Rect(viewport));
                page.UpdateLayout();
                if(reader.Editing.Visibility==Visibility.Visible)
                {
                    var bounds=reader.Editing.TransformToAncestor(page).TransformBounds(new Rect(reader.Editing.RenderSize));
                    if(bounds.Top<0 || bounds.Bottom>viewport.Height || bounds.Left<0 || bounds.Right>viewport.Width ||
                       reader.ApplyEdit.ActualWidth<46 || reader.CancelEdit.ActualWidth<46 ||
                       reader.Scope.Visibility==Visibility.Visible && reader.Scope.ActualWidth<204)
                        throw new Exception($"Clipped {name} editor at {viewport} · {bounds} · {reader.Scope.ActualWidth}");
                }
                var shot=new RenderTargetBitmap((int)viewport.Width,(int)viewport.Height,96,96,PixelFormats.Pbgra32);
                shot.Render(page);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(shot));
                using var stream=File.Create($".local-build/{theme}-{viewport.Width}-{name}.png");
                encoder.Save(stream);
            }
            ReaderShot("reader",size);
            if(reader.Article.Document.FontSize<=window.Preview.Document.FontSize || !reader.Article.IsReadOnly)
                throw new Exception("Reading mode did not enlarge the note");
            var turn=(System.Windows.Documents.Paragraph)reader.Article.Document.Blocks.LastBlock;
            var speechRun=(System.Windows.Documents.Run)turn.Inlines.LastInline;
            reader.Article.Selection.Select(speechRun.ContentStart,speechRun.ContentStart.GetPositionAtOffset(2));
            reader.BeginEdit(true);
            if(reader.NewText.Text!="We") throw new Exception("Reader word selection");
            reader.NewText.Text="They";
            reader.Scope.SelectedIndex=2;
            ReaderShot("correction",size);
            if(size.Width==720) ReaderShot("correction",new Size(404,300));
            reader.BeginEdit(false);
            if(reader.SpeakerName.Text!="Speaker 1" || reader.EveryTurn.IsChecked==true) throw new Exception("Reader speaker selection");
            ReaderShot("speaker",size);
            if(size.Width==720) ReaderShot("speaker",new Size(404,300));
            if(size.Width==968)
            {
                string demoNote="# Meeting · Pilot review"+Notes.Divider+
                    "[00:00:02] File · Jordan: Who is coordinating the pilot with the design team?\n\n"+
                    "[00:00:06] File · Speaker 2: Mira will send the invitation on Thursday.\n\n"+
                    "[00:00:11] File · Jordan: Can we include the support team in the first group?\n\n"+
                    "[00:00:16] File · Speaker 2: Yes, I will ask Mira to include them.\n";
                reader.OpenNote(window,new MainWindow.Entry("","Review example",true),demoNote);
                page.UpdateLayout();
                var example=Notes.Review(demoNote)[1];
                reader.EditAt(example,0,4,true);
                reader.NewText.Text="Meera";
                reader.Scope.SelectedIndex=1;
                if(reader.Bulk.Content.ToString()!="Replace all in meeting (2)") throw new Exception("Example correction count");
                ReaderShot("correct-example",size);
                reader.EditAt(example,0,0,false);
                reader.SpeakerName.Text="Casey";
                ReaderShot("assign-example",size);
            }
            reader.Close();
            CheckRow();
            window.Files.SelectAll();
            content.UpdateLayout();
            if(window.DeleteNotes.Visibility!=Visibility.Visible || window.DeleteNotes.Content.ToString()!="Delete (2)" ||
                !window.DeleteNotes.IsEnabled || window.DeleteNote.Visibility==Visibility.Visible)
                throw new Exception("Several Library notes cannot be deleted together");
            CheckRow();
            window.Files.UnselectAll();
            if(window.Files.ActualWidth>241 || window.Preview.ActualWidth<=window.Files.ActualWidth) throw new Exception("Library list too wide");
            var item1=new MainWindow.Dictation(DateTime.Today,"Test dictation",Guid.NewGuid());
            var item2=item1 with {Id=Guid.NewGuid()};
            window.HistoryNav.IsChecked=true;
            if(window.Files.Items.Count!=0 || window.LibraryPersist.Visibility!=Visibility.Visible) throw new Exception("Stale library state in history");
            if(new FrameworkElement[]{window.DeleteNotes,window.NotesFolderButton,window.RefreshHistory}.Any(x=>x.Visibility!=Visibility.Visible) ||
                window.LibraryMore.Visibility==Visibility.Visible) throw new Exception("History lost its toolbar actions");
            window.LibraryResults.Visibility=Visibility.Visible;
            var history=new[]{new MainWindow.Entry(item1.FileName,"Dictation 2026-12-12 17-12-12",false,item1),
                new MainWindow.Entry(item2.FileName,"Dictation 2026-12-12 15-10-09",false,item2)};
            window.Files.ItemsSource=history;
            window.Files.SelectedIndex=0;
            if(!window.DeleteNotes.IsEnabled || window.SaveSession.Visibility!=Visibility.Visible) throw new Exception("Single selection unavailable");
            Render("history");
            if(window.ReadNote.Visibility!=Visibility.Collapsed || window.ExportTranscript.Visibility!=Visibility.Collapsed) throw new Exception("Reader on dictation");
            CheckRow();
            if(window.CopyHistory.ActualWidth>105) throw new Exception("Unexpected copy label");
            if(window.Teach.Visibility!=Visibility.Visible || window.CopyHistory.Visibility!=Visibility.Visible) throw new Exception("Missing History tools");
            window.Preview.SelectAll();
            window.Teach.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if(window.Heard.Text!="Test dictation" || window.DictionaryPage.Visibility!=Visibility.Visible) throw new Exception("Could not teach from History");
            window.Heard.Clear();
            window.HistoryNav.IsChecked=true;
            window.LibraryResults.Visibility=Visibility.Visible;
            window.Files.ItemsSource=history;
            window.Files.SelectAll();
            if(!window.DeleteNotes.IsEnabled || window.DeleteNotes.Content.ToString()!="Delete (2)" ||
                window.SaveSession.Visibility==Visibility.Visible) throw new Exception("Multiple selection unavailable");
            window.ConfirmTitle.Text="Delete 2 notes?";
            window.ConfirmDetails.Text="Quick dictation · 9:45 AM\nQuick dictation · 9:44 AM\n\nSession-only dictations cannot be recovered.";
            window.ConfirmAccept.Content="Delete";
            window.ConfirmAccept.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty,"DeleteInk");
            window.Confirmation.Visibility=Visibility.Visible;
            Render("confirm");
            window.Confirmation.Visibility=Visibility.Collapsed;
            window.Files.UnselectAll();
            if(window.DeleteNotes.IsEnabled) throw new Exception("Delete enabled without selection");
            if(!window.BrowseModels.IsEnabled || !window.BrowseButton.IsEnabled) throw new Exception("Storage actions unavailable");
            window.AnalyticsNav.IsChecked=true;
            Render("analytics");
            if(window.WeekChart.Items.Count!=7) throw new Exception("Missing week");
            window.DocsNav.IsChecked=true;
            window.FolderGuide.IsExpanded=true;
            Render("help");
            window.SettingsNavButton.IsChecked=true;
            window.PageTitle.Text="Settings";
            window.SettingsPage.ScrollToTop();
            Render("settings-index");
            window.SettingsQuery.Text="gpu";
            if(window.GoSpeechPanel.Visibility!=Visibility.Visible || window.GoAppearancePanel.Visibility==Visibility.Visible)
                throw new Exception("Settings keyword filtering failed");
            window.SettingsQuery.Text="this query has no match";
            if(window.SettingsEmpty.Visibility!=Visibility.Visible) throw new Exception("Missing empty result");
            window.SettingsQuery.Text="uninstall";
            if(window.GoGeneralPanel.Visibility!=Visibility.Visible ||
               window.SettingsTiles.Children.OfType<System.Windows.Controls.Button>().Count(b=>b.Visibility==Visibility.Visible)!=1)
                throw new Exception("Uninstall search should open General & updates only");
            ReliabilityChecks.CheckSettingsSearch(window);
            window.SettingsQuery.Clear();
            window.OpenSettingsGroup(window.GoAppearancePanel);
            window.AnimationChoice.SelectedIndex=1;
            Render("settings");
            if(window.SampleArt.Preset!=FeedbackTheme.SnowGlobe || window.SampleArt.ActualHeight<32 ||
                window.AnimationChoice.ActualWidth<130) throw new Exception("Theme preview missing");
            if(window.OverlayStyleChoice.Items.Count!=7 || window.OverlayStyleChoice.SelectedIndex!=(int)OverlayStyle.Studio ||
                window.ProcessingThemeChoice.SelectedIndex!=MainWindow.IndicatorThemeIndex("Match") ||
                window.IndicatorThemeChoice.SelectedIndex!=MainWindow.IndicatorThemeIndex("Match") ||
                window.OverlayPositionChoice.Items.Count!=3 || window.OverlayPositionChoice.SelectedIndex!=(int)OverlayPosition.BottomCenter ||
                !window.OverlayPreviewHint.Text.Contains("bottom center"))
                throw new Exception("Overlay position/style picker mismatch");
            if(window.BarSizeChoice.ActualWidth<130 || window.BarSizeLabel.Text!="100%") throw new Exception("Bar size slider missing");
            // Verify Indicator theme is completely independent from App theme:
            window.AnimationChoice.SelectedIndex=(int)FeedbackTheme.Default;
            window.IndicatorThemeChoice.SelectedIndex=MainWindow.IndicatorThemeIndex("TheOG");
            window.SetOverlayStyleSelection(OverlayStyle.Studio);
            window.SetOverlayPositionSelection(OverlayPosition.Cursor);
            content.UpdateLayout();
            if(window.SampleArt.Preset!=FeedbackTheme.Default || window.HeroArt.Preset!=FeedbackTheme.Default ||
                window.Resources["AccentButtonBackground"]!=null ||
                window.OverlayPreviewCustom.ThemePreset!=FeedbackTheme.TheOG)
                throw new Exception("Changing indicator theme unexpectedly mutated app theme");
            Render("settings-independent");
            // Verify Transcribing animation is independent and renders cleanly inside Studio:
            window.ProcessingThemeChoice.SelectedIndex=MainWindow.IndicatorThemeIndex("SnowGlobe");
            content.UpdateLayout();
            if(window.SampleArt.Preset!=FeedbackTheme.Default || window.HeroArt.Preset!=FeedbackTheme.Default ||
                window.Resources["AccentButtonBackground"]!=null ||
                window.IndicatorThemeChoice.SelectedIndex!=MainWindow.IndicatorThemeIndex("TheOG"))
                throw new Exception("Changing transcribing animation unexpectedly mutated app or indicator theme");
            if(window.ProcessingThemeChoice.ActualWidth<130)
                throw new Exception("ProcessingThemeChoice width too narrow");
            window.OverlayPreviewCustom.ExternalProcessingVisual=true;
            window.OverlayPreviewCustom.SetPreviewState(RibbonPhase.Processing,14,0.45,0.45,"Transcribing",true,180);
            RecordingOverlay.LayoutProcessRibbon(window.OverlayPreviewProcessRibbon,OverlayStyle.Studio);
            window.OverlayPreviewProcessRibbon.Preset=FeedbackTheme.SnowGlobe;
            window.OverlayPreviewProcessRibbon.LightTheme=false;
            window.OverlayPreviewProcessRibbon.Visibility=Visibility.Visible;
            window.OverlayPreviewProcessRibbon.Update(RibbonPhase.Processing,0.45,0.45,true);
            Render("settings-processing");
            window.ProcessingThemeChoice.SelectedIndex=0;
            content.UpdateLayout();
            if(window.OverlayPreviewCustom.ExternalProcessingVisual || window.OverlayPreviewProcessRibbon.Visibility==Visibility.Visible)
                throw new Exception("Resetting transcribing animation to Match style did not restore default visual");
            // Verify Match app links indicator theme to app theme when explicitly chosen:
            window.IndicatorThemeChoice.SelectedIndex=MainWindow.IndicatorThemeIndex("Match");
            window.AnimationChoice.SelectedIndex=(int)FeedbackTheme.Aurora;
            window.SetOverlayStyleSelection(OverlayStyle.Island);
            window.SetOverlayPositionSelection(OverlayPosition.Caret);
            content.UpdateLayout();
            if(window.OverlayPreviewCustom.ThemePreset!=FeedbackTheme.Aurora ||
                !window.OverlayPreviewHint.Text.Contains("text box"))
                throw new Exception("Match app did not link indicator theme to app theme");
            Render("settings-studio");
            window.IndicatorThemeChoice.SelectedIndex=MainWindow.IndicatorThemeIndex("Default");
            window.SetOverlayStyleSelection(OverlayStyle.Classic);
            Render("settings-classic");
            if(window.OverlayPreviewDot.ActualWidth>window.OverlayPreviewDotCol.ActualWidth+0.5)
                throw new Exception($"OverlayPreviewDot clipped inside column ({window.OverlayPreviewDot.ActualWidth} > {window.OverlayPreviewDotCol.ActualWidth})");
            window.SetOverlayStyleSelection(OverlayStyle.Helix);
            content.UpdateLayout();
            if(window.OverlayPreviewCustom.StylePreset!=OverlayStyle.Helix || window.OverlayPreviewFrame.Width!=92)
                throw new Exception("Helix style selection mismatch");
            Render("settings-helix");
            window.SetOverlayStyleSelection(OverlayStyle.Stream);
            content.UpdateLayout();
            if(window.OverlayPreviewCustom.StylePreset!=OverlayStyle.Stream || window.OverlayPreviewFrame.Width!=112)
                throw new Exception("Stream style selection mismatch");
            Render("settings-stream");
            window.SetOverlayStyleSelection(OverlayStyle.Studio);
            // Pointing at an entry shows that bar in the preview and changes nothing else.
            var preferences=(MainWindow.UserSettings)typeof(MainWindow).GetField("_settings",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
            string? savedStyle=preferences.OverlayStyle;
            double studioWidth=window.OverlayPreviewFrame.Width;
            foreach(var style in Enum.GetValues<OverlayStyle>())
            {
                window.HoverStyle((int)style);
                content.UpdateLayout();
                var (width,height,_)=RecordingOverlay.DimensionsFor(style);
                if(window.OverlayPreviewFrame.Width!=width || window.OverlayPreviewFrame.Height!=height)
                    throw new Exception($"Pointing at {style} does not preview it");
                if(window.OverlayStyleChoice.SelectedIndex!=(int)OverlayStyle.Studio || preferences.OverlayStyle!=savedStyle)
                    throw new Exception($"Pointing at {style} changed the chosen style");
            }
            Render("settings-hover");
            window.HoverStyle(null);
            content.UpdateLayout();
            if(window.OverlayPreviewFrame.Width!=studioWidth || window.OverlayPreviewCustom.StylePreset!=OverlayStyle.Studio)
                throw new Exception("Closing the style list did not restore the chosen style");
            window.IndicatorThemeChoice.SelectedIndex=MainWindow.IndicatorThemeIndex("Match");
            window.ProcessingThemeChoice.SelectedIndex=MainWindow.IndicatorThemeIndex("Match");
            window.SetOverlayPositionSelection(OverlayPosition.BottomCenter);
            window.SettingsPage.ScrollToTop();
            window.AnimationChoice.SelectedIndex=0;
            window.DictionaryNav.IsChecked=true;
            Render("dictionary");
            window.SnippetsTab.IsChecked=true;
            Render("snippets");
            window.SpellingsTab.IsChecked=true;
            window.SettingsNavButton.IsChecked=true;
            window.OpenSettingsGroup(window.GoSpeechPanel);
            window.SettingsPage.UpdateLayout();
            window.HardwareGuide.IsExpanded=true;
            window.SettingsPage.UpdateLayout();
            window.SettingsPage.ScrollToVerticalOffset(window.HardwareGuide.TranslatePoint(new Point(),window.SettingsPage).Y+window.SettingsPage.VerticalOffset-10);
            Render("hardware");
            window.ReviewPlan.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Render("plan-review");
            window.SkipTour.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            window.HardwareGuide.IsExpanded=false;
            window.SettingsPage.UpdateLayout();
            foreach(var button in window.SettingsTiles.Children.OfType<System.Windows.Controls.Button>())
            {
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                window.SettingsPage.UpdateLayout();
                if(window.PageTitle.Text!=button.Content.ToString() || window.SettingsIndex.Visibility!=Visibility.Collapsed ||
                    window.BackSettings.Visibility!=Visibility.Visible || window.SettingsPage.VerticalOffset!=0)
                    throw new Exception("Settings navigation "+button.Name);
                if(button==window.GoPrivacyPanel)
                {
                    window.FolderLabel.Text=@"C:\Users\Alex\Documents\Meeting notes";
                    window.ModelsPath.Text=@"D:\Whisper Windows Models";
                    window.DataPath.Text=@"C:\Users\Alex\AppData\Local\Whisper Windows";
                    window.AudioPath.Text=window.DataPath.Text+@"\Temp";
                }
                if(button==window.GoGeneralPanel && (!window.UninstallButton.IsEnabled ||
                    !window.CheckUpdates.IsEnabled || window.UninstallButton.Visibility!=Visibility.Visible))
                    throw new Exception("App maintenance actions unavailable");
                Render(button.Name);
                if(window.SettingsPage.ScrollableWidth>0) throw new Exception("Settings overflow in "+button.Name);
                window.BackSettings.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if(window.SettingsIndex.Visibility!=Visibility.Visible) throw new Exception("Return to Settings");
            }
            window.OpenSettingsGroup(window.GoSpeechPanel);
            content.UpdateLayout();
            var info=(System.Windows.Controls.Primitives.ToggleButton)window.SpeechHeading.Template.FindName("Info",window.SpeechHeading);
            var infoText=(System.Windows.Controls.TextBlock)window.SpeechHeading.Template.FindName("InfoText",window.SpeechHeading);
            if(infoText.Visibility!=Visibility.Collapsed || infoText.Text.Length>155) throw new Exception("Setting help should start closed");
            info.IsChecked=true;
            Render("setting-help");
            if(infoText.Visibility!=Visibility.Visible || infoText.ActualHeight<12) throw new Exception("Setting help inaccessible");
            info.IsChecked=false;
            window.OpenSettingsGroup(window.GoMeetingPanel);
            var originalSpeaker=window.VoiceMode.SelectedIndex;
            window.VoiceMode.SelectedIndex=3;
            if(window.VoiceLimit.IsEnabled || !window.VoiceLimit.ToolTip.ToString()!.Contains("Settings")) throw new Exception("Record does not say why the speaker limit is off");
            window.VoiceMode.SelectedIndex=2;
            if(!window.VoiceLimit.IsEnabled) throw new Exception("Speaker setting did not update Record");
            window.VoiceMode.SelectedIndex=originalSpeaker;
            window.OpenSettingsGroup(window.GoSpeechPanel);
            void Meeting(MeetingBundle bundle)=>window.MeetingAsr.SelectedItem=MeetingChoice.Find(bundle.Name);
            Meeting(MeetingBundle.Parakeet);
            Render("parakeet");
            if(!window.AsrHint.Text.Contains("25 European") || window.SpeechPicker.Items.Count!=6 || window.MeetingAsr.Items.Count!=4)
                throw new Exception("Meeting override or primary models missing");
            Meeting(MeetingBundle.CohereLarge);
            Render("cohere-large");
            if(!window.AsrHint.Text.Contains("graphics card") || window.CohereRow.Visibility!=Visibility.Collapsed)
                throw new Exception("Cohere Transcribe 2 hint missing");
            Meeting(MeetingBundle.Cohere);
            window.CohereLanguage.SelectedValue="fr";
            Render("cohere");
            if(window.CohereRow.Visibility!=Visibility.Visible || window.CohereLanguage.Items.Count!=14 ||
               window.CohereLanguage.SelectedValue as string!="fr" || !window.AsrHint.Text.Contains("14 languages"))
                throw new Exception("Cohere language control");
            window.MeetingAsr.SelectedIndex=0;
            if(window.CohereRow.Visibility!=Visibility.Collapsed) throw new Exception("Unexpected language override");
            window.OpenSettingsGroup(window.GoSpeechPanel);
            window.SpeechPicker.SelectedItem=SpeechChoice.Find(MeetingBundle.Cohere.Name);
            if(!window.PrimaryHint.Text.Contains("14 languages")) throw new Exception("Dictation Nano choice missing");
            Render("dictation-nano");
            window.SpeechPicker.SelectedItem=SpeechChoice.Find(MeetingBundle.Parakeet.Name);
            if(!window.PrimaryHint.Text.Contains("25 European") || !window.AsrHint.Text.Contains("One speech model"))
                throw new Exception("Shared Parakeet choice missing");
            Render("shared-parakeet");
            var tiny=SpeechChoice.Find(MeetingBundle.Tiny.Name);
            window.SpeechPicker.SelectedItem=tiny;
            if(!window.PrimaryHint.Text.Contains("8 languages")) throw new Exception("TinyASR choice missing");
            Render("tiny");
            var live=(MainWindow.UserSettings)typeof(MainWindow).GetField("_settings",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
            void Languages()=>typeof(MainWindow).GetMethod("UpdateLanguage",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(window,null);
            var earlier=(live.Speech,live.CohereLanguage);
            (live.Speech,live.CohereLanguage,live.TinyLanguage)=(tiny.Name,"de",null);
            Languages();
            if(window.LanguagePicker.Items.Count!=8 || window.LanguagePicker.SelectedValue as string!="de")
                throw new Exception("TinyASR didn't start from the Nano language");
            live.TinyLanguage="uk";
            Languages();
            if(window.LanguagePicker.SelectedValue as string!="uk") throw new Exception("TinyASR language wasn't shown");
            (live.Speech,live.CohereLanguage)=earlier;
            live.TinyLanguage=null;
            Languages();
            window.SpeechPicker.SelectedIndex=0;
            window.OpenSettingsGroup(window.GoDictationPanel);
            foreach(System.Windows.Controls.RadioButton option in window.Cleanup.Children)
            {
                option.IsChecked=true;
                if(window.Cleanup.Children.Cast<System.Windows.Controls.RadioButton>().Count(r=>r.IsChecked==true)!=1)
                    throw new Exception("Cleanup options must be mutually exclusive");
            }
            ((System.Windows.Controls.RadioButton)window.Cleanup.Children[2]).IsChecked=true;
            window.AutoCutoff.SelectedIndex=4;
            Render("tools");
            var saved=(MainWindow.UserSettings)typeof(MainWindow).GetField("_settings",
                System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
            foreach(var (command,enabled) in new (System.Windows.Controls.CheckBox,Func<bool>)[]{(window.SpokenLists,()=>saved.SpokenLists),
                (window.SmartFormat,()=>saved.SmartFormat),(window.SmartEdit,()=>saved.SmartEdit)})
            {
                if(!window.SettingsPage.IsAncestorOf(command) || command.ActualWidth<30) throw new Exception("Voice command missing from Settings");
                foreach(bool value in new[]{true,false})
                {
                    command.IsChecked=value;
                    command.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    if(enabled()!=value) throw new Exception("Voice command switch did not update preferences");
                }
            }
            foreach(System.Windows.Controls.RadioButton option in window.Cleanup.Children)
                if(option.IsChecked!=true && option.Foreground is SolidColorBrush brush && theme=="dark" &&
                   brush.Color.R+brush.Color.G+brush.Color.B<300) throw new Exception("Dark cleanup label on dark surface");
            window.OpenSettingsGroup(window.GoGeneralPanel);
            window.SettingsPage.ScrollToBottom();
            Render("updates");
            window.OpenSettingsGroup(window.GoMeetingPanel);
            content.UpdateLayout();
            window.SettingsPage.ScrollToVerticalOffset(window.SummaryCard.TranslatePoint(new Point(),window.SettingsPage).Y+window.SettingsPage.VerticalOffset);
            Render("summary");
            if(window.Advice.Text!="") throw new Exception("Summary in use is repeated below the list");
            if(window.Suggestions.SelectedItem==null || window.Suggestions.DisplayMemberPath!="Label" ||
                window.Suggestions.Items.Count!=LocalSummary.Offered(null).Count()+2 || window.GetSummary.IsEnabled)
                throw new Exception("Invalid summary picker");
            window.Suggestions.SelectedItem=window.Suggestions.Items.Cast<object>()
                .Single(x=>x.ToString()!.Contains("Instruct 2507"));
            if(!window.GetSummary.IsEnabled || !Equals(window.GetSummary.Content,"Download & use") || window.Advice.Text!="In use now · Source excerpts")
                throw new Exception("Pending summary change is unreachable "+window.Advice.Text);
            Render("summary-change");
            window.Suggestions.SelectedIndex=1;
            window.HomePage.Visibility=Visibility.Visible;
            window.SettingsPage.Visibility=Visibility.Collapsed;
            window.PageTitle.Text="Record";
            int level=saved.CleanupLevel, cutoff=saved.AutoCutoffMinutes;
            (saved.CleanupLevel,saved.AutoCutoffMinutes)=(1,90);
            window.OpenTour();
            window.TourLanguages.SelectedValue="en";
            window.ShowStep(MainWindow.CleanupStep);
            Render("tour-first-cleanup");
            if(((System.Windows.Controls.RadioButton)window.TourCleanup.Children[1]).IsChecked!=true) throw new Exception("Cleaning doesn't start on Light");
            window.ShowStep(MainWindow.MeetingStep);
            if(!window.TourDetail.Text.Contains("1 hour 30 min")) throw new Exception("The tour doesn't mention the recording limit");
            (saved.CleanupLevel,saved.AutoCutoffMinutes)=(level,cutoff);
            window.OpenTour();
            window.TourLanguages.SelectedValue="en";
            for(int i=0;i<=MainWindow.ReadyStep;i++)
            {
                window.ShowStep(i);
                Render("tour"+i);
                if(window.TourNext.ActualWidth<50 || window.TourNext.ActualHeight<15) throw new Exception("Missing tour action");
                if(window.StepText.Text!=$"Step {i+1} of 5") throw new Exception("Unexpected tour step "+window.StepText.Text);
            }
            if(!window.TourNotice.Text.Contains("Nano") || !window.TourNotice.Text.Contains("Source excerpts") || !window.TourNotice.Text.Contains("cleanup · Medium"))
                throw new Exception("Unexpected tour defaults "+window.TourNotice.Text);
            window.ShowStep(MainWindow.LanguageStep);
            var nano=SpeechChoice.Find(MeetingBundle.Cohere.Name);
            foreach(var code in new[]{"fr","ja","european","auto","en"})
            {
                window.TourLanguages.SelectedValue=code;
                var speech=(SpeechChoice)window.TourModel.SelectedItem;
                if(code.Length==2 ? speech!=nano || window.TourCohereLanguage.SelectedValue as string!=code : speech==nano)
                    throw new Exception($"Unexpected speech model for {code}: {speech.Label}");
                if(window.TourCohereRow.Visibility!=Visibility.Collapsed) throw new Exception("Asked for the language twice");
                if(!window.TourPick.Text.Contains(speech.Label.Split(" · ")[0])) throw new Exception("The tour doesn't name its pick");
            }
            window.TourLanguages.SelectedValue="auto";
            window.TourModel.SelectedItem=nano;
            if(window.TourCohereRow.Visibility!=Visibility.Visible) throw new Exception("Missing dictation language for Nano");
            Render("tour-nano");
            window.TourModel.SelectedItem=tiny;
            if(window.TourTinyRow.Visibility!=Visibility.Visible || window.TourCohereRow.Visibility!=Visibility.Collapsed)
                throw new Exception("Missing dictation language for TinyASR");
            window.TourTinyLanguage.SelectedValue="ru";
            Render("tour-tiny");
            window.ShowStep(MainWindow.ReadyStep);
            if(!window.TourNotice.Text.Contains("TinyASR") || !window.TourNotice.Text.Contains("Russian") || window.TourTinyRow.Visibility!=Visibility.Collapsed)
                throw new Exception("Missing TinyASR language from the review "+window.TourNotice.Text);
            window.ShowStep(MainWindow.LanguageStep);
            window.TourModel.SelectedItem=nano;
            window.TourAdvanced.IsExpanded=true;
            Render("tour-advanced");
            foreach(var choice in new System.Windows.Controls.ComboBox[]{window.TourModel,window.TourAsr,window.TourSummary,window.TourVoice,window.TourNotes})
                if(choice.ActualWidth<200 || choice.SelectedItem==null) throw new Exception("Missing advanced choice "+choice.Name);
            window.TourAdvanced.IsExpanded=false;
            window.ShowStep(MainWindow.CleanupStep);
            string[] cleaned=[MainWindow.CleanupSample,"I, I can meet on Tuesday, sorry, no, Friday.","I, I can meet on Friday.","I can meet on Friday."];
            for(int i=3;i>=0;i--)
            {
                ((System.Windows.Controls.RadioButton)window.TourCleanup.Children[i]).IsChecked=true;
                if(window.TourCleaned.Text!=cleaned[i]) throw new Exception("Cleaning example "+window.TourCleaned.Text);
            }
            ((System.Windows.Controls.RadioButton)window.TourCleanup.Children[1]).IsChecked=true;
            if(saved.CleanupLevel==1) throw new Exception("The tour changed cleanup before it was applied");
            window.ShowStep(MainWindow.MeetingStep);
            if(window.TourAiPanel.Visibility==Visibility.Visible)
            {
                void Tick(bool on)
                {
                    window.TourAi.IsChecked=on;
                    window.TourAi.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                }
                if(window.TourAi.IsChecked==true) throw new Exception("AI summaries must start off");
                Tick(true);
                Render("tour-ai");
                if(!window.TourSummary.SelectedItem.ToString()!.Contains(((Notes.Choice)window.TourAi.Tag).Name.Replace("llama.cpp · ","")))
                    throw new Exception("The AI option chose another model");
                Tick(false);
                if(!window.TourSummary.SelectedItem.ToString()!.Contains("Source excerpts")) throw new Exception("Turning AI off lost the excerpts");
            }
            window.ShowStep(MainWindow.LanguageStep);
            window.TourModel.SelectedIndex=0;
            window.TourAsr.SelectedItem=MeetingChoice.Find(MeetingBundle.Cohere.Name);
            window.TourCohereLanguage.SelectedValue="ja";
            if(window.TourCohereRow.Visibility!=Visibility.Visible) throw new Exception("Missing meeting language for Nano");
            window.ShowStep(MainWindow.ReadyStep);
            if(!window.TourNotice.Text.Contains("Japanese") || window.TourCohereRow.Visibility!=Visibility.Collapsed)
                throw new Exception("Missing audio language from Cohere review");
            window.TourAsr.SelectedIndex=0;
            void CheckRow()
            {
                var bar=window.NoteToolbar;
                double right=0;
                if(window.LibraryPersist.Visibility==Visibility.Visible && (window.LibraryPersist.ActualWidth+0.5<window.LibraryPersist.DesiredSize.Width ||
                    window.LibraryPersist.ActualWidth<(bar.ActualWidth<860 ? 85 : 172)))
                    throw new Exception($"Auto-save label was truncated (actual={window.LibraryPersist.ActualWidth}, desired={window.LibraryPersist.DesiredSize.Width})");
                foreach(FrameworkElement action in bar.Children)
                {
                    if(action.Visibility!=Visibility.Visible) continue;
                    var pos=action.TranslatePoint(new Point(),bar);
                    if(pos.X<right-1 || pos.Y<0 || pos.Y+action.ActualHeight>bar.ActualHeight+1 ||
                       action.ActualWidth+1<action.DesiredSize.Width-action.Margin.Left-action.Margin.Right ||
                       pos.X+action.ActualWidth>bar.ActualWidth+1 || action.ActualWidth<30)
                        throw new Exception($"Clipped {action.Name} at {size.Width}, x={pos.X}, width={action.ActualWidth}, row={bar.ActualWidth}");
                    right=pos.X+action.ActualWidth;
                }
            }
            void Render(string page)
            {
                static void Reset(DependencyObject element)
                {
                    if(element is UIElement ui) ui.InvalidateMeasure();
                    for(int i=0;i<VisualTreeHelper.GetChildrenCount(element);i++) Reset(VisualTreeHelper.GetChild(element,i));
                }
                Reset(content);
                ((System.Windows.Controls.Grid)content).Background=theme=="light"?Brushes.White: new SolidColorBrush(Color.FromRgb(24,25,31));
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
                var image=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
                image.Render(content);
                var png=new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using var file=File.Create($".local-build/{theme}-{size.Width}-{page}.png");
                png.Save(file);
            }
        }
        using var process=System.Diagnostics.Process.GetCurrentProcess();
        int? baselineHandles=null;
        for(int batch=0;batch<4;batch++)
        {
            for(int i=0;i<50;i++)
            {
                window.OpenTour();
                for(int step=0;step<=MainWindow.ReadyStep;step++) window.ShowStep(step);
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            process.Refresh();
            baselineHandles ??= process.HandleCount;
            if (process.HandleCount - baselineHandles.Value > 200)
                throw new Exception($"Handle leak detected during tour cycles: {baselineHandles.Value} -> {process.HandleCount}");
            Console.WriteLine($"{theme} {(batch+1)*50} tour cycles, managed heap {GC.GetTotalMemory(true)} bytes, {process.HandleCount} handles");
        }
        Console.WriteLine($"PASS {theme} layouts");
    }
}
