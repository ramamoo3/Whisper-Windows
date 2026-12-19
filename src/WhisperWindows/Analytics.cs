using System.Text.RegularExpressions;
using System.Windows;

namespace WhisperWindows;

internal sealed record UsageDay(DateOnly Date,int Dictations=0,int Words=0,double Seconds=0,int Meetings=0,double MeetingSeconds=0)
{
    internal UsageDay Add(string? text,TimeSpan duration)
    {
        if(text==null) return this with { Meetings=Meetings+1,MeetingSeconds=MeetingSeconds+duration.TotalSeconds };
        int words=Regex.Count(text,@"[\p{L}\p{N}]+(?:['’\-][\p{L}\p{N}]+)*");
        return this with { Dictations=Dictations+1,Words=Words+words,Seconds=Seconds+duration.TotalSeconds };
    }
}

public partial class MainWindow
{
    private void Analytics_Click(object sender,RoutedEventArgs e)
    {
        CancelShortcutChange();
        _search?.Cancel();
        DictionaryPage.Visibility=KeysPage.Visibility=DocsPage.Visibility=HomePage.Visibility=SettingsPage.Visibility=LibraryPage.Visibility=Visibility.Collapsed;
        AnalyticsPage.Visibility=Visibility.Visible;
        PageTitle.Text="Analytics";
        RenderUsage();
    }

    private void TrackUsage(string? text,TimeSpan duration)
    {
        if(!_settings.CountUsage) return;
        var today=DateOnly.FromDateTime(DateTime.Today);
        var days=_settings.ActivityDays??=[];
        days.RemoveAll(x=>x==null || x.Date<today.AddDays(-29) || x.Date>today);
        var previous=days.Find(x=>x.Date==today) ?? new UsageDay(today);
        days.RemoveAll(x=>x.Date==today);
        days.Add(previous.Add(text,duration));
        SaveSettingsBackground();
        if(AnalyticsPage.IsVisible) RenderUsage();
    }

    internal void RenderUsage()
    {
        var today=DateOnly.FromDateTime(DateTime.Today);
        var days=(_settings.ActivityDays??[])
            .Where(d=>d!=null && d.Date>=today.AddDays(-29) && d.Date<=today)
            .GroupBy(d=>d.Date)
            .Select(g=>new UsageDay(
                g.Key,
                g.Sum(x=>Math.Max(0,x.Dictations)),
                g.Sum(x=>Math.Max(0,x.Words)),
                g.Sum(x=>Math.Max(0,x.Seconds)),
                g.Sum(x=>Math.Max(0,x.Meetings)),
                g.Sum(x=>Math.Max(0,x.MeetingSeconds))))
            .ToList();
        int words=days.Sum(d=>d.Words);
        double seconds=days.Sum(d=>d.Seconds);
        static string Duration(double s)=>s<60 ? $"{s:0} sec" : s<3600 ? $"{s/60:0} min" : $"{s/3600:0.#} hr";
        TotalWords.Text=words.ToString("N0");
        TotalDictations.Text=days.Sum(x=>x.Dictations).ToString("N0");
        DictationTime.Text=Duration(seconds);
        SpeechRate.Text=seconds>0 ? $"{words*60/seconds:N0}" : "—";
        MeetingCount.Text=days.Sum(d=>d.Meetings).ToString("N0");
        MeetingTime.Text=Duration(days.Sum(d=>d.MeetingSeconds));
        var week=Enumerable.Range(-6,7).Select(i=>days.Find(x=>x.Date==today.AddDays(i))??new UsageDay(today.AddDays(i))).ToList();
        int max=Math.Max(1,week.Max(d=>d.Words));
        WeekChart.ItemsSource=week.Select(d=>new
        {
            Label=d.Date==today?"Today":d.Date.ToString("ddd"),
            Count=d.Words.ToString("N0"),Height=d.Words==0?0:Math.Max(3,80d*d.Words/max),
            Detail=$"{d.Date:MMM d} · {d.Words:N0} words · {d.Dictations} dictations"
        }).ToList();
        UsageEnabled.IsChecked=_settings.CountUsage;
        ResetUsage.IsEnabled=days.Count!=0;
    }

    private void CountUsage_Click(object sender,RoutedEventArgs e)
    {
        bool previous=_settings.CountUsage;
        _settings.CountUsage=UsageEnabled.IsChecked==true;
        if(!SaveSettings())
        {
            _settings.CountUsage=previous;
            UsageEnabled.IsChecked=previous;
            UsageMessage.Text="Could not save your preference.";
            return;
        }
        if(!_settings.CountUsage) _speechCosts.Clear();
        UsageMessage.Text="";
    }

    private async void ResetUsage_Click(object sender,RoutedEventArgs e)
    {
        if(!await ConfirmAsync("Clear analytics?","Your notes and dictation history will stay in place.","Clear totals")) return;
        var previous=_settings.ActivityDays;
        _settings.ActivityDays=[];
        if(!SaveSettings())
        {
            _settings.ActivityDays=previous;
            UsageMessage.Text="Could not save the reset.";
            return;
        }
        _speechCosts.Clear();
        UsageMessage.Text="Activity totals cleared.";
        RenderUsage();
    }
}
