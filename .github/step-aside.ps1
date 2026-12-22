# Runs the notch over a real window that fills the work area, as a maximised browser does, and checks with a real
# pointer that it steps aside: clicks reach the window, passing over does nothing, resting on the bar opens the notch.
param([string]$Out = 'step-aside')
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Mouse {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, IntPtr e);
  public static void Click() { mouse_event(2,0,0,0,IntPtr.Zero); System.Threading.Thread.Sleep(40); mouse_event(4,0,0,0,IntPtr.Zero); }
}
'@
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$mid = [int]($screen.Width / 2)
$log = Join-Path $env:LOCALAPPDATA 'Notch\hover.log'
$clicks = Join-Path $Out 'clicks.txt'
$failed = @()

function Picture($name) {
  $b = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
  $g = [System.Drawing.Graphics]::FromImage($b)
  $g.CopyFromScreen(0, 0, 0, 0, $b.Size)
  $b.Save((Join-Path $Out "$name.png")); $g.Dispose(); $b.Dispose()
}
function Move-To($x, $y) { [void][Mouse]::SetCursorPos($x, $y) }
function Lines { $s = [IO.File]::Open($log, 'Open', 'Read', 'ReadWrite'); $r = New-Object IO.StreamReader $s; $t = $r.ReadToEnd(); $r.Dispose(); @($t -split "`r?`n") }
function Last($pattern) { @(Lines | Where-Object { $_ -match $pattern })[-1] }
function Clicks { if (Test-Path $clicks) { @(Get-Content $clicks).Count } else { 0 } }
function Check($what, $ok) { Write-Host ("{0}  {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what); if (-not $ok) { $script:failed += $what } }

(New-Object -ComObject Shell.Application).MinimizeAll()
Move-To $mid 500
$exe = (Get-ChildItem src/Notch.App/bin/Release -Recurse -Filter Notch.exe | Select-Object -First 1).FullName
$notch = Start-Process $exe -ArgumentList '--trace-hover' -PassThru
Start-Sleep 6
Picture '1-desktop'
Check 'over the desktop it keeps its place' (-not (Last 'aside='))

$window = Join-Path $Out 'window.ps1'
@'
param($clicks)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$f = New-Object System.Windows.Forms.Form
$f.FormBorderStyle = 'None'; $f.StartPosition = 'Manual'; $f.Text = 'Tabs'
$f.Bounds = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$f.BackColor = 'White'
$l = New-Object System.Windows.Forms.Label
$l.Text = '| A tab | Another tab | A third tab | A fourth tab | A fifth tab | A sixth tab | A seventh tab | An eighth tab |'
$l.Dock = 'Top'; $l.Height = 40; $l.Font = New-Object System.Drawing.Font 'Segoe UI', 13
$l.Add_MouseDown({ Add-Content $clicks "$($_.X),$($_.Y)" })
$f.Controls.Add($l)
[System.Windows.Forms.Application]::Run($f)
'@ | Set-Content $window
$under = Start-Process powershell -ArgumentList '-NoProfile', '-WindowStyle', 'Hidden', '-File', "`"$window`"", '-clicks', "`"$clicks`"" -PassThru
Start-Sleep 7
Picture '2-window'
Check 'a window under it makes it step aside' ((Last 'aside=') -match 'True')

# A click in the middle of where the pill would be, and one on the bar itself.
$before = Clicks
Move-To $mid 14; Start-Sleep -Milliseconds 30; [Mouse]::Click(); Start-Sleep -Milliseconds 400
Move-To $mid 500; Start-Sleep -Milliseconds 300
Check 'a click on a tab under the pill reaches the window' ((Clicks) -eq $before + 1)
Move-To $mid 1; Start-Sleep -Milliseconds 30; [Mouse]::Click(); Start-Sleep -Milliseconds 900
Check 'a click on the bar reaches the window' ((Clicks) -eq $before + 2)
Check 'and staying there after it does not open the notch' (-not (Last 'expanded='))
Move-To $mid 500; Start-Sleep -Milliseconds 300

foreach ($x in ($mid - 200)..($mid + 200) | Where-Object { $_ % 20 -eq 0 }) { Move-To $x 1; Start-Sleep -Milliseconds 12 }
Move-To $mid 500; Start-Sleep -Milliseconds 700
Check 'passing over the bar does not open the notch' (-not (Last 'expanded='))

Move-To $mid 1; Start-Sleep -Milliseconds 1500
Picture '3-rested'
Check 'resting on the bar opens the notch' (((Last 'expanded=') -match 'True') -and (Last 'rested on the bar'))
Move-To $mid 100; Start-Sleep -Milliseconds 900
Check 'it stays open while the pointer is on it' ((Last 'expanded=') -match 'True')
Move-To 40 ($screen.Height - 120); Start-Sleep 2
Check 'and closes when the pointer leaves' ((Last 'expanded=') -match 'False')

# A near deadline comes up for a few seconds, and then leaves its glow on the bar.
$ctl = (Get-ChildItem src -Recurse -Filter notchctl.exe | Where-Object FullName -match 'bin.Release' | Select-Object -First 1).FullName
& $ctl deadline 'Report' --due 'in 20m'
for ($i = 0; $i -lt 8; $i++) { Start-Sleep 2; Picture "4-deadline-$i" }
$before = Clicks
Move-To $mid 8; Start-Sleep -Milliseconds 200; [Mouse]::Click(); Start-Sleep -Milliseconds 500; Move-To 40 ($screen.Height - 120)
Check 'clicks go through the glow too' ((Clicks) -eq $before + 1)

Stop-Process -Id $under.Id -Force
Start-Sleep 3
Move-To $mid 500
Check 'with the window gone it is back' ((Last 'aside=') -match 'False')
Picture '5-back'

$firefox = "$env:ProgramFiles\Mozilla Firefox\firefox.exe"
if (Test-Path $firefox) {
  $profile_ = (New-Item -ItemType Directory -Force "$env:TEMP\ffp").FullName
  'browser.aboutwelcome.enabled', 'browser.preonboarding.enabled' | ForEach-Object { "user_pref(`"$_`", false);" } | Set-Content "$profile_\user.js"
  'termsofuse.bypassNotification', 'datareporting.policy.dataSubmissionPolicyBypassNotification' | ForEach-Object { "user_pref(`"$_`", true);" } | Add-Content "$profile_\user.js"
  Start-Process $firefox -ArgumentList '-new-instance', '-profile', $profile_, 'about:license', 'about:support', 'about:about', 'about:mozilla'
  Start-Sleep 12
  (New-Object -ComObject WScript.Shell).SendKeys('% x')
  Start-Sleep 4
  Picture '6-firefox'
  Check 'it steps aside for Firefox' ((Last 'aside=') -match 'True')

  # The tab in the middle, right by the bar.
  Move-To $mid 10; Start-Sleep -Milliseconds 100; [Mouse]::Click(); Start-Sleep 2
  Picture '7-firefox-tab-clicked'
  Get-Process firefox -ErrorAction SilentlyContinue | Stop-Process -Force
}

Check 'the notch is still running' (-not $notch.HasExited)
Stop-Process -Id $notch.Id -Force -ErrorAction SilentlyContinue
Lines | Set-Content (Join-Path $Out 'hover.log')
if ($failed) { Lines | Select-Object -Last 60; throw "Failed: $($failed -join '; ')" }
