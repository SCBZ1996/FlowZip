using System.Globalization;

namespace FlowZipSetup;

public record SetupLanguagePack(
    string Code,
    string DisplayName,
    string WindowTitle,
    string AppNameMain,
    string BadgeText,
    string Subtitle,
    string DirLabel,
    string BrowseBtn,
    string OptionsLabel,
    string OptDesktop,
    string OptStartMenu,
    string OptContextMenu,
    string OptAssociate,
    string FooterHint,
    string InstallBtn,
    string LaunchBtn,
    string FreeSpaceFmt,
    string StatusClosing,
    string StatusExtracting,
    string StatusDeployingFmt,
    string StatusDesktop,
    string StatusStartMenu,
    string StatusContext,
    string StatusAssociate,
    string StatusUninstallReg,
    string StatusDone,
    string StatusFailed,
    string PickFolderTitle
)
{
    public override string ToString() => DisplayName;
}

public static class SetupLocalization
{
    public static readonly List<SetupLanguagePack> Packs = new()
    {
        new("zh-CN", "简体中文",
            "顺压 FlowZip v0.0.4 安装向导", "顺压", "开源纯净版",
            "极速压缩解压 · 免解压直看图包/视频 · 格式工坊 · 文件工具箱",
            "安装目录（可快捷切盘或手动浏览）", "浏览...",
            "系统集成选项（均可在卸载时彻底清理）",
            "创建桌面快捷方式", "添加到开始菜单", "注册 Windows 右键快捷解压菜单", "关联常见压缩包 (.zip/.7z/.rar)",
            "无广告 · 无捆绑 · 支持 Windows 7/8/10/11",
            "⚡ 同意并安装", "🚀 立即启动顺压 FlowZip",
            "剩 {0}GB",
            "正在关闭正在运行的顺压进程...", "正在解压程序文件...", "正在部署：{0}",
            "正在创建桌面快捷方式...", "正在添加到开始菜单...", "正在注册 Windows 右键快捷解压菜单...",
            "正在关联常见压缩包格式...", "正在写入 Windows「应用和功能」卸载信息...",
            "🎉 安装完成！已注册系统集成与卸载项。", "安装失败", "选择顺压 FlowZip 安装目录"),

        new("zh-TW", "繁體中文",
            "順壓 FlowZip v0.0.4 安裝精靈", "順壓", "開源純淨版",
            "極速壓縮解壓 · 免解壓直看圖包/影片 · 格式轉換 · 檔案三件套",
            "安裝目錄（可快速切換磁碟或手動瀏覽）", "瀏覽...",
            "系統整合選項（皆可於解除安裝時徹底清除）",
            "建立桌面捷徑", "新增至開始功能表", "註冊 Windows 右鍵快速解壓選單", "關聯常見壓縮檔 (.zip/.7z/.rar)",
            "無廣告 · 無捆綁 · 支援 Windows 7/8/10/11",
            "⚡ 同意並安裝", "🚀 立即啟動順壓 FlowZip",
            "剩 {0}GB",
            "正在關閉執行中的順壓程式...", "正在解壓程式檔案...", "正在部署：{0}",
            "正在建立桌面捷徑...", "正在新增至開始功能表...", "正在註冊 Windows 右鍵快速解壓選單...",
            "正在關聯常見壓縮檔格式...", "正在寫入 Windows「應用程式與功能」解除安裝資訊...",
            "🎉 安裝完成！已註冊系統整合與解除安裝項目。", "安裝失敗", "選擇順壓 FlowZip 安裝目錄"),

        new("en-US", "English",
            "FlowZip v0.0.4 Setup Wizard", "FlowZip", "Open Source",
            "Fast Archiver · Direct Image/Video Preview · Converter · File Utilities",
            "Installation Folder (Quick-switch drive or browse)", "Browse...",
            "System Integration (Cleanly removable on uninstall)",
            "Create Desktop shortcut", "Add to Start Menu", "Register Windows Context Menu", "Associate archives (.zip/.7z/.rar)",
            "Ad-free · No Bloat · Windows 7/8/10/11",
            "⚡ Agree & Install", "🚀 Launch FlowZip Now",
            "{0}GB free",
            "Closing running FlowZip instances...", "Extracting application files...", "Deploying: {0}",
            "Creating Desktop shortcut...", "Adding to Start Menu...", "Registering Windows Context Menu...",
            "Associating archive formats...", "Registering Windows Apps & Features uninstaller...",
            "🎉 Installed! Ready to launch FlowZip.", "Installation failed", "Select FlowZip Installation Folder"),

        new("ja-JP", "日本語",
            "FlowZip v0.0.4 セットアップ", "FlowZip", "オープンソース",
            "高速圧縮・解凍 · 書庫内画像/動画プレビュー · 形式変換 · ファイルツール",
            "インストール先（ドライブ切替または手動選択）", "参照...",
            "システム統合オプション（アンインストール時に完全削除）",
            "デスクトップにショートカットを作成", "スタートメニューに追加", "右クリックメニューに登録", "アーカイブを関連付け (.zip/.7z/.rar)",
            "広告なし · バンドルなし · Windows 7/8/10/11 対応",
            "⚡ 同意してインストール", "🚀 FlowZip を今すぐ起動",
            "空き {0}GB",
            "実行中の FlowZip を終了しています...", "ファイルを展開しています...", "配置中: {0}",
            "デスクトップショートカットを作成中...", "スタートメニューに追加中...", "右クリックメニューを登録中...",
            "アーカイブ形式を関連付け中...", "アンインストール情報を登録中...",
            "🎉 インストールが完了しました！", "インストールに失敗しました", "インストール先フォルダーを選択"),

        new("ko-KR", "한국어",
            "FlowZip v0.0.4 설치 마법사", "FlowZip", "오픈소스",
            "초고속 압축/해제 · 압축 없이 이미지/동영상 미리보기 · 변환 · 파일 도구",
            "설치 경로 (드라이브 빠른 전환 또는 직접 선택)", "찾아보기...",
            "시스템 통합 옵션 (제거 시 깔끔하게 삭제됨)",
            "바탕 화면 바로 가기 만들기", "시작 메뉴에 추가", "Windows 우클릭 메뉴 등록", "압축 파일 연결 (.zip/.7z/.rar)",
            "광고 없음 · 번들 없음 · Windows 7/8/10/11 지원",
            "⚡ 동의 및 설치", "🚀 FlowZip 바로 실행",
            "{0}GB 여유",
            "실행 중인 FlowZip 종료 중...", "프로그램 파일 압축 해제 중...", "배포 중: {0}",
            "바탕 화면 바로 가기 생성 중...", "시작 메뉴 추가 중...", "Windows 우클릭 메뉴 등록 중...",
            "압축 파일 형식 연결 중...", "Windows 앱 및 기능 제거 정보 등록 중...",
            "🎉 설치가 완료되었습니다!", "설치 실패", "FlowZip 설치 폴더 선택"),

        new("de-DE", "Deutsch",
            "FlowZip v0.0.4 Installationsassistent", "FlowZip", "Open Source",
            "Schnelles Entpacken · Direkte Medienvorschau · Konverter · Datei-Tools",
            "Installationsordner (Laufwerk wählen oder durchsuchen)", "Durchsuchen...",
            "Systemintegration (Bei Deinstallation rückstandsfrei entfernbar)",
            "Desktop-Verknüpfung erstellen", "Zum Startmenü hinzufügen", "Windows-Kontextmenü registrieren", "Archive verknüpfen (.zip/.7z/.rar)",
            "Werbefrei · Ohne Ballast · Windows 7/8/10/11",
            "⚡ Zustimmen & Installieren", "🚀 FlowZip jetzt starten",
            "{0}GB frei",
            "Laufende FlowZip-Instanzen werden beendet...", "Programmdateien werden entpackt...", "Kopiere: {0}",
            "Desktop-Verknüpfung wird erstellt...", "Startmenü-Eintrag wird erstellt...", "Kontextmenü wird registriert...",
            "Archivformate werden verknüpft...", "Deinstallations-Eintrag wird erstellt...",
            "🎉 Installation abgeschlossen!", "Installation fehlgeschlagen", "Installationsordner auswählen"),

        new("fr-FR", "Français",
            "Assistant d'installation FlowZip v0.0.4", "FlowZip", "Open Source",
            "Compression rapide · Aperçu direct média · Convertisseur · Outils fichiers",
            "Dossier d'installation (Changer de lecteur ou parcourir)", "Parcourir...",
            "Intégration système (Nettoyage complet à la désinstallation)",
            "Créer un raccourci sur le Bureau", "Ajouter au menu Démarrer", "Menu contextuel Windows", "Associer les archives (.zip/.7z/.rar)",
            "Sans pub · Sans logiciel tiers · Windows 7/8/10/11",
            "⚡ Accepter et installer", "🚀 Lancer FlowZip",
            "{0} Go libres",
            "Fermeture de FlowZip en cours...", "Extraction des fichiers...", "Déploiement : {0}",
            "Création du raccourci Bureau...", "Ajout au menu Démarrer...", "Enregistrement du menu contextuel...",
            "Association des archives...", "Enregistrement de la désinstallation...",
            "🎉 Installation terminée !", "Échec de l'installation", "Choisir le dossier d'installation"),

        new("es-ES", "Español",
            "Asistente de instalación FlowZip v0.0.4", "FlowZip", "Código Abierto",
            "Compresión rápida · Vista previa directa · Conversor · Utilidades",
            "Carpeta de instalación (Cambiar unidad o examinar)", "Examinar...",
            "Integración del sistema (Se limpia por completo al desinstalar)",
            "Crear acceso directo en el Escritorio", "Añadir al Menú Inicio", "Registrar menú contextual de Windows", "Asociar archivos (.zip/.7z/.rar)",
            "Sin anuncios · Sin bloatware · Windows 7/8/10/11",
            "⚡ Aceptar e instalar", "🚀 Iniciar FlowZip ahora",
            "{0}GB libres",
            "Cerrando instancias de FlowZip...", "Extrayendo archivos...", "Desplegando: {0}",
            "Creando acceso directo...", "Añadiendo al Menú Inicio...", "Registrando menú contextual...",
            "Asociando formatos de archivo...", "Registrando desinstalador de Windows...",
            "🎉 ¡Instalación completada!", "Error de instalación", "Seleccionar carpeta de instalación"),

        new("pt-BR", "Português",
            "Assistente de Instalação FlowZip v0.0.4", "FlowZip", "Código Aberto",
            "Compactação rápida · Prévia direta · Oficina de Formatos · Utilitários",
            "Pasta de instalação (Trocar unidade ou procurar)", "Procurar...",
            "Integração com o sistema (Removível na desinstalação)",
            "Criar atalho na Área de Trabalho", "Adicionar ao Menu Iniciar", "Registrar menu de contexto do Windows", "Associar arquivos (.zip/.7z/.rar)",
            "Sem anúncios · Sem bloatware · Windows 7/8/10/11",
            "⚡ Concordar e instalar", "🚀 Iniciar FlowZip agora",
            "{0}GB livres",
            "Encerrando instâncias do FlowZip...", "Extraindo arquivos...", "Instalando: {0}",
            "Criando atalho...", "Adicionando ao Menu Iniciar...", "Registrando menu de contexto...",
            "Associando formatos de arquivo...", "Registrando desinstalador do Windows...",
            "🎉 Instalação concluída!", "Falha na instalação", "Selecionar pasta de instalação"),

        new("ru-RU", "Русский",
            "Мастер установки FlowZip v0.0.4", "FlowZip", "Open Source",
            "Быстрый архиватор · Просмотр медиа · Конвертер · Файловые утилиты",
            "Папка установки (Выберите диск или укажите путь)", "Обзор...",
            "Интеграция в систему (Полностью удаляется при деинсталляции)",
            "Создать ярлык на рабочем столе", "Добавить в меню «Пуск»", "Добавить в контекстное меню Windows", "Ассоциировать архивы (.zip/.7z/.rar)",
            "Без рекламы · Чистый код · Windows 7/8/10/11",
            "⚡ Принять и установить", "🚀 Запустить FlowZip",
            "Свободно {0}ГБ",
            "Закрытие запущенных копий FlowZip...", "Распаковка файлов...", "Установка: {0}",
            "Создание ярлыка...", "Добавление в меню «Пуск»...", "Регистрация контекстного меню...",
            "Ассоциация форматов архивов...", "Регистрация деинсталлятора...",
            "🎉 Установка завершена!", "Ошибка установки", "Выберите папку установки"),

        new("it-IT", "Italiano",
            "Installazione guidata FlowZip v0.0.4", "FlowZip", "Open Source",
            "Archiviazione rapida · Anteprima diretta · Convertitore · Utilità",
            "Cartella di installazione (Cambia unità o sfoglia)", "Sfoglia...",
            "Integrazione di sistema (Rimozione completa alla disinstallazione)",
            "Crea collegamento sul Desktop", "Aggiungi al Menu Start", "Registra menu contestuale di Windows", "Associa archivi (.zip/.7z/.rar)",
            "Senza pubblicità · Pulito · Windows 7/8/10/11",
            "⚡ Accetta e installa", "🚀 Avvia FlowZip ora",
            "{0}GB liberi",
            "Chiusura delle istanze di FlowZip...", "Estrazione dei file...", "Distribuzione: {0}",
            "Creazione collegamento...", "Aggiunta al Menu Start...", "Registrazione menu contestuale...",
            "Associazione formati...", "Registrazione programma di disinstallazione...",
            "🎉 Installazione completata!", "Errore di installazione", "Seleziona cartella di installazione"),

        new("ar-SA", "العربية",
            "معالج تثبيت FlowZip v0.0.4", "FlowZip", "مفتوح المصدر",
            "ضغط سريع · معاينة مباشرة للوسائط · محول صيغ · أدوات الملفات",
            "مجلد التثبيت (اختر القرص أو تصفح يدوياً)", "تصفح...",
            "التكامل مع النظام (يُزال بالكامل عند إلغاء التثبيت)",
            "إنشاء اختصار على سطح المكتب", "إضافة إلى قائمة ابدأ", "تسجيل قائمة النقر بزر الماوس الأيمن", "ربط الأرشيفات (.zip/.7z/.rar)",
            "بدون إعلانات · نظيف · Windows 7/8/10/11",
            "⚡ موافقة وتثبيت", "🚀 تشغيل FlowZip الآن",
            "{0}GB متاح",
            "إغلاق نسخ FlowZip قيد التشغيل...", "استخراج الملفات...", "تثبيت: {0}",
            "إنشاء اختصار سطح المكتب...", "الإضافة إلى قائمة ابدأ...", "تسجيل قائمة السياق...",
            "ربط صيغ الأرشيف...", "تسجيل معلومات إلغاء التثبيت...",
            "🎉 اكتمل التثبيت!", "فشل التثبيت", "اختر مجلد تثبيت FlowZip")
    };

