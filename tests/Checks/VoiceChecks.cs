using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WhisperWindows;

internal static class VoiceChecks
{
    private sealed class Output : ISummaryVoice
    {
        public string[] Voices=>["Mock"];
        public bool Done {get;set;}
        public string Said="";
        public bool Disposed;
        public bool Paused;
        public void Start(string text,string? name,int speed)=>Said=text;
        public void SetRate(int rate) { }
        public void Pause()=>Paused=true;
        public void Resume()=>Paused=false;
        public void Dispose()=>Disposed=true;
    }

    internal static void Controls(SummaryPlayer library,SummaryPlayer reader,Action<ButtonBase> click)
    {
        var first=new Output();
        var second=new Output();
        library.CreateEngine=()=>first;
        reader.CreateEngine=()=>second;
        click(library.Listen);
        if(!first.Said.Contains("Hello") || first.Said.Contains("Test test") || first.Said.Contains("E3"))
            throw new Exception("Read-aloud scope");
        click(library.Listen);
        if(!first.Paused) throw new Exception("Pause");
        click(library.Listen);
        if(first.Paused) throw new Exception("Resume");
        click(reader.Listen);
        if(!first.Disposed || second.Said!=first.Said) throw new Exception("Multiple speakers");
        click(reader.StopButton);
        if(!second.Disposed) throw new Exception("Stop");
        var complete=new Output {Done=true};
        library.CreateEngine=()=>complete;
        click(library.Listen);
        library.Poll();
        if(!complete.Disposed || library.ListenLabel.Text!="Read summary aloud") throw new Exception("End playback");
        var blocked=new Output();
        reader.CreateEngine=()=>blocked;
        click(reader.Listen);
        reader.IsEnabled=false;
        if(!blocked.Disposed) throw new Exception("Recording must interrupt TTS");
        reader.IsEnabled=true;
        reader.SetNote("## Transcript\n[00:00:01] Mic: Hello");
        if(reader.Visibility!=Visibility.Collapsed) throw new Exception("Reading a transcript");
        Navigate(reader,click);
        Console.WriteLine("PASS playback scope, view switch, pause, skip, section menu, progress, interruption and recovery");
    }

