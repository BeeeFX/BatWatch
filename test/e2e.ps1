# Installs the real MSI on this PC, links it to a relay that runs here, updates it and removes it.
# Only for a throwaway machine: GitHub runs it for each push.
if (-not $env:CI) { throw 'This test installs and removes BatWatch. Run it on a throwaway machine, with CI=1.' }
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot; $temp = $env:RUNNER_TEMP; $relay = 'http://127.0.0.1:8799'
$exe = "$env:ProgramFiles\BatWatch\BatWatch.exe"; $data = "$env:ProgramData\BatWatch"
$shortcut = "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\BatWatch.lnk"
$run = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$script:failed = 0
function Check($what, [bool]$ok) { if ($ok) { "  ok    $what" } else { "  FAIL  $what"; $script:failed++ } }
function Wait-For([scriptblock]$test, $seconds = 40) { for ($i = 0; $i -lt $seconds; $i++) { try { if (& $test) { return $true } } catch { }; Start-Sleep 1 }; $false }
function Build($version) {
  dotnet build "$root/agent" -c Release -o "$temp/$version" --nologo -v q --no-incremental "-p:Version=$version" | Out-Host
  dotnet build "$root/installer" -c Release -o "$temp/msi$version" --nologo -v q --no-incremental "-p:AppVersion=$version" "-p:AppExe=$temp\$version\BatWatch.exe" | Out-Host
  if ($LASTEXITCODE) { throw "build of $version" }
  "$temp\msi$version\BatWatch-Setup.msi"
}
function Msi($how, $file) { (Start-Process msiexec "$how `"$file`" /qn /norestart /l*v `"$temp\msi$(Get-Random).log`"" -Wait -PassThru).ExitCode }
function Service { Get-Service BatWatch -ErrorAction SilentlyContinue }

'Defender'
Set-MpPreference -DisableRealtimeMonitoring $false -DisableBehaviorMonitoring $false -DisableIOAVProtection $false -MAPSReporting Advanced -ErrorAction Continue
Get-MpPreference | ForEach-Object { $_.ExclusionPath } | Where-Object { $_ } | ForEach-Object { Remove-MpPreference -ExclusionPath $_ }
Start-Sleep 5
$mp = Get-MpComputerStatus; "  real time: $($mp.RealTimeProtectionEnabled), behavior: $($mp.BehaviorMonitorEnabled), signatures: $($mp.AntivirusSignatureVersion)"

'Relay'
npm install -g wrangler@4 --silent 2>&1 | Out-Null
Start-Process cmd "/c cd /d `"$root\relay`" && wrangler dev --port 8799 > `"$temp\relay.log`" 2>&1" -WindowStyle Hidden
Check 'relay answers' (Wait-For { (Invoke-WebRequest $relay).StatusCode -eq 200 } 90)

'Install'
$first = Build '1.4.0'; $second = Build '1.4.1'
Check 'MSI installs' ((Msi '/i' $first) -eq 0)
Check 'service runs, not linked yet' (Wait-For { (Service).Status -eq 'Running' } 20)
Check 'service starts with Windows' ((Service).StartType -eq 'Automatic')
Check 'service has few rights' ((Get-CimInstance Win32_Service -Filter "Name='BatWatch'").StartName -like '*LocalService')
Check 'Start menu shortcut' (Test-Path $shortcut)
Check 'icon at logon' ((Get-ItemProperty $run).BatWatch -like '*BatWatch.exe" logon')

'Link'
$code = (& $exe claim $relay | Out-String).Trim()
Check 'new relay gives its code' ($code -like "$relay/#*")
& $exe pair 'CI' $code | Out-Host
$codes = Get-Content "$data\codes.json" -Raw | ConvertFrom-Json
$view = $codes.View
function Pc { @((Invoke-RestMethod $view).pcs)[0] }
Check 'PC is on, with its stats' (Wait-For { $p = Pc; $p.name -eq 'CI' -and $p.state -eq 'on' -and $null -ne $p.cpu -and $p.ram -gt 0 -and $p.disks.Count -gt 0 })
Pc | ConvertTo-Json -Compress -Depth 4 | Out-Host
$users = (Get-Acl "$data\config.json").Access | Where-Object { $_.IdentityReference -match 'Users|Everyone' }
Check 'key is hidden from other users' ($null -eq $users)

'Settings'
$config = Get-Content "$data\config.json" -Raw | ConvertFrom-Json
$config.SendCpu = $false; $config.SendDisks = $false; $config.WithWindows = $false
[IO.File]::WriteAllText("$data\config.json", ($config | ConvertTo-Json -Compress))
& $exe keep-choices | Out-Host; Restart-Service BatWatch
Check 'hidden stats are not sent' (Wait-For { $p = Pc; $null -eq $p.cpu -and $p.disks.Count -eq 0 -and $p.ram -gt 0 })
Check 'no start with Windows' ((Service).StartType -eq 'Manual')

'Window and icon'
$window = Start-Process $exe setup -PassThru; Start-Sleep 6
Check 'settings window stays open' (-not $window.HasExited); if (-not $window.HasExited) { $window.Kill() }
$tray = Start-Process $exe tray -PassThru; Start-Sleep 6
Check 'icon runs' (-not $tray.HasExited)

'Update'
Check 'newer MSI installs over it, with the icon open' ((Msi '/i' $second) -eq 0)
Check 'new version in place' ((Get-Item $exe).VersionInfo.FileVersion -like '1.4.1*')
Check 'service runs again' (Wait-For { (Service).Status -eq 'Running' } 20)
Check 'choice against Windows start is kept' ((Service).StartType -eq 'Manual')
Check 'still linked, new reports come in' (Wait-For { $s = Get-Content "$data\status.json" -Raw | ConvertFrom-Json; $s.version -eq '1.4.1' -and $s.ok })
Check 'old MSI is refused' ((Msi '/i' $first) -ne 0)

'Remove'
Check 'MSI uninstalls' ((Msi '/x' $second) -eq 0)
Check 'service is gone' ($null -eq (Service))
Check 'program is gone' (-not (Test-Path $exe))
Check 'settings are gone' (-not (Test-Path $data))
Check 'shortcut is gone' (-not (Test-Path $shortcut))
Check 'PC left the widget' (@((Invoke-RestMethod $view).pcs).Count -eq 0)

'Take over PowerTracker'
$old = "$env:ProgramFiles\PowerTracker"; $oldData = "$env:ProgramData\PowerTracker"
Check 'MSI installs again' ((Msi '/i' $first) -eq 0)
New-Item -ItemType Directory $old, $oldData | Out-Null; Copy-Item $exe "$old\PowerTracker.exe"
$key = (Invoke-RestMethod "$relay/v1/enroll" -Method Post -Headers @{ Authorization = "Bearer $($code -replace '^.*#')" } -Body '{"name":"Old"}').key
[IO.File]::WriteAllText("$oldData\config.json", (@{ Relay = $relay; Key = $key; Name = 'Old' } | ConvertTo-Json -Compress))
New-Service PowerTracker "`"$old\PowerTracker.exe`" service" -StartupType Automatic | Out-Null; Start-Service PowerTracker
Register-ScheduledTask 'PowerTracker Update' -Action (New-ScheduledTaskAction "$old\PowerTracker.exe" 'update') -User SYSTEM | Out-Null
Set-ItemProperty $run PowerTracker "$old\PowerTracker.exe"
$icon = Start-Process "$old\PowerTracker.exe" tray -PassThru; Start-Sleep 4
Check 'old icon is open' (-not $icon.HasExited)
& $exe pair 'Old, renamed' | Out-Host
Check 'same PC, new name, no double' (Wait-For { $all = @((Invoke-RestMethod $view).pcs); $all.Count -eq 1 -and $all[0].name -eq 'Old, renamed' -and $all[0].state -eq 'on' })
Check 'old service is gone' (Wait-For { $null -eq (Get-Service PowerTracker -ErrorAction SilentlyContinue) } 15)
Check 'old task is gone' ($null -eq (Get-ScheduledTask 'PowerTracker Update' -ErrorAction SilentlyContinue))
Check 'old start entry is gone' ($null -eq (Get-ItemProperty $run).PowerTracker)
Check 'old icon is closed' ($icon.WaitForExit(5000))
Check 'old folders are gone' (-not (Test-Path $old) -and -not (Test-Path $oldData))
# PowerTracker installed again beside BatWatch: its own service, its own key, its icon open. The next update clears it.
New-Item -ItemType Directory $old, $oldData | Out-Null; Copy-Item $exe "$old\PowerTracker.exe"
$key = (Invoke-RestMethod "$relay/v1/enroll" -Method Post -Headers @{ Authorization = "Bearer $($code -replace '^.*#')" } -Body '{"name":"Twin"}').key
Invoke-RestMethod "$relay/v1/report" -Method Post -Headers @{ Authorization = "Bearer $key" } -Body '{"name":"Twin","onForSec":60}' | Out-Null
[IO.File]::WriteAllText("$oldData\config.json", (@{ Relay = $relay; Key = $key; Name = 'Twin' } | ConvertTo-Json -Compress))
New-Service PowerTracker "`"$old\PowerTracker.exe`" service" -StartupType Automatic | Out-Null; Start-Service PowerTracker
Check 'this PC shows twice' (@((Invoke-RestMethod $view).pcs).Count -eq 2)
$icon = Start-Process "$old\PowerTracker.exe" tray -PassThru; Start-Sleep 4
Check 'update over a leftover' ((Msi '/i' $second) -eq 0)
Check 'leftover icon and folders are gone' ($icon.WaitForExit(5000) -and -not (Test-Path $old) -and -not (Test-Path $oldData))
Check 'leftover service is gone' (Wait-For { $null -eq (Get-Service PowerTracker -ErrorAction SilentlyContinue) } 15)
Check 'still the same PC' (Wait-For { $all = @((Invoke-RestMethod $view).pcs); $all.Count -eq 1 -and $all[0].name -eq 'Old, renamed' -and $all[0].state -eq 'on' })
Check 'MSI uninstalls again' ((Msi '/x' $second) -eq 0)

'Defender, after all that'
Start-Sleep 20
$found = @(Get-MpThreatDetection -ErrorAction SilentlyContinue)
$found | ForEach-Object { "  $($_.ThreatID) $($_.Resources -join ' | ')" }
Check 'nothing detected' ($found.Count -eq 0)
if ($script:failed) { throw "$script:failed checks failed" }
'All good.'
