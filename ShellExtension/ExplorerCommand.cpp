#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shobjidl_core.h>
#include <shlwapi.h>
#include <shellapi.h>
#include <strsafe.h>
#include <atomic>
#include <string>
#include <vector>
#include <algorithm>
#include <cwctype>

#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "advapi32.lib")

// More submenu CLSID: {7F4A2B1C-8D3E-4F5A-9B6C-1E2D3C4B5A6F}
static const GUID CLSID_FlowZipMoreCommand =
{ 0x7f4a2b1c, 0x8d3e, 0x4f5a, { 0x9b, 0x6c, 0x1e, 0x2d, 0x3c, 0x4b, 0x5a, 0x6f } };

// Direct 1-click top-level action CLSID: {7F4A2B1C-8D3E-4F5A-9B6C-1E2D3C4B5A70}
static const GUID CLSID_FlowZipQuickCommand =
{ 0x7f4a2b1c, 0x8d3e, 0x4f5a, { 0x9b, 0x6c, 0x1e, 0x2d, 0x3c, 0x4b, 0x5a, 0x70 } };

static HMODULE g_hModule = nullptr;
static std::atomic<long> g_refCount{ 0 };

enum class TargetCategory
{
    ArchiveOnly,
    ImageOnly,
    MediaOnly,
    GeneralNonArchive
};

static bool ReadContextMenuFlag(const wchar_t* valueName, bool defaultVal = true)
{
    DWORD val = defaultVal ? 1 : 0;
    DWORD size = sizeof(val);
    LONG res = RegGetValueW(
        HKEY_CURRENT_USER,
        L"Software\\FlowZip\\ContextMenu",
        valueName,
        RRF_RT_REG_DWORD,
        nullptr,
        &val,
        &size);
    return (res == ERROR_SUCCESS) ? (val != 0) : defaultVal;
}

static std::wstring GetFlowZipExePath()
{
    wchar_t dllPath[MAX_PATH] = {};
    if (GetModuleFileNameW(g_hModule, dllPath, MAX_PATH) == 0)
        return L"FlowZip.exe";
    PathRemoveFileSpecW(dllPath);
    return std::wstring(dllPath) + L"\\FlowZip.exe";
}

static std::wstring GetLowerExt(const std::wstring& path)
{
    const wchar_t* extPtr = PathFindExtensionW(path.c_str());
    if (!extPtr || !*extPtr) return L"";
    std::wstring ext(extPtr);
    std::transform(ext.begin(), ext.end(), ext.begin(), [](wchar_t c) { return static_cast<wchar_t>(towlower(c)); });
    return ext;
}

static bool IsArchiveExt(const std::wstring& ext)
{
    static const wchar_t* kExts[] = { L".zip", L".7z", L".rar", L".tar", L".gz", L".tgz", L".bz2", L".xz", L".cbz", L".cbr" };
    for (const auto* e : kExts) if (ext == e) return true;
    return false;
}

static bool IsImageExt(const std::wstring& ext)
{
    static const wchar_t* kExts[] = { L".jpg", L".jpeg", L".png", L".bmp", L".gif", L".webp", L".ico", L".tif", L".tiff" };
    for (const auto* e : kExts) if (ext == e) return true;
    return false;
}

static bool IsMediaExt(const std::wstring& ext)
{
    static const wchar_t* kExts[] = { L".mp4", L".mkv", L".avi", L".mov", L".wmv", L".webm", L".m4v", L".mp3", L".wav", L".flac", L".aac", L".ogg" };
    for (const auto* e : kExts) if (ext == e) return true;
    return false;
}

static bool IsDocumentOrCodeExt(const std::wstring& ext)
{
    static const wchar_t* kExts[] = {
        L".txt", L".md", L".json", L".xml", L".yaml", L".yml", L".csv", L".tsv", L".xlsx", L".docx", L".epub",
        L".ttf", L".otf", L".log", L".ini", L".cs", L".py", L".js", L".ts", L".html", L".css", L".cpp", L".h", L".fze"
    };
    for (const auto* e : kExts) if (ext == e) return true;
    return false;
}

