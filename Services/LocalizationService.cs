using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FlowZip.Services;

public record AppLanguageOption(string Code, string DisplayName, string AppName, string HomeTab, string SettingsTab)
{
    public override string ToString() => DisplayName;
}

public record LanguageChoiceItem(string Code, string DisplayName)
{
    public override string ToString() => DisplayName;
}

/// <summary>
/// Full-app 12-language live localization engine:
/// - Supports 12 global mainstream languages + Auto-Detect system language
/// - Lazily loads only the active language JSON from embedded Assets/i18n/{code}.json (~16KB RAM)
/// - Automatically translates every loaded WPF Window, UserControl, TabItem, ContextMenu, ComboBoxItem,
///   Button, CheckBox, TextBlock, and GridViewColumn, and live-updates all open tabs on language switch.
/// </summary>
public static class LocalizationService
{
    public static readonly List<AppLanguageOption> Languages = new()
    {
        new("zh-CN", "简体中文",   "顺压",    "顺压首页",  "设置与安装"),
        new("zh-TW", "繁體中文",   "順壓",    "順壓首頁",  "設定與安裝"),
        new("en-US", "English",    "FlowZip", "Home",      "Settings"),
        new("ja-JP", "日本語",     "FlowZip", "ホーム",    "設定"),
        new("ko-KR", "한국어",     "FlowZip", "홈",        "설정"),
        new("es-ES", "Español",    "FlowZip", "Inicio",    "Ajustes"),
        new("fr-FR", "Français",   "FlowZip", "Accueil",   "Paramètres"),
        new("de-DE", "Deutsch",    "FlowZip", "Startseite","Einstellungen"),
        new("pt-BR", "Português",  "FlowZip", "Início",    "Configurações"),
        new("ru-RU", "Русский",    "FlowZip", "Главная",   "Настройки"),
        new("it-IT", "Italiano",   "FlowZip", "Home",      "Impostazioni"),
        new("ar-SA", "العربية",    "FlowZip", "الرئيسية",  "الإعدادات")
    };

    public static event Action<AppLanguageOption>? LanguageChanged;

    private static readonly DependencyProperty OriginalTextProperty =
        DependencyProperty.RegisterAttached("OriginalText", typeof(string), typeof(LocalizationService), new PropertyMetadata(null));

    private static AppLanguageOption? _current;
    private static Dictionary<string, string> _activeMap = new(StringComparer.Ordinal);
    private static Dictionary<string, string>? _englishFallback;
    private static string _loadedCode = string.Empty;
    private static bool _hooksRegistered;

    public static AppLanguageOption Current
    {
        get
        {
            if (_current == null)
            {
                _current = ResolveInitialLanguage();
                EnsureMapLoaded(_current.Code);
            }
            return _current;
        }
    }