    public static SetupLanguagePack DetectSystemLanguage()
    {
        string ui = CultureInfo.CurrentUICulture.Name.ToLowerInvariant();
        if (ui.StartsWith("zh-tw") || ui.StartsWith("zh-hk") || ui.StartsWith("zh-mo") || ui.Contains("hant"))
            return Packs.First(p => p.Code == "zh-TW");
        if (ui.StartsWith("zh")) return Packs.First(p => p.Code == "zh-CN");
        if (ui.StartsWith("ja")) return Packs.First(p => p.Code == "ja-JP");
        if (ui.StartsWith("ko")) return Packs.First(p => p.Code == "ko-KR");
        if (ui.StartsWith("de")) return Packs.First(p => p.Code == "de-DE");
        if (ui.StartsWith("fr")) return Packs.First(p => p.Code == "fr-FR");
        if (ui.StartsWith("es")) return Packs.First(p => p.Code == "es-ES");
        if (ui.StartsWith("pt")) return Packs.First(p => p.Code == "pt-BR");
        if (ui.StartsWith("ru")) return Packs.First(p => p.Code == "ru-RU");
        if (ui.StartsWith("it")) return Packs.First(p => p.Code == "it-IT");
        if (ui.StartsWith("ar")) return Packs.First(p => p.Code == "ar-SA");
        return Packs.First(p => p.Code == "en-US");
    }

    public static List<SetupLanguageChoice> GetSelectableChoices()
    {
        var detected = DetectSystemLanguage();
        string autoLabel = detected.Code switch
        {
            "zh-CN" => "自动识别",
            "zh-TW" => "自動識別",
            "ja-JP" => "自動認識",
            "ko-KR" => "자동 감지",
            "de-DE" => "Automatisch",
            "fr-FR" => "Automatique",
            "es-ES" => "Automático",
            "pt-BR" => "Automático",
            "ru-RU" => "Авто",
            "it-IT" => "Automatico",
            "ar-SA" => "تلقائي",
            _ => "Auto Detect"
        };

        var list = new List<SetupLanguageChoice> { new("auto", autoLabel, detected) };
        foreach (var p in Packs)
            list.Add(new SetupLanguageChoice(p.Code, p.DisplayName, p));
        return list;
    }
}

public record SetupLanguageChoice(string Code, string DisplayName, SetupLanguagePack Pack)
{
    public override string ToString() => DisplayName;
}
