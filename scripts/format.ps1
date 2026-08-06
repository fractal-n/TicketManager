# CSharpier over C#, Prettier over web assets. -Check reports without writing, which is what a
# pipeline or a pre-commit sanity pass wants.

[CmdletBinding()]
param(
    [switch]$Check
)

$ErrorActionPreference = 'Stop'

Push-Location (Split-Path -Parent $PSScriptRoot)

try {
    $csharpierCommand = 'format'
    $prettierFlag = '--write'

    if ($Check) {
        $csharpierCommand = 'check'
        $prettierFlag = '--check'
    }

    & dotnet csharpier $csharpierCommand .
    $csharpierExit = $LASTEXITCODE

    & npx --no-install prettier $prettierFlag .
    $prettierExit = $LASTEXITCODE

    # Both run before either can fail the script: one tool's complaint must not hide the other's, or
    # -Check turns into two round trips to find two problems.
    if ($csharpierExit -ne 0 -or $prettierExit -ne 0) {
        exit 1
    }
}
finally {
    Pop-Location
}