    public static void RegisterGlobalHooks()
    {
        if (_hooksRegistered) return;
        _hooksRegistered = true;
        EnsureMapLoaded(Current.Code);

        EventManager.RegisterClassHandler(
            typeof(UserControl),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) =>
            {
                if (s is DependencyObject d) LocalizeTree(d);
            }));

        EventManager.RegisterClassHandler(
            typeof(Window),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) =>
            {
                if (s is DependencyObject d) LocalizeTree(d);
            }));

        EventManager.RegisterClassHandler(
            typeof(ContextMenu),
            ContextMenu.OpenedEvent,
            new RoutedEventHandler((s, _) =>
            {
                if (s is DependencyObject d) LocalizeTree(d);
            }));
    }

    public static string T(string zhText)
    {
        if (string.IsNullOrEmpty(zhText)) return zhText;
        string code = Current.Code;
        if (string.Equals(code, "zh-CN", StringComparison.OrdinalIgnoreCase))
            return zhText;

        EnsureMapLoaded(code);
        if (_activeMap.TryGetValue(zhText, out string? translated) && !string.IsNullOrEmpty(translated))
            return translated;

        if (_englishFallback != null && _englishFallback.TryGetValue(zhText, out string? en) && !string.IsNullOrEmpty(en))
            return en;

        return zhText;
    }

    private static void EnsureMapLoaded(string code)
    {
        if (string.Equals(_loadedCode, code, StringComparison.OrdinalIgnoreCase)) return;
        _loadedCode = code;
        _activeMap = string.Equals(code, "zh-CN", StringComparison.OrdinalIgnoreCase)
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : LoadEmbeddedMap(code);

        if (_englishFallback == null && !string.Equals(code, "zh-CN", StringComparison.OrdinalIgnoreCase))
            _englishFallback = string.Equals(code, "en-US", StringComparison.OrdinalIgnoreCase) ? _activeMap : LoadEmbeddedMap("en-US");
    }

    private static Dictionary<string, string> LoadEmbeddedMap(string code)
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            string suffix = $".Assets.i18n.{code}.json";
            string? resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (resName == null) return new Dictionary<string, string>(StringComparer.Ordinal);
            using var s = asm.GetManifestResourceStream(resName);
            if (s == null) return new Dictionary<string, string>(StringComparer.Ordinal);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    public static void LocalizeTree(DependencyObject root)
    {
        if (root == null) return;
        var visited = new HashSet<object>();
        LocalizeNodeRecursive(root, visited);
    }

    private static void LocalizeNodeRecursive(DependencyObject obj, HashSet<object> visited)
    {
        if (obj == null || !visited.Add(obj)) return;

        // 1. Translate direct text/content/header properties while preserving canonical zh-CN original
        if (obj is TextBlock tb && !string.IsNullOrEmpty(tb.Text))
        {
            string orig = GetOrStoreOriginal(tb, tb.Text);
            string target = T(orig);
            if (tb.Text != target) tb.Text = target;
        }
        else if (obj is Window win && !string.IsNullOrEmpty(win.Title))
        {
            string orig = GetOrStoreOriginal(win, win.Title);
            string target = T(orig);
            if (win.Title != target) win.Title = target;
        }
        else if (obj is HeaderedContentControl hcc && hcc.Header is string hs && !string.IsNullOrEmpty(hs))
        {
            string orig = GetOrStoreOriginal(hcc, hs);
            string target = T(orig);
            if (hs != target) hcc.Header = target;
        }
        else if (obj is HeaderedItemsControl hic && hic.Header is string his && !string.IsNullOrEmpty(his))
        {
            string orig = GetOrStoreOriginal(hic, his);
            string target = T(orig);
            if (his != target) hic.Header = target;
        }
        else if (obj is ContentControl cc && cc.Content is string cs && !string.IsNullOrEmpty(cs))
        {
            string orig = GetOrStoreOriginal(cc, cs);
            string target = T(orig);
            if (cs != target) cc.Content = target;
        }

        // 2. ContextMenu attached to FrameworkElement
        if (obj is FrameworkElement fe && fe.ContextMenu != null)
            LocalizeNodeRecursive(fe.ContextMenu, visited);

        // 3. ListView GridView columns
        if (obj is System.Windows.Controls.ListView lv && lv.View is GridView gv)
        {
            foreach (var col in gv.Columns)
            {
                if (col.Header is string ch && !string.IsNullOrEmpty(ch))
                {
                    string orig = GetOrStoreOriginal(col, ch);
                    string target = T(orig);
                    if (ch != target) col.Header = target;
                }
            }
        }

        // 4. Traverse Logical children (covers TabItem contents, ComboBoxItems, MenuItems, collapsed panels)
        foreach (object child in LogicalTreeHelper.GetChildren(obj))
        {
            if (child is DependencyObject dChild)
                LocalizeNodeRecursive(dChild, visited);
        }

        // 5. Traverse Visual children (covers ControlTemplates & dynamic ContentPresenters)
        if (obj is Visual)
        {
            int count = VisualTreeHelper.GetChildrenCount(obj);
            for (int i = 0; i < count; i++)
            {
                var vChild = VisualTreeHelper.GetChild(obj, i);
                if (vChild != null) LocalizeNodeRecursive(vChild, visited);
            }
        }
    }

    private static string GetOrStoreOriginal(DependencyObject obj, string currentText)
    {
        if (obj.GetValue(OriginalTextProperty) is string stored && !string.IsNullOrEmpty(stored))
            return stored;
        obj.SetValue(OriginalTextProperty, currentText);
        return currentText;
    }

    public static AppLanguageOption DetectSystemLanguage()
    {
        string ui = CultureInfo.CurrentUICulture.Name.ToLowerInvariant();
        if (ui.StartsWith("zh-tw") || ui.StartsWith("zh-hk") || ui.StartsWith("zh-mo") || ui.Contains("hant"))
            return Languages.First(l => l.Code == "zh-TW");
        if (ui.StartsWith("zh")) return Languages.First(l => l.Code == "zh-CN");
        if (ui.StartsWith("ja")) return Languages.First(l => l.Code == "ja-JP");
        if (ui.StartsWith("ko")) return Languages.First(l => l.Code == "ko-KR");
        if (ui.StartsWith("es")) return Languages.First(l => l.Code == "es-ES");
        if (ui.StartsWith("fr")) return Languages.First(l => l.Code == "fr-FR");
        if (ui.StartsWith("de")) return Languages.First(l => l.Code == "de-DE");
        if (ui.StartsWith("pt")) return Languages.First(l => l.Code == "pt-BR");
        if (ui.StartsWith("ru")) return Languages.First(l => l.Code == "ru-RU");
        if (ui.StartsWith("it")) return Languages.First(l => l.Code == "it-IT");
        if (ui.StartsWith("ar")) return Languages.First(l => l.Code == "ar-SA");
        return Languages.First(l => l.Code == "en-US");
    }

    public static List<LanguageChoiceItem> GetSelectableChoices()
    {
        var sys = DetectSystemLanguage();
        var list = new List<LanguageChoiceItem>
        {
            new("auto", $"🌐 {T("自动识别")} ({sys.DisplayName})")
        };
        list.AddRange(Languages.Select(l => new LanguageChoiceItem(l.Code, l.DisplayName)));
        return list;
    }

    public static string GetSelectedCode()
    {
        string code = SettingsService.Current.Language;
        if (string.IsNullOrWhiteSpace(code))
            code = TryReadInstallerLanguage();
        if (string.IsNullOrWhiteSpace(code) || string.Equals(code, "auto", StringComparison.OrdinalIgnoreCase))
            return "auto";
        return Languages.Any(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)) ? code : "auto";
    }

    private static AppLanguageOption ResolveInitialLanguage()
    {
        string code = GetSelectedCode();
        if (!string.Equals(code, "auto", StringComparison.OrdinalIgnoreCase))
        {
            var found = Languages.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));
            if (found != null) return found;
        }
        return DetectSystemLanguage();
    }

    private static string TryReadInstallerLanguage()
    {
        try
        {
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowZip", "language.json");
            if (!File.Exists(file)) return string.Empty;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("Language", out var prop))
                return prop.GetString() ?? string.Empty;
        }
        catch { }
        return string.Empty;
    }

    public static void SetLanguageByCode(string code)
    {
        bool isAuto = string.IsNullOrWhiteSpace(code) || string.Equals(code, "auto", StringComparison.OrdinalIgnoreCase);
        var resolved = isAuto
            ? DetectSystemLanguage()
            : (Languages.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)) ?? DetectSystemLanguage());

        _current = resolved;
        EnsureMapLoaded(resolved.Code);
        SettingsService.Current.Language = isAuto ? "auto" : resolved.Code;
        SettingsService.Save();
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowZip");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "language.json"), JsonSerializer.Serialize(new { Language = SettingsService.Current.Language }));
        }
        catch { }

        // Sync Desktop & Start Menu shortcut icon label to the new language immediately
        InstallerService.SyncLocalizedShortcutNames(resolved.AppName);

        // Live-refresh every open window in the application immediately
        if (System.Windows.Application.Current != null)
        {
            foreach (Window win in System.Windows.Application.Current.Windows)
                LocalizeTree(win);
        }

        LanguageChanged?.Invoke(resolved);
    }

    public static void SetLanguage(AppLanguageOption lang) => SetLanguageByCode(lang.Code);
}
