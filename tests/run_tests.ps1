$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$exePath = Join-Path $root 'dist\TelaControl.exe'
if (-not (Test-Path $exePath)) {
    $exePath = Join-Path $root 'TelaControl.exe'
}

if (-not (Test-Path $exePath)) {
    throw "TelaControl.exe not found at $exePath. Run build.ps1 first."
}

Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName WindowsBase

[System.Reflection.Assembly]::LoadFrom($exePath) | Out-Null

$passed = 0
$failed = 0

function Assert-True($condition, $name) {
    if ($condition) {
        Write-Host "[PASS] $name" -ForegroundColor Green
        $script:passed++
    } else {
        Write-Host "[FAIL] $name" -ForegroundColor Red
        $script:failed++
    }
}

Write-Host "=== TelaControl Universal Automated Test Suite ===" -ForegroundColor Cyan

# 1. XAML Theme Validation
$theme = [TelaControl.ThemeResources]::BuildDarkTheme()
Assert-True ($theme.Count -ge 15) "Dark WPF ResourceDictionary parses cleanly ($($theme.Count) resources)"

# 2. Live Multi-Monitor Auto-Detection
$ctrl = New-Object TelaControl.DisplayController
$monitors = $ctrl.GetMonitors($true)
Assert-True ($monitors.Count -ge 1) "Live display auto-detection found $($monitors.Count) active screen(s)"

$keys = @{}
foreach ($m in $monitors) {
    $key = [TelaControl.SettingsManager]::BuildDeviceKey($m)
    Assert-True (-not [string]::IsNullOrWhiteSpace($m.DeviceName)) "Monitor #$($m.Index) has DeviceName ($($m.DeviceName))"
    Assert-True (-not [string]::IsNullOrWhiteSpace($m.DisplayTitle)) "Monitor #$($m.Index) has friendly title ($($m.DisplayTitle))"
    Assert-True ($m.Width -gt 0 -and $m.Height -gt 0) "Monitor #$($m.Index) has valid resolution ($($m.Width)x$($m.Height) @ $($m.RefreshRate)Hz)"
    Assert-True ($m.NativeWidth -gt 0 -and $m.NativeHeight -gt 0) "Monitor #$($m.Index) detected EDID native resolution ($($m.NativeWidth)x$($m.NativeHeight) @ $($m.NativeRefreshRate)Hz)"
    Assert-True ($m.SupportedModes.Count -gt 0) "Monitor #$($m.Index) enumerated $($m.SupportedModes.Count) supported display modes"
    $topSafe = $m.SupportedModes[0]
    Assert-True (-not $topSafe.ExceedsNative -and $topSafe.Width -eq $m.NativeWidth -and $topSafe.Height -eq $m.NativeHeight) "Monitor #$($m.Index) top resolution is safe EDID native ($($topSafe.ResolutionDisplayText))"
    $overNativeCount = @($m.SupportedModes | Where-Object { $_.ExceedsNative }).Count
    Write-Host "       -> Non-native oversized modes filtered by default: $overNativeCount" -ForegroundColor DarkGray
    Assert-True (-not $keys.ContainsKey($key)) "Monitor #$($m.Index) produces unique profile key ($key)"
    $keys[$key] = $true

    # Verify GDI Gamma Ramp Read per detected monitor
    $hdc = [TelaControl.NativeDisplayApi]::CreateDC('DISPLAY', $m.DeviceName, $null, [IntPtr]::Zero)
    $rampOk = $false
    if ($hdc -ne [IntPtr]::Zero) {
        $r = New-Object TelaControl.NativeDisplayApi+RAMP
        $r.Red = New-Object uint16[] 256
        $r.Green = New-Object uint16[] 256
        $r.Blue = New-Object uint16[] 256
        $rampOk = [TelaControl.NativeDisplayApi]::GetDeviceGammaRamp($hdc, [ref]$r)
        [TelaControl.NativeDisplayApi]::DeleteDC($hdc) | Out-Null
    }
    Assert-True $rampOk "Monitor #$($m.Index) GDI GetDeviceGammaRamp succeeds"
}

# 3. Color Temperature Math (Kelvin -> RGB)
[double]$rWarm = 0; [double]$gWarm = 0; [double]$bWarm = 0
[TelaControl.DisplayController]::KelvinToRgbMultipliers(2600, [ref]$rWarm, [ref]$gWarm, [ref]$bWarm)
Assert-True ($rWarm -gt $gWarm -and $gWarm -gt $bWarm -and $bWarm -ge 0) ("Warm 2600K reduces blue channel (R={0:0.00}, G={1:0.00}, B={2:0.00})" -f $rWarm, $gWarm, $bWarm)

[double]$rNeu = 0; [double]$gNeu = 0; [double]$bNeu = 0
[TelaControl.DisplayController]::KelvinToRgbMultipliers(6500, [ref]$rNeu, [ref]$gNeu, [ref]$bNeu)
Assert-True ($rNeu -gt 0.95 -and $gNeu -gt 0.95 -and $bNeu -gt 0.95) ("Neutral 6500K is balanced white (R={0:0.00}, G={1:0.00}, B={2:0.00})" -f $rNeu, $gNeu, $bNeu)