static bool TryGetFirstSelectedPath(IShellItemArray* psiItemArray, std::wstring& outPath, bool& outIsFolder)
{
    outPath.clear();
    outIsFolder = false;
    if (!psiItemArray) return false;

    DWORD count = 0;
    if (FAILED(psiItemArray->GetCount(&count)) || count == 0) return false;

    IShellItem* item = nullptr;
    if (FAILED(psiItemArray->GetItemAt(0, &item)) || !item) return false;

    SFGAOF attrs = 0;
    if (SUCCEEDED(item->GetAttributes(SFGAO_FOLDER | SFGAO_STREAM, &attrs)))
        outIsFolder = (attrs & SFGAO_FOLDER) && !(attrs & SFGAO_STREAM);

    PWSTR pszPath = nullptr;
    HRESULT hr = item->GetDisplayName(SIGDN_FILESYSPATH, &pszPath);
    item->Release();

    if (SUCCEEDED(hr) && pszPath)
    {
        outPath = pszPath;
        CoTaskMemFree(pszPath);
        return true;
    }
    return false;
}

static HRESULT CopyCoTaskString(const std::wstring& text, PWSTR* outStr)
{
    if (!outStr) return E_POINTER;
    return SHStrDupW(text.c_str(), outStr);
}

// ============================================================================
// 1. Direct Top-Level 1-Click Action (No Submenu Needed for Primary Action!)
// ============================================================================
class FlowZipQuickCommand final : public IExplorerCommand
{
public:
    FlowZipQuickCommand() : m_ref(1) { g_refCount++; }
    ~FlowZipQuickCommand() { g_refCount--; }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IExplorerCommand))
        {
            *ppv = static_cast<IExplorerCommand*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override { return ++m_ref; }
    IFACEMETHODIMP_(ULONG) Release() override { long r = --m_ref; if (r == 0) delete this; return r; }

    IFACEMETHODIMP GetTitle(IShellItemArray* psiItemArray, PWSTR* ppszName) override
    {
        std::wstring path;
        bool isFolder = false;
        if (!TryGetFirstSelectedPath(psiItemArray, path, isFolder))
            return CopyCoTaskString(L"顺压 · 打开", ppszName);

        if (isFolder) return CopyCoTaskString(L"🗜️ 顺压 · 压缩为 ZIP", ppszName);

        std::wstring ext = GetLowerExt(path);
        if (IsArchiveExt(ext)) return CopyCoTaskString(L"⚡ 顺压 · 智能解压", ppszName);
        if (IsImageExt(ext))   return CopyCoTaskString(L"🖼️ 顺压 · 看图", ppszName);
        if (IsMediaExt(ext))   return CopyCoTaskString(L"🎬 顺压 · 视频播放", ppszName);
        if (IsDocumentOrCodeExt(ext)) return CopyCoTaskString(L"📄 顺压 · 打开查看", ppszName);
        return CopyCoTaskString(L"🗜️ 顺压 · 压缩为 ZIP", ppszName);
    }

    IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* ppszIcon) override
    {
        return CopyCoTaskString(GetFlowZipExePath() + L",0", ppszIcon);
    }

    IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* ppszInfotip) override { *ppszInfotip = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* pguidCommandName) override { *pguidCommandName = CLSID_FlowZipQuickCommand; return S_OK; }

    IFACEMETHODIMP GetState(IShellItemArray* psiItemArray, BOOL, EXPCMDSTATE* pCmdState) override
    {
        if (!ReadContextMenuFlag(L"Enabled", true))
        {
            *pCmdState = ECS_HIDDEN;
            return S_OK;
        }

        std::wstring path;
        bool isFolder = false;
        if (!TryGetFirstSelectedPath(psiItemArray, path, isFolder))
        {
            *pCmdState = ECS_HIDDEN;
            return S_OK;
        }

        std::wstring ext = isFolder ? L"" : GetLowerExt(path);
        bool visible = true;
        if (!isFolder && IsArchiveExt(ext)) visible = ReadContextMenuFlag(L"Archives", true);
        else if (!isFolder && IsImageExt(ext)) visible = ReadContextMenuFlag(L"Images", true);
        else if (!isFolder && IsMediaExt(ext)) visible = ReadContextMenuFlag(L"Media", true);
        else visible = ReadContextMenuFlag(L"General", true);

        *pCmdState = visible ? ECS_ENABLED : ECS_HIDDEN;
        return S_OK;
    }

    IFACEMETHODIMP Invoke(IShellItemArray* psiItemArray, IBindCtx*) override
    {
        std::wstring path;
        bool isFolder = false;
        if (!TryGetFirstSelectedPath(psiItemArray, path, isFolder))
            return E_FAIL;

        std::wstring exe = GetFlowZipExePath();
        std::wstring ext = isFolder ? L"" : GetLowerExt(path);
        std::wstring args;

        if (!isFolder && IsArchiveExt(ext))
            args = L"--smart-extract \"" + path + L"\"";
        else if (!isFolder && (IsImageExt(ext) || IsMediaExt(ext) || IsDocumentOrCodeExt(ext)))
            args = L"\"" + path + L"\"";
        else
            args = L"--compress-zip \"" + path + L"\"";

        ShellExecuteW(nullptr, L"open", exe.c_str(), args.c_str(), nullptr, SW_SHOWNORMAL);
        return S_OK;
    }

    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* pFlags) override { *pFlags = ECF_DEFAULT; return S_OK; }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** ppEnum) override { *ppEnum = nullptr; return E_NOTIMPL; }

