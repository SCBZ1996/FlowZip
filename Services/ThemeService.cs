using System.Windows;
using System.Windows.Media;

namespace FlowZip.Services;

public record HolidaySkin(
    string Id,
    string DisplayName,
    string BadgeText,
    string Category,      // "默认" | "传统节日" | "国际节日" | "二十四节气"
    string DecorKind,     // "none" | "lantern" | "rain" | "bamboo" | "stars" | "moon" | "fireworks" | "autumn" | "snow" | "petals" | "spooky" | "hearts" | "clover" | "lotus"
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
        // 默认
        new("default",      "🌊 默认 · 液态极光蓝",        "Liquid Glass",   "默认",       "none",      "#090D18", "#0D1426", "#09111E", "#2563EB", "#0EA5E9", "#6366F1", "#3B82F6", "#38BDF8"),

        // 中国传统节日 (8)
        new("cny",          "🏮 春节 · 红金华灯",          "🏮 新春限定",    "传统节日",   "lantern",   "#16070A", "#240B10", "#180A0C", "#DC2626", "#F59E0B", "#EA580C", "#EF4444", "#FBBF24"),
        new("lantern",      "🪩 元宵 · 烟火灯市",          "🪩 元宵限定",    "传统节日",   "lantern",   "#170A0D", "#261015", "#180D14", "#EA580C", "#FBBF24", "#E11D48", "#F97316", "#FDE047"),
        new("qingming",     "🌿 清明 · 烟雨青岚",          "🌿 清明限定",    "传统节日",   "rain",      "#081414", "#0E2120", "#0A181A", "#14B8A6", "#38BDF8", "#10B981", "#2DD4BF", "#7DD3FC"),
        new("dragonboat",   "🐉 端午 · 青粽碧波",          "🐉 端午限定",    "传统节日",   "bamboo",    "#061410", "#0B241C", "#081A16", "#059669", "#14B8A6", "#22C55E", "#10B981", "#5EEAD4"),
        new("qixi",         "🌌 七夕 · 鹊桥星河",          "🌌 七夕限定",    "传统节日",   "stars",     "#0C091D", "#171134", "#120C28", "#6366F1", "#EC4899", "#8B5CF6", "#A78BFA", "#F472B6"),
        new("midautumn",    "🥮 中秋 · 皎月暖金",          "🥮 中秋限定",    "传统节日",   "moon",      "#0B0D1F", "#151938", "#101228", "#4338CA", "#F59E0B", "#6366F1", "#818CF8", "#FCD34D"),
        new("nationalday",  "🎆 国庆 · 盛世华彩",          "🎆 国庆限定",    "传统节日",   "fireworks", "#18080A", "#280D10", "#1A0B0D", "#DC2626", "#F59E0B", "#F97316", "#EF4444", "#FCD34D"),
        new("double9",      "🌼 重阳 · 登高金菊",          "🌼 重阳限定",    "传统节日",   "autumn",    "#171007", "#251A0C", "#18110A", "#D97706", "#F59E0B", "#B45309", "#F59E0B", "#FDE68A"),

        // 国际主流节日 (7)
        new("christmas",    "🎄 圣诞节 · 极光雪松",        "🎄 圣诞限定",    "国际节日",   "snow",      "#071410", "#0C221A", "#140D12", "#10B981", "#EF4444", "#F59E0B", "#10B981", "#F87171"),
        new("newyear",      "🥂 元旦 / 跨年 · 璀璨星焰",   "🥂 跨年限定",    "国际节日",   "fireworks", "#0D0A1B", "#181130", "#140F24", "#7C3AED", "#F59E0B", "#EC4899", "#8B5CF6", "#FDE047"),
        new("sakura",       "🌸 樱花季 · 绯粉吹雪",        "🌸 樱花限定",    "国际节日",   "petals",    "#170C16", "#251223", "#181022", "#F472B6", "#A78BFA", "#FB7185", "#EC4899", "#F9A8D4"),
        new("halloween",    "🎃 万圣节 · 魅影紫橙",        "🎃 万圣限定",    "国际节日",   "spooky",    "#12091A", "#1E0F2C", "#160D12", "#7C3AED", "#F97316", "#A855F7", "#F97316", "#C084FC"),
        new("valentine",    "💝 情人节 · 玫光绯韵",        "💝 浪漫限定",    "国际节日",   "hearts",    "#190A14", "#281020", "#1A0D1C", "#EC4899", "#F43F5E", "#A855F7", "#F43F5E", "#F472B6"),
        new("thanksgiving", "🍁 感恩节 · 枫叶秋夕",        "🍁 秋夕限定",    "国际节日",   "autumn",    "#170E08", "#26160B", "#1A100A", "#D97706", "#EA580C", "#B45309", "#F59E0B", "#FDBA74"),
        new("stpatrick",    "🍀 圣帕特里克 · 翡翠三叶",    "🍀 翡翠限定",    "国际节日",   "clover",    "#06140F", "#0A231A", "#081A16", "#10B981", "#06B6D4", "#34D399", "#10B981", "#6EE7B7"),

        // 二十四节气四季精选 (4)
        new("lichun",       "🌱 立春 / 春分 · 嫩芽新绿",   "🌱 春分节气",    "二十四节气", "petals",    "#081510", "#0E2419", "#0A1B14", "#22C55E", "#34D399", "#84CC16", "#22C55E", "#86EFAC"),
        new("lixia",        "🪷 立夏 / 夏至 · 荷风碧浪",   "🪷 夏至节气",    "二十四节气", "lotus",     "#07131B", "#0C212E", "#091822", "#0EA5E9", "#14B8A6", "#F472B6", "#06B6D4", "#67E8F9"),
        new("liqiu",        "🌾 立秋 / 白露 · 桂香金露",   "🌾 白露节气",    "二十四节气", "autumn",    "#151009", "#22190E", "#17120B", "#EAB308", "#D97706", "#F59E0B", "#EAB308", "#FDE047"),
        new("lidong",       "❄️ 立冬 / 冬至 · 霜雪寒梅",   "❄️ 冬至节气",    "二十四节气", "snow",      "#08101C", "#0E1C30", "#0B1526", "#38BDF8", "#60A5FA", "#818CF8", "#38BDF8", "#BAE6FD")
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
        if ((m == 12 && d >= 28) || (m == 1 && d <= 5)) return GetById("newyear");
        if (m == 12 && d >= 18 && d <= 27) return GetById("christmas");
        if (m == 12 && d >= 7 && d <= 17) return GetById("lidong");
        if ((m == 1 && d >= 20) || (m == 2 && d <= 11)) return GetById("cny");
        if (m == 2 && d >= 12 && d <= 16) return GetById("valentine");
        if (m == 2 && d >= 17 && d <= 25) return GetById("lantern");
        if (m == 3 && d >= 14 && d <= 19) return GetById("stpatrick");
        if (m == 3 && d >= 20 && d <= 31) return GetById("lichun");
        if (m == 4 && d >= 1 && d <= 7) return GetById("qingming");
        if (m == 4 && d >= 8 && d <= 22) return GetById("sakura");
        if (m == 5 && d >= 5 && d <= 25) return GetById("lixia");
        if (m == 6 && d >= 1 && d <= 24) return GetById("dragonboat");
        if (m == 8 && d >= 7 && d <= 18) return GetById("qixi");
        if (m == 8 && d >= 19 && d <= 31) return GetById("liqiu");
        if (m == 9 && d >= 10 && d <= 28) return GetById("midautumn");
        if (m == 10 && d >= 1 && d <= 7) return GetById("nationalday");
        if (m == 10 && d >= 15 && d <= 23) return GetById("double9");
        if ((m == 10 && d >= 25) || (m == 11 && d <= 2)) return GetById("halloween");
        if (m == 11 && d >= 7 && d <= 19) return GetById("lidong");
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
