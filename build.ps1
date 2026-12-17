param(
    [string]$OutPath = ""
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
$iconPath = Join-Path $root 'assets\app.ico'
$distDir = Join-Path $root 'dist'

if (-not (Test-Path $distDir)) {
    New-Item -ItemType Directory -Force -Path $distDir | Out-Null
}

if ([string]::IsNullOrWhiteSpace($OutPath)) {
    $OutPath = Join-Path $distDir 'TelaControl.exe'
}

if (-not (Test-Path $iconPath)) {
    Write-Host "Generating application icon..."
    & (Join-Path $root 'assets\make_icon.ps1') -OutputPath $iconPath
}

$sources = Get-ChildItem -Path (Join-Path $root 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }

$refs = @(
    "$fw\WPF\PresentationFramework.dll",
    "$fw\WPF\PresentationCore.dll",
    "$fw\WPF\WindowsBase.dll",
    "$fw\System.Xaml.dll",
    "$fw\System.Windows.Forms.dll",
    "$fw\System.Drawing.dll",
    "$fw\System.Management.dll",
    "$fw\System.Web.Extensions.dll",
    "$fw\System.Core.dll"
)

$argsList = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/platform:anycpu',
    "/win32icon:$iconPath",
    "/out:$OutPath"
)

foreach ($r in $refs) {
    $argsList += "/reference:$r"
}

$argsList += $sources

Write-Host "Compiling TelaControl (AnyCPU universal binary)..."
& $csc @argsList

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

Write-Host "Build succeeded: $OutPath" -ForegroundColor Green

# Also refresh root TelaControl.exe if not currently locked by a running instance
$rootExe = Join-Path $root 'TelaControl.exe'
if ($OutPath -ne $rootExe) {
    try {
        Copy-Item -Path $OutPath -Destination $rootExe -Force -ErrorAction Stop
        Write-Host "Updated root binary: $rootExe" -ForegroundColor Green
    } catch {
        Write-Host "Note: $rootExe is currently running; new binary is ready at $OutPath" -ForegroundColor Yellow
    }
}
