# 顺压 · FlowZip

一款面向 Windows 的轻量级开源全能文件与媒体终端，聚焦**本地文件的打开、预览、解压、播放与轻处理**（不碰桌面整理、不驻留悬浮窗、无广告）。

## 核心功能（v0.1.0 MVP）

- **多标签统一工作台**：文件浏览、压缩包、图片、视频、文本/代码全部在同一个轻量暗黑 Fluent 窗口中以标签页形式打开，支持全局拖拽文件/文件夹到窗口。
- **压缩与解压（ZIP / 7z / RAR / TAR / GZ）**：
  - **虚拟目录浏览**：像逛文件夹一样浏览压缩包内部层级。
  - **免解压直看**：双击压缩包里的图片（支持左右方向键连续翻页）、视频、音频、文本/代码，无需解压整个压缩包即可秒开。
  - **智能解压**：自动判断压缩包根目录结构（单根直接解压，多散文件自动建同名文件夹），拒绝弄乱目录。
  - **一键打包**：在文件列表中选中文件或文件夹一键打包为 `.zip`。
- **极速图片查看器**：滚轮平滑缩放、拖拽平移、旋转/水平翻转、同目录/同压缩包左右键切换、一键另存为 PNG/JPG/BMP。
- **音视频播放器**：支持进度拖动、快进/快退 5 秒、倍速切换（0.5x~2.0x）、音量/静音、同目录连续切换。
- **文档 / 代码 / 十六进制查看器**：智能识别编码、关键词查找、自动换行、字号调节，支持任意二进制文件一键切换 **Hex Dump** 视图。

## Windows 11 一级现代右键菜单（IExplorerCommand + Sparse Package）

本项目包含完整的原生 C++ COM 外壳扩展（`ShellExtension/`）与 Sparse Package 打包方案（`Packaging/`），可在 Windows 11 资源管理器第一层现代右键菜单中直接显示「顺压 FlowZip」级联菜单：

1. 在 Visual Studio Installer 中确保勾选 **使用 C++ 的桌面开发** 与 **Windows 11 SDK**。
2. 运行一键编译、打包、自签名与注册脚本：

```powershell
.\Packaging\Build-Win11ContextMenu.ps1 -Install
```

卸载：

```powershell
.\Packaging\Build-Win11ContextMenu.ps1 -Uninstall
```

## 环境要求与构建

- Windows 10 / 11
- .NET 6.0 SDK（或更高版本）

```powershell
dotnet build -c Release
dotnet run
```
