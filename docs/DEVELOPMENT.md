# 顺压 FlowZip 开发交接手册

## 1. 换一台电脑继续开发

### 环境要求
1. Windows 10 / 11 (x64)
2. **.NET 6.0 SDK**（或更高版本）
3. **Visual Studio 2022**（勾选「使用 C++ 的桌面开发」与「Windows 11 SDK 10.0.22621+」，用于编译 C++ `IExplorerCommand` 外壳扩展与 `makeappx`/`signtool`）
4. **Git** 与 **GitHub CLI (`gh`)**

### 拉取源码与本地构建
```powershell
gh auth login
gh repo clone SCBZ1996/FlowZip-Source FlowZip
Set-Location FlowZip

# 1. 编译并运行主程序
dotnet build FlowZip.csproj -c Release
.\bin\Release\net6.0-windows10.0.19041.0\FlowZip.exe

# 2. 编译 C++ Win11 一级右键菜单 COM 扩展并打包签名 Sparse Package
.\Packaging\Build-Win11ContextMenu.ps1 -Install

# 3. 一键打包单文件安装程序 (FlowZipSetup-v*.exe) 与绿色便携包
.\Packaging\Build-Setup.ps1
```

---

## 2. 仓库与线上发版矩阵（对齐「桌舱」架构）

| 角色 | 平台 / 地址 | 用途 |
| :--- | :--- | :--- |
| **私密源码开发库** | `https://github.com/SCBZ1996/FlowZip-Source` | 存放全量源码、C++ 扩展、安装器工程与交接文档（换机开发主仓） |
| **GitHub 公开仓 & Releases** | `https://github.com/SCBZ1996/FlowZip` | 开源展示 + 官方海外 Releases 更新源 |
| **Gitee 国内发行仓** | `https://gitee.com/zhuocang/flowzip-releases` | 国内高速更新源（优先竞速） |
| **GitCode 国内发行仓** | `https://gitcode.com/zhuocang/flowzip-releases` | 国内备用高速更新源（优先竞速） |
| **蓝奏云存包目录** | `https://wwaqu.lanzoub.com/b0j20f6pi`（提取码：`c1ue`，目录名：`顺压`） | 国内免登直连高速网盘备份 |

---

## 3. 软件更新策略

客户端 [UpdateService.cs](../Services/UpdateService.cs) 启动后延迟 1.2 秒后台并发竞速请求 **Gitee + GitCode + GitHub**（任一源返回后给予 800ms 宽限期比较版本号，择优取最高版本）：

- **大版本强制更新**：
  - `Latest.Major > Current.Major`（如 `0.x.x → 1.0.0`）
  - 或 Release 正文包含 `[FORCE]` / `[强制更新]`
  - 或 Release 正文包含 `min_version: x.y.z` 且当前版本低于该值
  - 触发模态拦截窗口，隐藏“暂不更新/忽略”，仅允许立即更新、蓝奏云下载或退出。
- **小版本可选更新**：
  - 同主版本下的 Minor/Patch 升级，支持「暂不更新」与「忽略此版本」。

---

## 4. 目录结构说明

- `Services/`：核心引擎（`ArchiveService`、`ContextMenuService`、`Win11SparsePackageService`、`OcrAndExifService`、`LanTransferService`、`DiffService`、`SecurityFileService`、`MediaConverterService`、`PdfToolsService`、`DiskAnalyzerService`、`FileToolsService`、`ThemeService`、`UpdateService`、`InstallerService`、`SettingsService`）
- `Views/`：Apple Liquid Glass 视图层（`DashboardView`、`HomeView`、`ArchiveView`、`ImageViewerView`、`MediaPlayerView`、`TextViewerView`、`DataTableViewerView`、`DocumentViewerView`、`FontViewerView`、`ConverterView`、`LanTransferView`、`DiffView`、`SecurityView`、`CleanerView`、`UtilityView`、`SettingsInstallView`、`UpdatePromptWindow`、`QuickTaskWindow`）
- `ShellExtension/`：原生 C++ x64 `IExplorerCommand` COM 外壳扩展（双 CLSID：一级直达动作 + 紧邻更多菜单）
- `Installer/`：Bandizip 风格 8 国语言单文件安装向导（默认 D 盘 + 快捷切盘）
- `Packaging/`：Win11 Sparse Package 清单与一键构建脚本