    private static void Navigate(SummaryPlayer player,Action<ButtonBase> click)
    {
        const string note="## Summary\nReviewed.\n## Key discussion points\nFinances.\n## Action items\nBook travel.";
        var outputs=new List<Output>();
        player.CreateEngine=()=>{ var output=new Output(); outputs.Add(output); return output; };
        player.SetNote(note);
        click(player.Listen);
        if(player.Previous.IsEnabled || !player.Next.IsEnabled || !outputs.Single().Said.Contains("Reviewed.")
            || player.Position.Text!="1 of 3 · Summary") throw new Exception("Initial section");
        click(player.Next);
        if(!outputs[0].Disposed || outputs.Count!=2 || outputs[1].Said!="Key discussion points.\nFinances.")
            throw new Exception("Next section");
        click(player.Listen);
        click(player.Previous);
        player.Poll();
        if(outputs.Count!=2 || !outputs[1].Disposed || player.ListenLabel.Text!="Resume" || player.Previous.IsEnabled)
            throw new Exception("Skipping while paused must stay silent");
        click(player.Listen);
        var resumed=outputs[2];
        if(resumed.Said!=outputs[0].Said) throw new Exception("Resume didn't start the selected section");
        resumed.Done=true;
        player.Poll();
        player.Poll();
        if(player.Next.IsEnabled || player.Position.Text!="3 of 3 · Action items" || !resumed.Said.Contains("Book travel."))
            throw new Exception("Sequential playback");
        player.Poll();
        if(!resumed.Disposed || player.ChooseSection.Visibility!=Visibility.Visible)
            throw new Exception("Multi-section completion");
        static void OnlyActions(ContextMenu menu)
        {
            var item=menu.Items.OfType<MenuItem>().Single(i=>Equals(i.Header,"Action items"));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        var interruptedMenu=player.SectionMenu();
        player.IsEnabled=false;
        player.IsEnabled=true;
        OnlyActions(interruptedMenu);
        if(outputs.Count!=3) throw new Exception("Stale menu after recording");
        OnlyActions(player.SectionMenu());
        if(player.Previous.Visibility!=Visibility.Collapsed || outputs[3].Said!="Action items.\nBook travel.")
            throw new Exception("Isolated action items");
        var old=player.SectionMenu();
        player.SetNote("## Summary\n"+new string('a',2500));
        OnlyActions(old);
        if(!outputs[3].Disposed || outputs.Count!=4 || player.ChooseSection.Visibility!=Visibility.Collapsed)
            throw new Exception("Stale menu played a replacement note");
        click(player.Listen);
        var longSpeech=outputs[4];
        if(!player.Position.Text.EndsWith("Part 1 of 3") || longSpeech.Said.Length>SummarySpeech.Section.MaxPart)
            throw new Exception("Missing bounded playback");
        longSpeech.Done=true;
        player.Poll();
        if(!player.Position.Text.EndsWith("Part 2 of 3")) throw new Exception("Long playback stalled");
        click(player.Listen);
        player.Poll();
        if(!player.Position.Text.EndsWith("Part 2 of 3")) throw new Exception("Pause advanced");
        player.IsEnabled=false;
        player.IsEnabled=true;
        if(!longSpeech.Disposed || player.StopButton.Visibility!=Visibility.Collapsed)
            throw new Exception("Recording interrupted long speech incorrectly");
        player.CreateEngine=()=>throw new InvalidOperationException("No voice installed");
        click(player.Listen);
        if(player.Failure.Visibility!=Visibility.Visible || player.ListenLabel.Text!="Read summary aloud")
            throw new Exception("Voice failure not recoverable");
        player.CreateEngine=()=>new Output();
        click(player.Listen);
        if(player.Failure.Visibility!=Visibility.Collapsed) throw new Exception("Error survived retry");
        click(player.StopButton);
        player.SetNote(null);
    }

    internal static void Preview(SummaryPlayer player,Action render,Action renderActions)
    {
        var factory=player.CreateEngine;
        try
        {
            player.CreateEngine=()=>new Output();
            if(player.ActualHeight>39 || player.ChooseSection.ActualHeight<30)
                throw new Exception("Missing single-row section selector");
            player.Listen.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            player.Next.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            render();
            if(player.Position.Text!="2 of 3 · Key discussion points" || player.ActualHeight>66 || player.Next.ActualHeight<30 ||
                player.Options.TranslatePoint(new Point(player.Options.ActualWidth,0),player).X>player.ActualWidth+1)
                throw new Exception($"Clipped reading controls at {player.ActualWidth}×{player.ActualHeight}");
            player.Next.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            renderActions();
            if(player.Position.Text!="3 of 3 · Action items" || player.Next.IsEnabled)
                throw new Exception("Last section should show action items and disable Next");
            player.Listen.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            player.UpdateLayout();
            if(player.ActualHeight>66) throw new Exception("Paused controls wrapped to a second row");
        }
        finally { player.Stop(); player.CreateEngine=factory; }
    }

    internal static void Live()
    {
        // No speaker output, microphone, files or personal text used.
        using var installed=new LocalVoice(true);
        foreach(var name in installed.Voices)
        {
            using var voice=new LocalVoice(true);
            voice.Start(SummarySpeech.Extract("## Summary\nThe team will review the report on Friday.\n## Transcript\nPrivate."),name,0);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(!voice.Done && clock.Elapsed.TotalSeconds<20) Thread.Sleep(20);
            if(!voice.Done || voice.TestBytes<4000) throw new Exception("No speech from "+name);
            int first=voice.TestBytes;
            voice.Start("Action items. Prepare the report.",name,2);
            while(!voice.Done && clock.Elapsed.TotalSeconds<40) Thread.Sleep(20);
            if(!voice.Done || voice.TestBytes<=first) throw new Exception("No additional speech from "+name);
            Console.WriteLine($"PASS {name} produced {voice.TestBytes} bytes for two sections in memory in {clock.ElapsedMilliseconds}ms.");
        }
    }
}
