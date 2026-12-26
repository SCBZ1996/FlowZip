using System.Windows;
using System.Windows.Media;

namespace FlowZip.Services;

public record HolidaySkin(
    string Id,
    string DisplayName,
    string BadgeText,
    string BgStart,
    string BgMid,
    string BgEnd,
    string Glow1,
    string Glow2,
    string Glow3,
    string AccentPrimary,
    string AccentSecondary
)
{
    public override string ToString() => DisplayName;
}

public static class ThemeService
{
    public static readonly List<HolidaySkin> Skins = new()
    {
        new("default",      "🌊 默认 · 液态极光蓝",        "Liquid Glass",   "#090D18", "#0D1426", "#09111E", "#2563EB", "#0EA5E9", "#6366F1", "#3B82F6", "#38BDF8"),
        new("cny",          "🏮 中国春节 / 元宵",          "🏮 新春限定",    "#16070A", "#240B10", "#180A0C", "#DC2626", "#F59E0B", "#EA580C", "#EF4444", "#FBBF24"),
        new("midautumn",    "🥮 中秋佳节 · 皎月暖金",      "🥮 中秋限定",    "#0B0D1F", "#151938", "#101228", "#4338CA", "#F59E0B", "#6366F1", "#818CF8", "#FCD34D"),
        new("christmas",    "🎄 圣诞节 (Christmas)",       "🎄 圣诞限定",    "#071410", "#0C221A", "#140D12", "#10B981", "#EF4444", "#F59E0B", "#10B981", "#F87171"),
        new("newyear",      "🎆 元旦 / 跨年 (New Year)",   "🎆 跨年限定",    "#0D0A1B", "#181130", "#140F24", "#7C3AED", "#F59E0B", "#EC4899", "#8B5CF6", "#FDE047"),
        new("sakura",       "🌸 日本樱花季 (Sakura)",      "🌸 樱花限定",    "#170C16", "#251223", "#181022", "#F472B6", "#A78BFA", "#FB7185", "#EC4899", "#F9A8D4"),
        new("halloween",    "🎃 万圣节 (Halloween)",       "🎃 万圣限定",    "#12091A", "#1E0F2C", "#160D12", "#7C3AED", "#F97316", "#A855F7", "#F97316", "#C084FC"),
        new("valentine",    "💝 情人节 / 七夕",            "💝 浪漫限定",    "#190A14", "#281020", "#1A0D1C", "#EC4899", "#F43F5E", "#A855F7", "#F43F5E", "#F472B6"),
        new("thanksgiving", "🦃 感恩节 / 枫叶秋夕",        "🍁 秋夕限定",    "#170E08", "#26160B", "#1A100A", "#D97706", "#EA580C", "#B45309", "#F59E0B", "#FDBA74"),
        new("stpatrick",    "🍀 圣帕特里克 / 春日翡翠",    "🍀 翡翠限定",    "#06140F", "#0A231A", "#081A16", "#10B981", "#06B6D4", "#34D399", "#10B981", "#6EE7B7")
    };

    public static event Action<HolidaySkin>? SkinChanged;

    public static HolidaySkin ResolveActiveSkin()
    {
        var s = SettingsService.Current;
        if (s.AutoHolidaySkin)
        {
            var auto = DetectTodayHolidaySkin(DateTime.Now);
            if (auto != null) return auto;
        }
        return Skins.FirstOrDefault(k => string.Equals(k.Id, s.SelectedSkinId, StringComparison.OrdinalIgnoreCase))
               ?? Skins[0];
    }

    public static HolidaySkin? DetectTodayHolidaySkin(DateTime now)
    {
        int m = now.Month, d = now.Day;
        if ((m == 12 && d >= 18 && d <= 27)) return GetById("christmas");
        if ((m == 12 && d >= 28) || (m == 1 && d <= 5)) return GetById("newyear");
        if ((m == 1 && d >= 20) || (m == 2 && d <= 11) || (m == 2 && d >= 17 && d <= 22)) return GetById("cny");
        if (m == 2 && d >= 12 && d <= 16) return GetById("valentine");
        if (m == 3 && d >= 14 && d <= 19) return GetById("stpatrick");
        if ((m == 3 && d >= 20) || (m == 4 && d <= 20)) return GetById("sakura");
        if ((m == 9 && d >= 10) || (m == 10 && d <= 5)) return GetById("midautumn");
        if ((m == 10 && d >= 25) || (m == 11 && d <= 2)) return GetById("halloween");
        if (m == 11 && d >= 20 && d <= 30) return GetById("thanksgiving");
        return null;
    }

    public static HolidaySkin GetById(string id) =>
        Skins.FirstOrDefault(k => k.Id == id) ?? Skins[0];

    public static void ApplySkin(HolidaySkin skin)
    {
        var app = System.Windows.Application.Current;
        if (app != null)
        {
            var primary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(skin.AccentPrimary);
            var secondary = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(skin.AccentSecondary);

            app.Resources["AccentBrush"] = new SolidColorBrush(primary);
            app.Resources["AccentCyanBrush"] = new SolidColorBrush(secondary);

            var grad = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 1) };
            grad.GradientStops.Add(new GradientStop(secondary, 0.0));
            grad.GradientStops.Add(new GradientStop(primary, 0.6));
            grad.GradientStops.Add(new GradientStop(primary, 1.0));
            app.Resources["LiquidAccentBrush"] = grad;
        }
        SkinChanged?.Invoke(skin);
    }
}
