# Blocks `git commit` when the solution does not build.
#
# Build only, not tests: a build break means the commit is definitely broken, while
# running the full suite here would add latency to every commit and duplicate what the
# RPIV Validate phase already requires. Exit 2 blocks the tool call.

$ErrorActionPreference = 'Continue'

# A hook `matcher` filters on TOOL NAME, not on the command, so this fires on every
# shell call and has to filter itself. `Bash(git commit*)` in settings.json looks like
# it would work and silently matches nothing.
try {
    $payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
    $command = $payload.tool_input.command
}
catch {
    exit 0  # unrecognised payload shape — do not block on a guess
}

if ($command -notmatch '(^|\s|;|&&|\|)git\s+commit(\s|$)') { exit 0 }

$solution = Get-ChildItem -Path . -Filter '*.sln' -File | Select-Object -First 1

if (-not $solution) {
    # Docs-only phase: no solution exists yet. Nothing to verify.
    exit 0
}

Write-Host "pre-commit: building $($solution.Name)…"
$output = dotnet build $solution.FullName --nologo --verbosity quiet 2>&1
$exitCode = $LASTEXITCODE

if ($exitCode -ne 0) {
    Write-Host 'pre-commit: BUILD FAILED — commit blocked.'
    Write-Host ($output | Select-Object -Last 40 | Out-String)
    exit 2
}

Write-Host 'pre-commit: build clean.'
exit 0
