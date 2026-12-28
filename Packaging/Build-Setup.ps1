<#
.SYNOPSIS
    一键打包「顺压 FlowZip」Bandizip 风格单文件安装程序 (FlowZipSetup-v0.2.0-x64.exe) 与便携版 ZIP。
#>
$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$DistDir = Join-Path $PSScriptRoot "dist"
$StageAppDir = Join-Path $DistDir "stage_app"
$PayloadDir = Join-Path $RepoRoot "Installer\Payload"
$PayloadZip = Join-Path $PayloadDir "app.zip"
$SetupPublishDir = Join-Path $DistDir "stage_setup"
$FinalSetupExe = Join-Path $DistDir "FlowZipSetup-v0.0.4-x64.exe"
$FinalPortableZip = Join-Path $DistDir "FlowZip-v0.0.4-win-x64-Portable.zip"

Get-Process FlowZip, FlowZipSetup -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

New-Item -ItemType Directory -Force -Path $DistDir, $PayloadDir | Out-Null
if (Test-Path $StageAppDir) { Remove-Item -Recurse -Force $StageAppDir }
if (Test-Path $SetupPublishDir) { Remove-Item -Recurse -Force $SetupPublishDir }
if (Test-Path $PayloadZip) { Remove-Item -Force $PayloadZip }

Write-Host "[1/4] 发布 FlowZip 主程序 (Release win-x64)..." -ForegroundColor Cyan
dotnet publish (Join-Path $RepoRoot "FlowZip.csproj") -c Release -r win-x64 --self-contained false -o $StageAppDir
if ($LASTEXITCODE -ne 0) { throw "FlowZip 主程序发布失败" }

# Include Win11 IExplorerCommand DLL & Sparse MSIX if built
$shellDll = Join-Path $RepoRoot "ShellExtension\bin\Release\x64\FlowZip.ShellExtension.dll"
$sparseMsix = Join-Path $DistDir "FlowZip.Sparse.msix"
if (Test-Path $shellDll) { Copy-Item $shellDll $StageAppDir -Force }
if (Test-Path $sparseMsix) { Copy-Item $sparseMsix $StageAppDir -Force }

# Remove non-runtime build artifacts (PDB symbols, XML IntelliSense docs, unused WinForms WebView2 wrapper, duplicate native Loader)
Get-ChildItem $StageAppDir -Recurse -Include "*.pdb","*.xml" | Remove-Item -Force -ErrorAction SilentlyContinue
$unusedWinFormsWv2 = Join-Path $StageAppDir "Microsoft.Web.WebView2.WinForms.dll"
if (Test-Path $unusedWinFormsWv2) { Remove-Item $unusedWinFormsWv2 -Force }
$rootLoader = Join-Path $StageAppDir "WebView2Loader.dll"
$nestedLoader = Join-Path $StageAppDir "runtimes\win-x64\native\WebView2Loader.dll"
if ((Test-Path $rootLoader) -and (Test-Path $nestedLoader)) {
    Remove-Item (Join-Path $StageAppDir "runtimes") -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "[2/4] 打包内置程序负载 app.zip 与便携版 ZIP (无损极限压缩)..." -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($StageAppDir, $PayloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Copy-Item $PayloadZip $FinalPortableZip -Force

Write-Host "[3/4] 编译单文件安装器 FlowZipSetup.exe..." -ForegroundColor Cyan
dotnet publish (Join-Path $RepoRoot "Installer\FlowZipSetup.csproj") `
    -c Release -r win-x64 --self-contained false `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o $SetupPublishDir
if ($LASTEXITCODE -ne 0) { throw "FlowZipSetup 编译失败" }

Write-Host "[4/4] 输出最终安装包..." -ForegroundColor Cyan
Copy-Item (Join-Path $SetupPublishDir "FlowZipSetup.exe") $FinalSetupExe -Force

Remove-Item -Recurse -Force $StageAppDir, $SetupPublishDir -ErrorAction SilentlyContinue

$exeMB = [math]::Round((Get-Item $FinalSetupExe).Length / 1MB, 2)
$zipMB = [math]::Round((Get-Item $FinalPortableZip).Length / 1MB, 2)
Write-Host "`n✅ 打包完成！" -ForegroundColor Green
Write-Host "  • 单文件安装器: $FinalSetupExe ($exeMB MB)" -ForegroundColor Cyan
Write-Host "  • 绿色便携压缩包: $FinalPortableZip ($zipMB MB)" -ForegroundColor Cyan