private:
    std::atomic<long> m_ref;
};

// ============================================================================
// 2. Sub-Commands inside "顺压 FlowZip 更多 >"
// ============================================================================
class FlowZipSubCommand final : public IExplorerCommand
{
public:
    FlowZipSubCommand(std::wstring title, std::wstring cliFlag, TargetCategory category)
        : m_ref(1), m_title(std::move(title)), m_cliFlag(std::move(cliFlag)), m_category(category)
    {
        g_refCount++;
    }

    ~FlowZipSubCommand() { g_refCount--; }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IExplorerCommand))
        {
            *ppv = static_cast<IExplorerCommand*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override { return ++m_ref; }
    IFACEMETHODIMP_(ULONG) Release() override { long r = --m_ref; if (r == 0) delete this; return r; }

    IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* ppszName) override { return CopyCoTaskString(m_title, ppszName); }
    IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* ppszIcon) override { return CopyCoTaskString(GetFlowZipExePath() + L",0", ppszIcon); }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* ppszInfotip) override { *ppszInfotip = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetCanonicalName(GUID* pguidCommandName) override { *pguidCommandName = GUID_NULL; return E_NOTIMPL; }

    IFACEMETHODIMP GetState(IShellItemArray* psiItemArray, BOOL, EXPCMDSTATE* pCmdState) override
    {
        std::wstring path;
        bool isFolder = false;
        if (!TryGetFirstSelectedPath(psiItemArray, path, isFolder)) { *pCmdState = ECS_HIDDEN; return S_OK; }

        std::wstring ext = isFolder ? L"" : GetLowerExt(path);
        bool isArc = !isFolder && IsArchiveExt(ext);
        bool isImg = !isFolder && IsImageExt(ext);
        bool isMed = !isFolder && IsMediaExt(ext);

        bool visible = false;
        switch (m_category)
        {
        case TargetCategory::ArchiveOnly:       visible = isArc && ReadContextMenuFlag(L"Archives", true); break;
        case TargetCategory::ImageOnly:         visible = isImg && ReadContextMenuFlag(L"Images", true); break;
        case TargetCategory::MediaOnly:         visible = isMed && ReadContextMenuFlag(L"Media", true); break;
        case TargetCategory::GeneralNonArchive: visible = !isArc && ReadContextMenuFlag(L"General", true); break;
        }

        *pCmdState = visible ? ECS_ENABLED : ECS_HIDDEN;
        return S_OK;
    }

    IFACEMETHODIMP Invoke(IShellItemArray* psiItemArray, IBindCtx*) override
    {
        std::wstring path;
        bool isFolder = false;
        if (!TryGetFirstSelectedPath(psiItemArray, path, isFolder)) return E_FAIL;

        std::wstring exe = GetFlowZipExePath();
        std::wstring args = m_cliFlag.empty() ? (L"\"" + path + L"\"") : (m_cliFlag + L" \"" + path + L"\"");
        ShellExecuteW(nullptr, L"open", exe.c_str(), args.c_str(), nullptr, SW_SHOWNORMAL);
        return S_OK;
    }

    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* pFlags) override { *pFlags = ECF_DEFAULT; return S_OK; }
    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** ppEnum) override { *ppEnum = nullptr; return E_NOTIMPL; }

