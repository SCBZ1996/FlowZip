using System.Globalization;
using System.IO;
using System.Text.Json;

namespace FlowZip.Services;

public record AppLanguageOption(
    string Code,
    string DisplayName,
    string AppName,
    string HomeTab,
    string SettingsTab,
    string SettingsBtn,
    string HeroSubtitle,
    string SettingsHeader,
    string LangCardTitle,
    string LangCardDesc,
    string SkinCardTitle,
    string SkinCardDesc,
    string AutoSkinCheck,
    string UpdateCardTitle,
    string CheckUpdateBtn,
    string ContextCardTitle,
    string ApplyContextBtn,
    string DefaultAppCardTitle,
    string InstallCardTitle,
    string PasswordCardTitle,
    string PrefsCardTitle
)
{
    public override string ToString() => DisplayName;
}

public record LanguageChoiceItem(string Code, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public static class LocalizationService
{
    public static readonly List<AppLanguageOption> Languages = new()
    {
        new("zh-CN", "简体中文", "顺压", "顺压首页", "设置与安装", "⚙️ 设置",
            "Windows 全能文件与媒体终端 — 拖入任意压缩包、图片、视频或文件夹即可秒开",
            "⚙️ 设置 · 多语言 · 节日皮肤 · 右键菜单 · 软件更新",
            "🌐 界面语言 (Language)",
            "支持 8 种主流国家语言，切换后立即生效并自动与安装向导保持同步",
            "🎨 节日液态玻璃皮肤（覆盖主流国家与国际节日）",
            "包含中国春节、中秋、圣诞、元旦、日本樱花季、万圣节、情人节、感恩节、圣帕特里克等 10 套极光皮肤",
            "自动按当前日期切换对应节日皮肤（例如圣诞周、春节、樱花季自动换装）",
            "🔄 软件更新检测（Gitee / GitCode 国内镜像 + GitHub 三源并发）",
            "🔍 立即检查更新",
            "🖱️ 鼠标右键菜单开关（所有选项统一聚在「顺压 FlowZip」下）",
            "✅ 应用右键设置",
            "⭐ 接管 Windows 系统默认程序（看图 / 视频 / 音乐 / 压缩包）",
            "📥 一键安装与系统集成（默认 D 盘，参考 Bandizip）",
            "🔑 智能解压密码本（剪贴板嗅探 · 命中排序 · 在线三源更新）",
            "🎛️ 解压与媒体偏好"),

        new("zh-TW", "繁體中文", "順壓", "順壓首頁", "設定與安裝", "⚙️ 設定",
            "Windows 全能檔案與媒體終端 — 拖入任意壓縮檔、圖片、影片或資料夾即可秒開",
            "⚙️ 設定 · 多語言 · 節日皮膚 · 右鍵選單 · 軟體更新",
            "🌐 介面語言 (Language)",
            "支援 8 種主流國家語言，切換後立即生效並自動與安裝精靈同步",
            "🎨 節日液態玻璃皮膚（涵蓋主流國家與國際節日）",
            "包含春節、中秋、聖誕、元旦、日本櫻花季、萬聖節、情人節等 10 套極光皮膚",
            "自動依目前日期切換對應節日皮膚（如聖誕週、春節、櫻花季自動換裝）",
            "🔄 軟體更新檢測（Gitee / GitCode + GitHub 三源併發）",
            "🔍 立即檢查更新",
            "🖱️ 滑鼠右鍵選單開關（所有選項統一整合於「順壓 FlowZip」）",
            "✅ 套用右鍵設定",
            "⭐ 接管 Windows 系統預設程式（看圖 / 影片 / 音樂 / 壓縮檔）",
            "📥 一鍵安裝與系統整合（預設 D 槽，參考 Bandizip）",
            "🔑 智慧解壓密碼本（剪貼簿偵測 · 命中排序 · 線上三源更新）",
            "🎛️ 解壓與媒體偏好"),

        new("en-US", "English", "FlowZip", "Home", "Settings", "⚙️ Settings",
            "All-in-One Windows File & Media Hub — Drop any archive, image, video, or folder to open",
            "⚙️ Settings · Language · Holiday Skins · Context Menu · Updates",
            "🌐 Interface Language",
            "Supports 8 languages with instant switching, synced automatically with Setup Wizard",
            "🎨 Holiday Liquid Glass Skins (10 International Themes)",
            "Includes Aurora Blue, Lunar New Year, Mid-Autumn, Christmas, New Year, Sakura, Halloween & more",
            "Automatically switch holiday skin based on today's date",
            "🔄 Software Update (GitHub / Gitee / GitCode 3-Source Racing)",
            "🔍 Check Updates",
            "🖱️ Windows Context Menu Controls (Unified under FlowZip)",
            "✅ Apply Menu Settings",
            "⭐ Register as Windows Default Apps (Images / Video / Audio / Archives)",
            "📥 One-Click Install & System Integration (Default D:\\)",
            "🔑 Smart Archive Password Book (Clipboard Sniff + Online Sync)",
            "🎛️ Extraction & Media Preferences"),

        new("ja-JP", "日本語", "FlowZip", "ホーム", "設定", "⚙️ 設定",
            "Windows オールインワンファイル＆メディアハブ — 書庫・画像・動画・フォルダーをドロップで即表示",
            "⚙️ 設定 · 言語 · 季節スキン · 右クリックメニュー · アップデート",
            "🌐 表示言語 (Language)",
            "8言語に対応し、切替後すぐに反映されます",
            "🎨 ホリデー・リキッドグラススキン（全10種）",
            "桜シーズン、クリスマス、春節、ハロウィンなど季節ごとのオーロラテーマを収録",
            "日付に合わせて季節スキンを自動切替",
            "🔄 アップデート確認（3ソース高速並列チェック）",
            "🔍 更新を確認",
            "🖱️ 右クリックメニュー設定（FlowZip に統合）",
            "✅ 設定を適用",
            "⭐ Windows 既定のアプリに登録（画像 / 動画 / 音楽 / 書庫）",
            "📥 ワンクリックインストールとシステム統合",
            "🔑 スマート解凍パスワード帳（オンライン同期対応）",
            "🎛️ 解凍・メディア設定"),

        new("ko-KR", "한국어", "FlowZip", "홈", "설정", "⚙️ 설정",
            "Windows 올인원 파일·미디어 허브 — 압축파일, 이미지, 동영상, 폴더를 끌어다 놓아 바로 열기",
            "⚙️ 설정 · 언어 · 시즌 스킨 · 우클릭 메뉴 · 업데이트",
            "🌐 인터페이스 언어 (Language)",
            "8개 국어 지원, 변경 즉시 반영됩니다",
            "🎨 홀리데이 리퀴드 글래스 스킨 (10종)",
            "설날, 추석, 크리스마스, 벚꽃 시즌, 할로윈 등 10가지 오로라 테마 제공",
            "날짜에 따라 시즌 스킨 자동 전환",
            "🔄 소프트웨어 업데이트 확인 (3개 미러 병렬 검사)",
            "🔍 업데이트 확인",
            "🖱️ 마우스 우클릭 메뉴 설정",
            "✅ 메뉴 설정 적용",
            "⭐ Windows 기본 앱으로 등록 (이미지 / 동영상 / 음악 / 압축)",
            "📥 원클릭 설치 및 시스템 통합",
            "🔑 스마트 압축 해제 비밀번호 사전 (온라인 동기화)",
            "🎛️ 압축 해제 및 미디어 환경설정"),

        new("de-DE", "Deutsch", "FlowZip", "Startseite", "Einstellungen", "⚙️ Einstellungen",
            "Windows All-in-One Datei- & Medienzentrale — Archive, Bilder, Videos oder Ordner einfach hineinziehen",
            "⚙️ Einstellungen · Sprache · Themes · Kontextmenü · Updates",
            "🌐 Oberflächensprache (Language)",
            "Unterstützt 8 Sprachen mit sofortiger Umschaltung",
            "🎨 Liquid-Glass-Feiertagsdesigns (10 Themes)",
            "Enthält Aurora Blau, Weihnachten, Neujahr, Sakura, Halloween und mehr",
            "Design automatisch nach aktuellem Datum wechseln",
            "🔄 Software-Update (3-Quellen-Schnellprüfung)",
            "🔍 Nach Updates suchen",
            "🖱️ Windows-Kontextmenü verwalten",
            "✅ Menü anwenden",
            "⭐ Als Windows-Standard-App registrieren",
            "📥 Ein-Klick-Installation & Systemintegration",
            "🔑 Intelligentes Passwortbuch (Online-Sync)",
            "🎛️ Entpack- & Medieneinstellungen"),

        new("fr-FR", "Français", "FlowZip", "Accueil", "Paramètres", "⚙️ Paramètres",
            "Hub Windows tout-en-un fichiers & médias — Glissez vos archives, images, vidéos ou dossiers",
            "⚙️ Paramètres · Langue · Thèmes · Menu contextuel · Mises à jour",
            "🌐 Langue de l'interface (Language)",
            "Prend en charge 8 langues avec changement instantané",
            "🎨 Thèmes Liquid Glass festifs (10 thèmes)",
            "Inclut Aurore Bleue, Noël, Nouvel An, Sakura, Halloween et plus",
            "Changer automatiquement de thème selon la date",
            "🔄 Mise à jour logicielle (3 sources parallèles)",
            "🔍 Vérifier les mises à jour",
            "🖱️ Menu contextuel Windows",
            "✅ Appliquer le menu",
            "⭐ Définir comme application par défaut Windows",
            "📥 Installation en un clic et intégration système",
            "🔑 Carnet de mots de passe intelligent (Sync en ligne)",
            "🎛️ Préférences d'extraction et médias"),

        new("es-ES", "Español", "FlowZip", "Inicio", "Ajustes", "⚙️ Ajustes",
            "Centro todo en uno para Windows — Arrastra archivos comprimidos, imágenes, vídeos o carpetas",
            "⚙️ Ajustes · Idioma · Temas · Menú contextual · Actualizaciones",
            "🌐 Idioma de la interfaz (Language)",
            "Compatible con 8 idiomas con cambio instantáneo",
            "🎨 Temas Liquid Glass festivos (10 temas)",
            "Incluye Aurora Azul, Navidad, Año Nuevo, Sakura, Halloween y más",
            "Cambiar el tema automáticamente según la fecha",
            "🔄 Actualización de software (3 fuentes en paralelo)",
            "🔍 Buscar actualizaciones",
            "🖱️ Menú contextual de Windows",
            "✅ Aplicar menú",
            "⭐ Registrar como aplicación predeterminada de Windows",
            "📥 Instalación en un clic e integración del sistema",
            "🔑 Libreta inteligente de contraseñas (Sincronización online)",
            "🎛️ Preferencias de extracción y multimedia")
    };

    public static event Action<AppLanguageOption>? LanguageChanged;

    private static AppLanguageOption? _current;

    public static AppLanguageOption Current
    {
        get
        {
            if (_current == null)
                _current = ResolveInitialLanguage();
            return _current;
        }
    }

    public static AppLanguageOption DetectSystemLanguage()
    {
        string ui = CultureInfo.CurrentUICulture.Name.ToLowerInvariant();
        if (ui.StartsWith("zh-tw") || ui.StartsWith("zh-hk") || ui.StartsWith("zh-mo") || ui.Contains("hant"))
            return Languages.First(l => l.Code == "zh-TW");
        if (ui.StartsWith("zh")) return Languages.First(l => l.Code == "zh-CN");
        if (ui.StartsWith("ja")) return Languages.First(l => l.Code == "ja-JP");
        if (ui.StartsWith("ko")) return Languages.First(l => l.Code == "ko-KR");
        if (ui.StartsWith("de")) return Languages.First(l => l.Code == "de-DE");
        if (ui.StartsWith("fr")) return Languages.First(l => l.Code == "fr-FR");
        if (ui.StartsWith("es")) return Languages.First(l => l.Code == "es-ES");
        return Languages.First(l => l.Code == "en-US");
    }

    public static List<LanguageChoiceItem> GetSelectableChoices()
    {
        var sys = DetectSystemLanguage();
        var list = new List<LanguageChoiceItem>
        {
            new("auto", $"🌐 自动识别 ({sys.DisplayName})")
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
        SettingsService.Current.Language = isAuto ? "auto" : resolved.Code;
        SettingsService.Save();
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowZip");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "language.json"), JsonSerializer.Serialize(new { Language = SettingsService.Current.Language }));
        }
        catch { }
        LanguageChanged?.Invoke(resolved);
    }

    public static void SetLanguage(AppLanguageOption lang) => SetLanguageByCode(lang.Code);
}
