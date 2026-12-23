<#
.SYNOPSIS
    一键构建、打包、自签名并安装/卸载「顺压 FlowZip」Windows 11 一级现代右键菜单 (IExplorerCommand + Sparse Package)。

.EXAMPLE
    .\Build-Win11ContextMenu.ps1 -Install
    .\Build-Win11ContextMenu.ps1 -Uninstall
#>
param(
    [switch]$Install,
    [switch]$Uninstall,
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$AppOutDir = Join-Path $RepoRoot "bin\Release\net6.0-windows10.0.19041.0"
$ShellProj = Join-Path $RepoRoot "ShellExtension\FlowZip.ShellExtension.vcxproj"
$ShellDll = Join-Path $RepoRoot "ShellExtension\bin\Release\x64\FlowZip.ShellExtension.dll"
$SparseDir = Join-Path $PSScriptRoot "SparsePackage"
$DistDir = Join-Path $PSScriptRoot "dist"
$MsixPath = Join-Path $DistDir "FlowZip.Sparse.msix"
$CertSubject = "CN=FlowZipDev"

if ($Uninstall) {
    Write-Host "[FlowZip] 正在卸载 Win11 一级右键菜单 Sparse Package..." -ForegroundColor Cyan
    Get-AppxPackage -Name "FlowZip.ShellExtension" -ErrorAction SilentlyContinue | Remove-AppxPackage
    Write-Host "[FlowZip] 已彻底卸载 Win11 右键菜单扩展。" -ForegroundColor Green
    exit 0
}

function Find-Tool($pattern) {
    $kitRoot = "C:\Program Files (x86)\Windows Kits\10\bin"
    if (Test-Path $kitRoot) {
        $found = Get-ChildItem $kitRoot -Recurse -Filter $pattern -ErrorAction SilentlyContinue |
                 Where-Object { $_.FullName -like "*\x64\*" } |
                 Sort-Object FullName -Descending |
                 Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    $cmd = Get-Command $pattern -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

$msbuild = "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\amd64\MSBuild.exe"
if (-not (Test-Path $msbuild)) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $vsPath = & $vswhere -latest -products * -property installationPath
        $msbuild = Join-Path $vsPath "MSBuild\Current\Bin\amd64\MSBuild.exe"
    }
}

$makeappx = Find-Tool "makeappx.exe"
$signtool = Find-Tool "signtool.exe"

if (-not $makeappx -or -not $signtool) {
    Write-Host "`n[缺少 Windows 10/11 SDK]" -ForegroundColor Yellow
    Write-Host "未找到 makeappx.exe 或 signtool.exe。请打开 Visual Studio Installer -> 修改 -> 单个组件 -> 勾选:" -ForegroundColor White
    Write-Host "  1. Windows 11 SDK (10.0.22621.0 或更高版本)" -ForegroundColor Cyan
    Write-Host "  2. 使用 C++ 的桌面开发 (MSVC v143)" -ForegroundColor Cyan
    Write-Host "安装完成后重新运行本脚本即可一键打包并启用 Win11 一级右键菜单！`n" -ForegroundColor White
    exit 1
}

if (-not $SkipBuild) {
    Write-Host "[1/4] 编译顺压 FlowZip 主程序 (.NET 6 Release)..." -ForegroundColor Cyan
    Push-Location $RepoRoot
    dotnet build -c Release
    Pop-Location
    if ($LASTEXITCODE -ne 0) { throw "FlowZip 主程序编译失败" }

    Write-Host "[2/4] 编译 C++ IExplorerCommand COM 扩展 (Release|x64)..." -ForegroundColor Cyan
    & $msbuild $ShellProj /p:Configuration=Release /p:Platform=x64 /m /v:minimal
    if ($LASTEXITCODE -ne 0) { throw "FlowZip.ShellExtension.dll 编译失败" }

    Copy-Item $ShellDll (Join-Path $AppOutDir "FlowZip.ShellExtension.dll") -Force
}

Write-Host "[3/4] 打包 Sparse Package (FlowZip.Sparse.msix)..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $DistDir | Out-Null
if (Test-Path $MsixPath) { Remove-Item $MsixPath -Force }
& $makeappx pack /d $SparseDir /p $MsixPath /nv /o
if ($LASTEXITCODE -ne 0) { throw "makeappx 打包失败" }

Write-Host "[4/4] 生成/复用本地开发证书并签名..." -ForegroundColor Cyan
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $CertSubject } | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type Custom -Subject $CertSubject `
        -KeyUsage DigitalSignature -FriendlyName "FlowZip Dev Shell Extension" `
        -CertStoreLocation "Cert:\CurrentUser\My" `
        -TextExtension @("2.5.29.37={text}1.3.6.1.5.5.7.3.3", "2.5.29.19={text}")
}

& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $MsixPath
if ($LASTEXITCODE -ne 0) { throw "MSIX 签名失败" }

# Also copy MSIX next to FlowZip.exe so the app can register it directly
Copy-Item $MsixPath (Join-Path $AppOutDir "FlowZip.Sparse.msix") -Force
Write-Host "`n[完成] 已生成签名后的 Sparse Package: $MsixPath" -ForegroundColor Green

if ($Install) {
    Write-Host "[安装] 正在信任本机开发证书并注册到 Windows 11 一级右键菜单..." -ForegroundColor Cyan
    $cerPath = Join-Path $DistDir "FlowZipDev.cer"
    Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null

    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    $trusted = Get-ChildItem Cert:\LocalMachine\TrustedPeople -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
    if (-not $trusted) {
        if ($isAdmin) {
            Import-Certificate -FilePath $cerPath -CertStoreLocation "Cert:\LocalMachine\TrustedPeople" | Out-Null
            Write-Host "[证书] 已将 FlowZipDev 证书导入 LocalMachine\TrustedPeople。" -ForegroundColor Green
        } else {
            Write-Host "[提示] MSIX 自签名证书需要导入到系统 TrustedPeople（需管理员权限），正在请求 UAC 授权..." -ForegroundColor Yellow
            $p = Start-Process powershell -Verb RunAs -PassThru -Wait -ArgumentList "-NoProfile -ExecutionPolicy Bypass -Command `"Import-Certificate -FilePath '$cerPath' -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople'`""
            if ($p.ExitCode -ne 0) {
                throw "证书导入未完成，请以管理员身份运行本脚本。"
            }
        }
    }

    Get-AppxPackage -Name "FlowZip.ShellExtension" -ErrorAction SilentlyContinue | Remove-AppxPackage
    Add-AppxPackage -Path $MsixPath -ExternalLocation $AppOutDir
    Write-Host "[成功] 顺压 FlowZip 已注册到 Windows 11 第一层现代右键菜单！如未立即显示，重启资源管理器即可生效。" -ForegroundColor Green
}