private:
    std::atomic<long> m_ref;
    std::wstring m_title;
    std::wstring m_cliFlag;
    TargetCategory m_category;
};

class FlowZipCommandEnum final : public IEnumExplorerCommand
{
public:
    explicit FlowZipCommandEnum(std::vector<IExplorerCommand*> commands)
        : m_ref(1), m_index(0), m_commands(std::move(commands)) { g_refCount++; }

    ~FlowZipCommandEnum()
    {
        for (auto* cmd : m_commands) if (cmd) cmd->Release();
        g_refCount--;
    }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IEnumExplorerCommand))
        {
            *ppv = static_cast<IEnumExplorerCommand*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override { return ++m_ref; }
    IFACEMETHODIMP_(ULONG) Release() override { long r = --m_ref; if (r == 0) delete this; return r; }

    IFACEMETHODIMP Next(ULONG celt, IExplorerCommand** pUICommand, ULONG* pceltFetched) override
    {
        ULONG fetched = 0;
        while (fetched < celt && m_index < m_commands.size())
        {
            pUICommand[fetched] = m_commands[m_index];
            pUICommand[fetched]->AddRef();
            fetched++;
            m_index++;
        }
        if (pceltFetched) *pceltFetched = fetched;
        return (fetched == celt) ? S_OK : S_FALSE;
    }

    IFACEMETHODIMP Skip(ULONG celt) override { m_index = (std::min)(m_index + celt, m_commands.size()); return (m_index < m_commands.size()) ? S_OK : S_FALSE; }
    IFACEMETHODIMP Reset() override { m_index = 0; return S_OK; }
    IFACEMETHODIMP Clone(IEnumExplorerCommand** ppenum) override { *ppenum = nullptr; return E_NOTIMPL; }

private:
    std::atomic<long> m_ref;
    size_t m_index;
    std::vector<IExplorerCommand*> m_commands;
};

