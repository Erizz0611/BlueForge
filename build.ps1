param(
    [string]$Version = "",
    [string]$Changelog = "",
    [string]$OutDir = "dist"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

if ([string]::IsNullOrWhiteSpace($Version)) {
    $versionFile = Join-Path $root "VERSION"
    if (Test-Path $versionFile) {
        $Version = (Get-Content $versionFile -Raw).Trim()
    } else {
        $Version = "1.0.0"
    }
}
$Version = $Version.TrimStart('v', 'V')

# Validate numeric version parts for AssemblyVersion (Major.Minor.Build.Revision)
$parts = $Version.Split('.')
while ($parts.Count -lt 3) { $parts += "0" }
$asmVersion = "{0}.{1}.{2}.0" -f $parts[0], $parts[1], $parts[2]

$iconPath = Join-Path $root "assets\BlueForge.ico"
if (-not (Test-Path $iconPath)) {
    & (Join-Path $root "scripts\generate-icon.ps1") -OutPath $iconPath
}

$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$fwDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$wpfDir = Join-Path $fwDir "WPF"

if (-not (Test-Path $csc)) {
    throw "csc.exe not found at $csc"
}

$outFull = if ([System.IO.Path]::IsPathRooted($OutDir)) { $OutDir } else { Join-Path $root $OutDir }
if (-not (Test-Path $outFull)) {
    New-Item -ItemType Directory -Path $outFull -Force | Out-Null
}
$exePath = Join-Path $outFull "BlueForge.exe"

# Temporary generated version attributes (keeps git working tree clean)
$tempVerCs = Join-Path $env:TEMP ("BlueForge_Version_" + [Guid]::NewGuid().ToString("N") + ".cs")
@"
using System.Reflection;

[assembly: AssemblyVersion("$asmVersion")]
[assembly: AssemblyFileVersion("$asmVersion")]
[assembly: AssemblyInformationalVersion("$Version")]
"@ | Set-Content -Path $tempVerCs -Encoding UTF8

try {
    $sources = Get-ChildItem -Path (Join-Path $root "src") -Filter "*.cs" -Recurse |
               Sort-Object FullName |
               Select-Object -ExpandProperty FullName

    $args = @(
        "/nologo",
        "/target:winexe",
        "/platform:anycpu",
        "/optimize+",
        "/debug-",
        "/codepage:65001",
        "/utf8output",
        "/win32icon:$iconPath",
        "/win32manifest:$(Join-Path $root 'app.manifest')",
        "/out:$exePath",
        "/r:$wpfDir\PresentationCore.dll",
        "/r:$wpfDir\PresentationFramework.dll",
        "/r:$wpfDir\WindowsBase.dll",
        "/r:$fwDir\System.Xaml.dll",
        "/r:$fwDir\System.dll",
        "/r:$fwDir\System.Core.dll",
        "/r:$fwDir\System.ServiceProcess.dll",
        "/r:$fwDir\System.Runtime.Serialization.dll",
        "/r:$fwDir\System.Xml.dll",
        "/r:$fwDir\System.Net.Http.dll",
        "/r:$fwDir\Microsoft.CSharp.dll",
        "/resource:$(Join-Path $root 'src\Themes\LightTheme.xaml'),BlueForge.Themes.LightTheme.xaml",
        "/resource:$(Join-Path $root 'src\Themes\DarkTheme.xaml'),BlueForge.Themes.DarkTheme.xaml",
        "/resource:$(Join-Path $root 'src\Themes\Styles.xaml'),BlueForge.Themes.Styles.xaml",
        "/resource:$(Join-Path $root 'src\Localization\Strings.vi.xaml'),BlueForge.Localization.Strings.vi.xaml",
        "/resource:$(Join-Path $root 'src\Localization\Strings.en.xaml'),BlueForge.Localization.Strings.en.xaml",
        $tempVerCs
    ) + $sources

    Write-Host "Building BlueForge v$Version with csc.exe..."
    $output = & $csc @args 2>&1
    if ($LASTEXITCODE -ne 0) {
        $output | ForEach-Object { Write-Host $_ }
        throw "csc.exe failed with exit code $LASTEXITCODE"
    }
    if ($output) {
        $output | ForEach-Object { Write-Host $_ }
    }
}
finally {
    if (Test-Path $tempVerCs) {
        Remove-Item $tempVerCs -Force -ErrorAction SilentlyContinue
    }
}

$exeItem = Get-Item $exePath
$sizeKB = $exeItem.Length / 1KB
if ($sizeKB -ge 300) {
    throw ("Build exceeded 300 KB limit: {0:N2} KB" -f $sizeKB)
}

$sha256 = (Get-FileHash -Path $exePath -Algorithm SHA256).Hash.ToLowerInvariant()
if ([string]::IsNullOrWhiteSpace($Changelog)) {
    $Changelog = "BlueForge v$Version - Lightweight portable Bluetooth manager for Windows 10/11."
}
$publishedAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")

$manifest = [ordered]@{
    version     = $Version
    downloadUrl = "https://github.com/Erizz0611/BlueForge/releases/download/v$Version/BlueForge.exe"
    sha256      = $sha256
    changelog   = $Changelog
    publishedAt = $publishedAt
}
$jsonText = $manifest | ConvertTo-Json -Depth 4
$latestJsonPath = Join-Path $outFull "latest.json"
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($latestJsonPath, $jsonText + "`n", $utf8NoBom)

Write-Host ""
Write-Host ("BUILD OK  : {0}" -f $exePath)
Write-Host ("Size      : {0:N2} KB (< 300 KB)" -f $sizeKB)
Write-Host ("SHA-256   : {0}" -f $sha256)
Write-Host ("Manifest  : {0}" -f $latestJsonPath)
