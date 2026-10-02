# Registers tools/canary-providers.mjs as a daily task for the signed-in user.
#
#   powershell -File tools\canary-schedule.ps1              daily at 09:00
#   powershell -File tools\canary-schedule.ps1 -At 13:30
#   powershell -File tools\canary-schedule.ps1 -Remove
#
# Interactive logon only, on purpose: the check drives a Chrome window, and a task that
# runs "whether the user is logged on or not" has no desktop to put it on. That also
# keeps it a per-user task, which needs no admin rights.
#
# StartWhenAvailable is the half that matters on a laptop. Without it a machine that was
# asleep at nine skips the day, and a canary that skips days is the one that misses the
# rebuild.
#
# The task runs node directly rather than through a wrapper script, so there is no
# execution policy between the scheduler and the check. `--notify` makes the check open
# its own summary when the run is not green; a green run opens nothing.

param(
  [string]$At = '09:00',
  [switch]$Remove
)

$name = 'Viblyy canary'

if ($Remove) {
  Unregister-ScheduledTask -TaskName $name -Confirm:$false
  Write-Output "Removed the task '$name'."
  return
}

# Resolved now and written into the task: the scheduler does not always have the PATH a
# terminal has, and "node is not recognized" at nine in the morning is read by nobody.
$node = (Get-Command node -ErrorAction Stop).Source
$script = Join-Path $PSScriptRoot 'canary-providers.mjs'
$root = Split-Path -Parent $PSScriptRoot

$action = New-ScheduledTaskAction -Execute $node -Argument "`"$script`" --notify" -WorkingDirectory $root
$trigger = New-ScheduledTaskTrigger -Daily -At $At
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries `
  -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 30)
$principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited

Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -Settings $settings `
  -Principal $principal -Force | Out-Null

Write-Output "Registered '$name', daily at $At. It runs: $node `"$script`" --notify"
# ASCII only in this file. Windows PowerShell 5.1 reads a script without a byte order mark
# in the system code page, where the last byte of a UTF-8 dash is a closing quote: the
# line below ended its own string and the script did not parse (2026-10-02).
Write-Output "Reports land in captures\canary\ and latest.txt is the last run."