class FlowZipMoreCommand final : public IExplorerCommand
{
public:
    FlowZipMoreCommand() : m_ref(1) { g_refCount++; }
    ~FlowZipMoreCommand() { g_refCount--; }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IExplorerCommand))
        {
            *ppv = static_cast<IExplorerCommand*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override { return ++m_ref; }
    IFACEMETHODIMP_(ULONG) Release() override { long r = --m_ref; if (r == 0) delete this; return r; }

    IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* ppszName) override { return CopyCoTaskString(L"顺压 FlowZip 更多", ppszName); }
    IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* ppszIcon) override { return CopyCoTaskString(GetFlowZipExePath() + L",0", ppszIcon); }
    IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* ppszInfotip) override { return CopyCoTaskString(L"顺压更多解压、压缩与高级文件工具", ppszInfotip); }
    IFACEMETHODIMP GetCanonicalName(GUID* pguidCommandName) override { *pguidCommandName = CLSID_FlowZipMoreCommand; return S_OK; }

    IFACEMETHODIMP GetState(IShellItemArray* psiItemArray, BOOL, EXPCMDSTATE* pCmdState) override
    {
        if (!ReadContextMenuFlag(L"Enabled", true)) { *pCmdState = ECS_HIDDEN; return S_OK; }
        std::wstring path;
        bool isFolder = false;
        *pCmdState = TryGetFirstSelectedPath(psiItemArray, path, isFolder) ? ECS_ENABLED : ECS_HIDDEN;
        return S_OK;
    }

    IFACEMETHODIMP Invoke(IShellItemArray*, IBindCtx*) override { return S_OK; }
    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* pFlags) override { *pFlags = ECF_HASSUBCOMMANDS; return S_OK; }

    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** ppEnum) override
    {
        if (!ppEnum) return E_POINTER;
        std::vector<IExplorerCommand*> items;

        items.push_back(new FlowZipSubCommand(L"📂 解压到当前文件夹", L"--extract-here", TargetCategory::ArchiveOnly));
        items.push_back(new FlowZipSubCommand(L"📁 解压到同名文件夹", L"--extract-folder", TargetCategory::ArchiveOnly));
        items.push_back(new FlowZipSubCommand(L"🎯 解压到指定位置...", L"--extract-to", TargetCategory::ArchiveOnly));
        items.push_back(new FlowZipSubCommand(L"👁 免解压直看 / 打开", L"", TargetCategory::ArchiveOnly));

        items.push_back(new FlowZipSubCommand(L"🗜️ 快速压缩为 ZIP", L"--compress-zip", TargetCategory::GeneralNonArchive));
        items.push_back(new FlowZipSubCommand(L"👁 在顺压中打开", L"", TargetCategory::GeneralNonArchive));

        *ppEnum = new FlowZipCommandEnum(std::move(items));
        return S_OK;
    }

private:
    std::atomic<long> m_ref;
};

// ============================================================================
// COM Class Factory (serves both QuickCommand & MoreCommand)
// ============================================================================
class FlowZipClassFactory final : public IClassFactory
{
public:
    explicit FlowZipClassFactory(bool isQuick) : m_ref(1), m_isQuick(isQuick) { g_refCount++; }
    ~FlowZipClassFactory() { g_refCount--; }

    IFACEMETHODIMP QueryInterface(REFIID riid, void** ppv) override
    {
        if (!ppv) return E_POINTER;
        if (IsEqualIID(riid, IID_IUnknown) || IsEqualIID(riid, IID_IClassFactory))
        {
            *ppv = static_cast<IClassFactory*>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    IFACEMETHODIMP_(ULONG) AddRef() override { return ++m_ref; }
    IFACEMETHODIMP_(ULONG) Release() override { long r = --m_ref; if (r == 0) delete this; return r; }

    IFACEMETHODIMP CreateInstance(IUnknown* pUnkOuter, REFIID riid, void** ppv) override
    {
        if (pUnkOuter) return CLASS_E_NOAGGREGATION;
        IExplorerCommand* cmd = m_isQuick
            ? static_cast<IExplorerCommand*>(new FlowZipQuickCommand())
            : static_cast<IExplorerCommand*>(new FlowZipMoreCommand());
        HRESULT hr = cmd->QueryInterface(riid, ppv);
        cmd->Release();
        return hr;
    }

    IFACEMETHODIMP LockServer(BOOL fLock) override { if (fLock) g_refCount++; else g_refCount--; return S_OK; }

private:
    std::atomic<long> m_ref;
    bool m_isQuick;
};

BOOL APIENTRY DllMain(HMODULE hModule, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) { g_hModule = hModule; DisableThreadLibraryCalls(hModule); }
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID rclsid, REFIID riid, void** ppv)
{
    bool isQuick = IsEqualCLSID(rclsid, CLSID_FlowZipQuickCommand);
    bool isMore = IsEqualCLSID(rclsid, CLSID_FlowZipMoreCommand);
    if (!isQuick && !isMore) return CLASS_E_CLASSNOTAVAILABLE;

    auto* factory = new FlowZipClassFactory(isQuick);
    HRESULT hr = factory->QueryInterface(riid, ppv);
    factory->Release();
    return hr;
}

STDAPI DllCanUnloadNow() { return (g_refCount == 0) ? S_OK : S_FALSE; }
