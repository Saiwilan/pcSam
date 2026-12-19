$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$SrcDir = Join-Path $Root "src"
$OutExe = Join-Path $Root "pcSam.exe"
$IconPath = Join-Path $Root "app.ico"
$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$FxDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$WpfDir = Join-Path $FxDir "WPF"

if (-not (Test-Path $Csc)) {
    throw "csc.exe not found at $Csc"
}

$Sources = @(
    (Join-Path $SrcDir "Config.cs"),
    (Join-Path $SrcDir "Themes.cs"),
    (Join-Path $SrcDir "AppIcons.cs"),
    (Join-Path $SrcDir "SamsungTvClient.cs"),
    (Join-Path $SrcDir "TvDiscovery.cs"),
    (Join-Path $SrcDir "TrayIconHelper.cs"),
    (Join-Path $SrcDir "VolumePopupWindow.cs"),
    (Join-Path $SrcDir "MediaCenterBridge.cs"),
    (Join-Path $SrcDir "OnboardingWindow.cs"),
    (Join-Path $SrcDir "RemoteWindow.cs"),
    (Join-Path $SrcDir "Program.cs")
)

$WinMeta = "C:\Windows\System32\WinMetadata"
$Refs = @(
    "/r:$WpfDir\PresentationCore.dll",
    "/r:$WpfDir\PresentationFramework.dll",
    "/r:$WpfDir\WindowsBase.dll",
    "/r:$FxDir\System.Xaml.dll",
    "/r:$FxDir\System.Windows.Forms.dll",
    "/r:$FxDir\System.Drawing.dll",
    "/r:$FxDir\System.Web.Extensions.dll",
    "/r:$FxDir\System.Net.Http.dll",
    "/r:$FxDir\System.Runtime.dll",
    "/r:$FxDir\System.Runtime.WindowsRuntime.dll",
    "/r:$FxDir\System.Runtime.InteropServices.WindowsRuntime.dll",
    "/r:$WinMeta\Windows.Foundation.winmd",
    "/r:$WinMeta\Windows.Media.winmd",
    "/r:$WinMeta\Windows.Storage.winmd"
)

$ShotsDir = Join-Path $Root "docs\screenshots"
$Resources = @(
    "/resource:$ShotsDir\hero-mockup.png,hero-mockup.png",
    "/resource:$ShotsDir\remote-obsidian.png,remote-obsidian.png",
    "/resource:$ShotsDir\keys-apps.png,keys-apps.png",
    "/resource:$ShotsDir\themes-showcase.png,themes-showcase.png"
)

# Pass 1: Build bootstrap exe to generate high-DPI multi-size app.ico
Write-Host "Building bootstrap binary to generate app.ico..."
$Pass1Args = @("/nologo", "/target:winexe", "/platform:x64", "/optimize+", "/out:$OutExe") + $Refs + $Resources + $Sources
& $Csc @Pass1Args
if ($LASTEXITCODE -ne 0) {
    throw "Pass 1 compilation failed with exit code $LASTEXITCODE"
}

& $OutExe --generate-icon $IconPath | Out-Null
Start-Sleep -Milliseconds 300
if (-not (Test-Path $IconPath)) {
    throw "Failed to generate $IconPath"
}

# Pass 2: Compile final standalone exe with embedded app.ico and tour images
Write-Host "Compiling final pcSam.exe with embedded icon..."
$Pass2Args = @("/nologo", "/target:winexe", "/platform:x64", "/optimize+", "/win32icon:$IconPath", "/out:$OutExe") + $Refs + $Resources + $Sources
& $Csc @Pass2Args
if ($LASTEXITCODE -ne 0) {
    throw "Final compilation failed with exit code $LASTEXITCODE"
}

$SizeKb = [Math]::Round((Get-Item $OutExe).Length / 1KB, 1)
Write-Host "SUCCESS: Built $OutExe ($SizeKb KB)"
