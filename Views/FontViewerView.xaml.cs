using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FlowZip.Views;

public partial class FontViewerView : UserControl
{
    private readonly System.Windows.Media.FontFamily? _loadedFont;

    public FontViewerView(string fontPath)
    {
        InitializeComponent();
        string fileName = Path.GetFileName(fontPath);
        try
        {
            var families = Fonts.GetFontFamilies(new Uri(fontPath));
            _loadedFont = families.FirstOrDefault();
            FontNameText.Text = $"🔤 {_loadedFont?.Source.Split('#').LastOrDefault() ?? fileName}";
        }
        catch
        {
            FontNameText.Text = $"🔤 {fileName}";
        }
        RenderSamples();
    }

    private void OnSampleChanged(object sender, TextChangedEventArgs e) => RenderSamples();

    private void RenderSamples()
    {
        if (PreviewStack == null) return;
        PreviewStack.Children.Clear();
        string text = SampleInputBox.Text;
        int[] sizes = { 14, 18, 24, 34, 48, 64 };
        foreach (int sz in sizes)
        {
            PreviewStack.Children.Add(new TextBlock
            {
                Text = $"{sz} px",
                Foreground = (System.Windows.Media.Brush)FindResource("AccentCyanBrush"),
                FontSize = 11,
                Margin = new Thickness(0, 8, 0, 2)
            });
            PreviewStack.Children.Add(new TextBlock
            {
                Text = text,
                FontFamily = _loadedFont ?? new System.Windows.Media.FontFamily("Microsoft YaHei UI"),
                FontSize = sz,
                Foreground = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });
        }
    }
}
