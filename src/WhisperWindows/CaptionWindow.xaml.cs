using System.Windows;

namespace WhisperWindows;

public partial class CaptionWindow : Window
{
    internal CaptionWindow()=>InitializeComponent();
    internal void Publish(string text)
    {
        bool follow=Scroll.ScrollableHeight-Scroll.VerticalOffset<8;
        CaptionText.Text=text.Length==0?"Listening…":text;
        if(follow) Scroll.ScrollToEnd();
    }
}
