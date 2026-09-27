# Claude Code in WSL: a hook run by a Linux shell reaches the app on the Windows side.
#
# Wsl.cs writes the hooks into a distribution's ~/.claude/settings.json, calling viblyy.exe by
# its path as Linux sees it. This runs that command the way Claude Code in WSL would, with the
# hook's JSON on stdin, against `viblyy run` on the Windows side, and checks:
#   - the path Wsl.ToLinux writes is the one WSL itself gives (wslpath)
#   - every signal sent from Linux arrives, and what one costs
#   - a hook whose exe has gone still exits 0, so Claude Code shows no error after an uninstall
#
# Usage: pwsh tools/verify-wsl-signal.ps1 -Exe publish-app/viblyy.exe -Distro Ubuntu-24.04 [-Runs 10]
# Writes a Markdown table to $env:GITHUB_STEP_SUMMARY when that is set.

param(
    [Parameter(Mandatory)] [string] $Exe,
    [Parameter(Mandatory)] [string] $Distro,
    [int] $Runs = 10
)

$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path $Exe).Path

function To-Linux([string] $windowsPath) {
    # No shell in between: the path is one argument, backslashes and all.
    $out = & wsl.exe -d $Distro -e wslpath -u $windowsPath
    if ($LASTEXITCODE -ne 0) { throw "wslpath failed for $windowsPath" }
    "$out".Trim()
}

# A script goes through a file, not `sh -c`: quotes passed on wsl.exe's command line are
# re-parsed on the way in, and a hook's line is full of them.
$scriptFile = Join-Path $env:RUNNER_TEMP 'viblyy-wsl.sh'
[IO.File]::WriteAllText($scriptFile, "`n")
$scriptLinux = To-Linux $scriptFile
function In-Wsl([string] $script) {
    [IO.File]::WriteAllText($scriptFile, $script.Replace("`r`n", "`n") + "`n", [Text.UTF8Encoding]::new($false))
    $out = & wsl.exe -d $Distro -e sh $scriptLinux
    if ($LASTEXITCODE -ne 0) { throw "in WSL, exit $LASTEXITCODE`: $script`n$out" }
    $out
}

# The path, as WSL gives it and as Wsl.ToLinux writes it: the drive in lower case under /mnt/.
$linuxExe = To-Linux $Exe
$expected = '/mnt/' + $Exe.Substring(0, 1).ToLowerInvariant() + $Exe.Substring(2).Replace('\', '/')
if ($linuxExe -ne $expected) { throw "wslpath says $linuxExe, Wsl.ToLinux would write $expected" }
Write-Host "viblyy.exe from WSL: $linuxExe"

$sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$pipe = "viblyy-$sid"
function Pipe-Exists { [IO.Directory]::GetFiles('\\.\pipe\') -contains "\\.\pipe\$pipe" }

# The command exactly as ClaudeCodeHooks.Command writes it for WSL, fed the way a hook is.
$json = '{"session_id":"wsl-check","cwd":"/home/someone/app","transcript_path":"/home/someone/.claude/projects/-home-someone-app/wsl-check.jsonl","hook_event_name":"Stop"}'
$hook = "echo '$json' | `"$linuxExe`" signal turn-end --source claude-code --wsl `"$Distro`" || true"

$app = Start-Process -FilePath $Exe -ArgumentList 'run' -PassThru -NoNewWindow `
    -RedirectStandardOutput "$env:RUNNER_TEMP/viblyy-wsl.out" -RedirectStandardError "$env:RUNNER_TEMP/viblyy-wsl.err"
$ms = @()
try {
    $deadline = (Get-Date).AddSeconds(15)
    while (-not (Pipe-Exists)) {
        if ($app.HasExited) { throw "viblyy run exited with $($app.ExitCode) before it listened:`n$(Get-Content "$env:RUNNER_TEMP/viblyy-wsl.err" -Raw)" }
        if ((Get-Date) -gt $deadline) { throw 'viblyy run did not open its pipe within 15 s' }
        Start-Sleep -Milliseconds 100
    }
    foreach ($i in 1..$Runs) {
        $clock = [Diagnostics.Stopwatch]::StartNew()
        In-Wsl $hook | Out-Null
        $clock.Stop()
        $ms += $clock.Elapsed.TotalMilliseconds
    }
    Start-Sleep -Milliseconds 500
}
finally {
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
}

# One line per signal, with the session's start and the folder's name (LogFile.Line).
$received = @(Get-Content "$env:RUNNER_TEMP/viblyy-wsl.out" | Where-Object { $_ -match 'wsl-chec.*\bapp\b.*turn-end$' }).Count

# After an uninstall the hooks stay in WSL; `|| true` keeps Claude Code from showing an error.
In-Wsl "echo '$json' | `"/mnt/c/no/such/viblyy.exe`" signal turn-end --source claude-code --wsl `"$Distro`" || true" | Out-Null

$sorted = $ms | Sort-Object
$median = [Math]::Round($sorted[[int][Math]::Floor($sorted.Count / 2)])
$summary = "From WSL ($Distro): $received of $Runs signals arrived. Per hook, wsl.exe included: min $([Math]::Round($sorted[0])) ms, median $median ms, max $([Math]::Round($sorted[-1])) ms."
Write-Host $summary
if ($env:GITHUB_STEP_SUMMARY) {
    @('### Claude Code in WSL - a hook from Linux to the app', '', $summary,
      '', 'The time includes starting `wsl.exe` from PowerShell, which a hook inside WSL does not pay.') -join "`n" |
        Out-File -Append -Encoding utf8 $env:GITHUB_STEP_SUMMARY
}

if ($received -ne $Runs) {
    Get-Content "$env:RUNNER_TEMP/viblyy-wsl.out" | Write-Host
    throw "the app received $received of $Runs signals from WSL"
}
