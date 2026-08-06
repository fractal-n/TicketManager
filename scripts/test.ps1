# Runs the whole suite on the host. No Docker, no database - see docs/testing-guide.md.
# dotnet's own "Passed! - Failed: 0, Passed: n" line per project is the count summary, so nothing
# here suppresses or reformats output.

[CmdletBinding()]
param(
    [string]$Filter,
    [switch]$Coverage
)

$ErrorActionPreference = 'Stop'

Push-Location (Split-Path -Parent $PSScriptRoot)

try {
    $testArgs = @('test', 'TicketManager.sln', '--nologo')

    if ($Filter) {
        $testArgs += @('--filter', $Filter)
    }

    if ($Coverage) {
        $testArgs += '--collect:XPlat Code Coverage'
    }

    & dotnet @testArgs
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
