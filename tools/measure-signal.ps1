# What a Claude Code hook costs: the wall time of one `viblyy signal`, start to exit.
#
# The client starts once per prompt, once per answer, and - through PostToolUse - once per
# tool call. The plan's target is under 150 ms. If the published exe misses it, the client
# becomes its own small executable (NativeAOT), and this is the number that decides.
#
# Three cases, each timed the way a hook calls it, with the hook's JSON on stdin:
#   delivered  - the app is running and reads the line
#   closed     - the app is not running; the client gives up after its connect timeout
#   first      - the very first start after publishing, before the file is in any cache
#
# Usage: pwsh tools/measure-signal.ps1 -Exe publish-app/viblyy.exe [-Runs 20]
# Writes a Markdown table to $env:GITHUB_STEP_SUMMARY when that is set.

param(
    [Parameter(Mandatory)] [string] $Exe,
    [int] $Runs = 20
)

$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path
$hookJson = '{"session_id":"measure","cwd":"C:\\work\\flow","hook_event_name":"Stop"}'

function Time-Signal {
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $hookJson | & $Exe signal turn-end --source measure | Out-Null
    $clock.Stop()
    if ($LASTEXITCODE -ne 0) { throw "viblyy signal exited $LASTEXITCODE" }
    $clock.Elapsed.TotalMilliseconds
}

function Summary([string] $name, [double[]] $ms) {
    $sorted = $ms | Sort-Object
    $median = $sorted[[int][Math]::Floor($sorted.Count / 2)]
    [pscustomobject]@{
        Case   = $name
        Runs   = $sorted.Count
        Min    = [Math]::Round($sorted[0])
        Median = [Math]::Round($median)
        Max    = [Math]::Round($sorted[-1])
    }
}

$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$pipe = "viblyy-$sid"
function Pipe-Exists { [IO.Directory]::GetFiles('\\.\pipe\') -contains "\\.\pipe\$pipe" }

# First, while nothing listens: the very first start is the coldest there will be.
$first = Time-Signal
$closed = 1..$Runs | ForEach-Object { Time-Signal }

$app = Start-Process -FilePath $Exe -ArgumentList 'run' -PassThru -NoNewWindow `
    -RedirectStandardOutput "$env:RUNNER_TEMP/viblyy-run.out" -RedirectStandardError "$env:RUNNER_TEMP/viblyy-run.err"
try {
    $deadline = (Get-Date).AddSeconds(15)
    while (-not (Pipe-Exists)) {
        if ($app.HasExited) { throw "viblyy run exited with $($app.ExitCode) before it listened:`n$(Get-Content "$env:RUNNER_TEMP/viblyy-run.err" -Raw)" }
        if ((Get-Date) -gt $deadline) { throw 'viblyy run did not open its pipe within 15 s' }
        Start-Sleep -Milliseconds 100
    }
    $delivered = 1..$Runs | ForEach-Object { Time-Signal }
}
finally {
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
}

# The app printed one line per signal it received. Fewer than sent means the timing above
# measured something other than a delivery.
$received = @(Get-Content "$env:RUNNER_TEMP/viblyy-run.out" | Where-Object { $_ -match 'turn-end$' }).Count

$table = @(
    Summary 'delivered (app running)' $delivered
    Summary 'closed (app not running)' $closed
    Summary 'first start, app not running' @($first)
)
$table | Format-Table -AutoSize | Out-String | Write-Host
Write-Host "Lines the app received: $received of $Runs"

if ($env:GITHUB_STEP_SUMMARY) {
    $md = @('### `viblyy signal` - wall time per call, ms', '', '| Case | Runs | Min | Median | Max |', '|---|---|---|---|---|')
    $md += $table | ForEach-Object { "| $($_.Case) | $($_.Runs) | $($_.Min) | $($_.Median) | $($_.Max) |" }
    $md += '', "The app received $received of $Runs delivered signals. Target from docs/desktop.md: under 150 ms."
    $md -join "`n" | Out-File -Append -Encoding utf8 $env:GITHUB_STEP_SUMMARY
}

if ($received -ne $Runs) { throw "the app received $received of $Runs signals" }