[double]$rCool = 0; [double]$gCool = 0; [double]$bCool = 0
[TelaControl.DisplayController]::KelvinToRgbMultipliers(9500, [ref]$rCool, [ref]$gCool, [ref]$bCool)
Assert-True ($bCool -gt $rCool -and $rCool -gt 0.5) ("Cool 9500K emphasizes blue channel (R={0:0.00}, G={1:0.00}, B={2:0.00})" -f $rCool, $gCool, $bCool)

# 4. Gamma Ramp Windows ICM Safe Clamping Verification
$safeRamp = [TelaControl.DisplayController]::BuildGammaRamp(0.20, 0.12, 0.05, 0.85, $true)
$maxDev = 0
for ($i = 0; $i -lt 256; $i++) {
    $id = $i * 256
    $dR = [Math]::Abs([int]$safeRamp.Red[$i] - $id)
    $dG = [Math]::Abs([int]$safeRamp.Green[$i] - $id)
    $dB = [Math]::Abs([int]$safeRamp.Blue[$i] - $id)
    if ($dR -gt $maxDev) { $maxDev = $dR }
    if ($dG -gt $maxDev) { $maxDev = $dG }
    if ($dB -gt $maxDev) { $maxDev = $dB }
}
Assert-True ($maxDev -le 30500) "Windows-safe clamped gamma ramp stays within ICM limit (max deviation=$maxDev <= 30500)"

# 5. Universal N-Monitor (6 screens + identical models) Persistence Test
$tmpSettings = Join-Path $env:TEMP ("telacontrol_test_" + [Guid]::NewGuid().ToString("N") + ".json")
try {
    $settings = New-Object TelaControl.AppSettings
    $virtualMonitors = @()
    $kelvins = @(6500, 4800, 3400, 2600, 5200, 7800)

    for ($n = 0; $n -lt 6; $n++) {
        $vm = New-Object TelaControl.MonitorInfo
        $vm.Index = $n + 1
        $vm.DeviceName = "\\.\DISPLAY$($n + 1)"
        # Intentionally give monitors #2 and #3 the exact same model name with different EDID paths
        $vm.FriendlyName = if ($n -eq 0) { "Tela do Notebook" } elseif ($n -in @(1,2)) { "Dell P2419H" } else { "Monitor UltraWide $n" }
        $vm.MonitorDevicePath = "\\?\DISPLAY#MOCK00$n#4&12345678&$n&UID$n"
        $vm.IsInternal = ($n -eq 0)
        $vm.ConnectionType = if ($n -eq 0) { "Integrada (Notebook)" } else { "DisplayPort" }
        $vm.ColorState.TemperatureKelvin = $kelvins[$n]
        $vm.ColorState.SoftwareBrightness = 100 - ($n * 10)
        $virtualMonitors += $vm
        [TelaControl.SettingsManager]::SaveMonitorState($settings, $vm, $tmpSettings)
    }

    $reloaded = [TelaControl.SettingsManager]::LoadFromPath($tmpSettings)
    Assert-True ($reloaded.Profiles.Count -eq 6) "Saved 6 independent profiles including 2 identical Dell P2419H monitors"

    $allRestored = $true
    for ($n = 0; $n -lt 6; $n++) {
        $probe = New-Object TelaControl.MonitorInfo
        $probe.DeviceName = $virtualMonitors[$n].DeviceName
        $probe.FriendlyName = $virtualMonitors[$n].FriendlyName
        $probe.MonitorDevicePath = $virtualMonitors[$n].MonitorDevicePath
        $ok = [TelaControl.SettingsManager]::TryRestoreMonitorState($reloaded, $probe)
        if (-not $ok -or $probe.ColorState.TemperatureKelvin -ne $kelvins[$n] -or $probe.ColorState.SoftwareBrightness -ne (100 - $n * 10)) {
            $allRestored = $false
        }
    }
    Assert-True $allRestored "All 6 virtual monitors restored exact independent Kelvin and brightness profiles"
}
finally {
    if (Test-Path $tmpSettings) { Remove-Item -Force $tmpSettings }
}

# 6. Power-Off / Inactive Monitor Model & Button Style Validation
$offModel = New-Object TelaControl.MonitorInfo
$offModel.Index = 2
$offModel.FriendlyName = "S1"
$offModel.ConnectionType = "DisplayPort"
$offModel.IsActive = $false
Assert-True ($offModel.ShortBadge -like "*Desligada*") "Inactive monitor ShortBadge clearly indicates turned-off state ($($offModel.ShortBadge))"
Assert-True ($offModel.ResolutionSummary -like "*Desligada*") "Inactive monitor ResolutionSummary indicates turned-off state ($($offModel.ResolutionSummary))"
Assert-True ($theme.Contains("SuccessButton") -and $theme.Contains("DangerButton")) "Theme includes SuccessButton and DangerButton styles for power controls"

# 7. Full WPF MainWindow Initialization & Cleanup Test
$win = New-Object TelaControl.MainWindow
Assert-True ($win -ne $null -and $win.Title -like "*TelaControl*") "WPF MainWindow constructs cleanly with live monitors"
$win.Close()

Write-Host ""
Write-Host "Results: $passed passed, $failed failed." -ForegroundColor $(if ($failed -eq 0) { 'Green' } else { 'Red' })
if ($failed -gt 0) { exit 1 }
