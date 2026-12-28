using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace FlowZip.Views;

/// <summary>
/// Attached behavior for WPF TextBlock that renders Beyond Compare style
/// inline character-level red highlighting between a primary text and its counterpart.
/// </summary>
public static class InlineDiffText
{
    private static readonly SolidColorBrush NormalBrush = Freeze(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE2, 0xE8, 0xF0)));
    private static readonly SolidColorBrush DiffFgBrush = Freeze(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0x6B, 0x6B)));
    private static readonly SolidColorBrush DiffBgBrush = Freeze(new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x4A, 0xEF, 0x44, 0x44)));

    private static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

    public static readonly DependencyProperty PrimaryTextProperty =
        DependencyProperty.RegisterAttached("PrimaryText", typeof(string), typeof(InlineDiffText), new PropertyMetadata(null, OnTextChanged));

    public static readonly DependencyProperty CompareTextProperty =
        DependencyProperty.RegisterAttached("CompareText", typeof(string), typeof(InlineDiffText), new PropertyMetadata(null, OnTextChanged));

    public static readonly DependencyProperty IsDiffRowProperty =
        DependencyProperty.RegisterAttached("IsDiffRow", typeof(bool), typeof(InlineDiffText), new PropertyMetadata(true, OnTextChanged));

    public static string? GetPrimaryText(DependencyObject obj) => (string?)obj.GetValue(PrimaryTextProperty);
    public static void SetPrimaryText(DependencyObject obj, string? value) => obj.SetValue(PrimaryTextProperty, value);

    public static string? GetCompareText(DependencyObject obj) => (string?)obj.GetValue(CompareTextProperty);
    public static void SetCompareText(DependencyObject obj, string? value) => obj.SetValue(CompareTextProperty, value);

    public static bool GetIsDiffRow(DependencyObject obj) => (bool)obj.GetValue(IsDiffRowProperty);
    public static void SetIsDiffRow(DependencyObject obj, bool value) => obj.SetValue(IsDiffRowProperty, value);

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        string primary = GetPrimaryText(tb) ?? string.Empty;
        string compare = GetCompareText(tb) ?? string.Empty;
        bool isDiff = GetIsDiffRow(tb);

        tb.Inlines.Clear();
        if (string.IsNullOrEmpty(primary)) return;

        if (!isDiff || string.Equals(primary, compare, StringComparison.Ordinal))
        {
            tb.Inlines.Add(new Run(primary) { Foreground = NormalBrush });
            return;
        }

        if (string.IsNullOrEmpty(compare))
        {
            tb.Inlines.Add(new Run(primary) { Foreground = DiffFgBrush, Background = DiffBgBrush, FontWeight = FontWeights.SemiBold });
            return;
        }

        // Fast O(n) common prefix & suffix scan to pinpoint exact changed character span
        int minLen = Math.Min(primary.Length, compare.Length);
        int prefix = 0;
        while (prefix < minLen && primary[prefix] == compare[prefix])
            prefix++;

        int suffix = 0;
        while (suffix < minLen - prefix && primary[primary.Length - 1 - suffix] == compare[compare.Length - 1 - suffix])
            suffix++;

        int changedLen = primary.Length - prefix - suffix;

        if (prefix > 0)
            tb.Inlines.Add(new Run(primary[..prefix]) { Foreground = NormalBrush });

        if (changedLen > 0)
        {
            tb.Inlines.Add(new Run(primary.Substring(prefix, changedLen))
            {
                Foreground = DiffFgBrush,
                Background = DiffBgBrush,
                FontWeight = FontWeights.SemiBold
            });
        }

        if (suffix > 0)
            tb.Inlines.Add(new Run(primary[(primary.Length - suffix)..]) { Foreground = NormalBrush });
    }
}
