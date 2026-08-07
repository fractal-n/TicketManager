# Blocks `git commit` when the solution does not build.
#
# Build only, not tests: a build break means the commit is definitely broken, while
# running the full suite here would add latency to every commit and duplicate what the
# RPIV Validate phase already requires. Exit 2 blocks the tool call.

$ErrorActionPreference = 'Continue'

# A hook `matcher` filters on TOOL NAME, not on the command, so this fires on every
# shell call and has to filter itself. `Bash(git commit*)` in settings.json looks like
# it would work and silently matches nothing.
#
# That matcher stays `Bash|PowerShell` even though only Bash exists in this harness. An
# over-broad matcher costs one no-op invocation; one that misses a shell lets a broken
# build through without a word. This gate has already been silently dead once - it is
# the wrong place to trade a safe failure for a tidy one.
try {
    $payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $command = $payload.tool_input.command
}
catch {
    exit 0  # unrecognised payload shape - do not block on a guess
}

if ($command -notmatch '(^|\s|;|&&|\|)git\s+commit(\s|$)') { exit 0 }

$solution = Get-ChildItem -Path . -Filter '*.sln' -File | Select-Object -First 1

if (-not $solution) {
    # Docs-only phase: no solution exists yet. Nothing to verify.
    exit 0
}

# ASCII only in anything this script prints. Windows PowerShell 5.1 writes console output in the
# OEM codepage, so an em-dash or ellipsis arrives as mojibake - and this output exists to be read.
Write-Host "pre-commit: building $($solution.Name)..."
$output = dotnet build $solution.FullName --nologo --verbosity quiet 2>&1
$exitCode = $LASTEXITCODE

if ($exitCode -ne 0) {
    # Exit 2 blocks the tool call, and on a block only STDERR reaches the caller. Written to stdout,
    # the one thing this hook exists to report - which file broke the build - is discarded, leaving
    # a bare "hook error" with no way to act on it.
    [Console]::Error.WriteLine('pre-commit: BUILD FAILED - commit blocked.')
    [Console]::Error.WriteLine(($output | Select-Object -Last 40 | Out-String))
    exit 2
}

Write-Host 'pre-commit: build clean.'

# The SPA has its own compiler, and dotnet build is blind to it - after TM-009 a broken .tsx is
# exactly the "definitely broken" this gate exists to stop.
if (-not (Test-Path 'ui/package.json')) {
    exit 0
}

# Says so rather than skipping quietly. Root `npm install` does not reach ui/ - there are no npm
# workspaces here - so on a fresh clone this gate is off, and silence would read as a pass.
if (-not (Test-Path 'ui/node_modules')) {
    Write-Host 'pre-commit: ui types NOT checked - ui/node_modules is missing. Run npm --prefix ui install.'
    exit 0
}

# tsc --noEmit, not the Vite build. A type error is the failure worth blocking on and costs a few
# seconds; a bundling failure is caught by `docker compose build`, and paying for it on every commit
# is the latency this gate's own header says it is avoiding. Playwright is not run here either - a
# commit gate must not require Docker.
Write-Host 'pre-commit: typechecking ui...'
$uiOutput = npm --prefix ui run typecheck 2>&1
$uiExitCode = $LASTEXITCODE

if ($uiExitCode -ne 0) {
    [Console]::Error.WriteLine('pre-commit: UI TYPECHECK FAILED - commit blocked.')
    [Console]::Error.WriteLine(($uiOutput | Select-Object -Last 40 | Out-String))
    exit 2
}

Write-Host 'pre-commit: ui types clean.'
exit 0
