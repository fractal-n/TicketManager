# Drives the SPA in a real browser, one line per step. Pasted verbatim into validation.md, beside
# verify.ps1's output - together they are the two halves of one journey.
#
# Separate from test.ps1 and from verify.ps1 on purpose. test.ps1 is Docker-free and finishes in
# milliseconds; this needs the stack up, Node, and a browser binary, and folding it in would make the
# cheapest gate in the loop fail for three reasons unrelated to the code under test. verify.ps1 is one
# uniform line per HTTP probe and is the only proof the Postgres queries work; a missing browser must
# not be able to fail it.

[CmdletBinding()]
param(
    [string]$Grep,
    [switch]$Headed,
    [string]$BaseUrl = 'http://localhost:8080'
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_probe.ps1')

Push-Location (Split-Path -Parent $PSScriptRoot)

try {
    if (-not (Test-Path 'node_modules/.bin/playwright')) {
        Write-Host 'e2e: @playwright/test is not installed. Run npm install first.'
        exit 1
    }

    # Named rather than left to fail inside the browser: a spec timing out against nothing is a far
    # worse diagnostic than one line saying the stack is down.
    $health = Invoke-HttpProbe -Method GET -Url ($BaseUrl + '/health')

    if ($health.Status -ne 200) {
        Write-Host ('e2e: nothing healthy answered {0}/health (status {1}). Run scripts/up.ps1 first.' -f $BaseUrl, $health.Status)
        exit 1
    }

    $env:TM_BASE_URL = $BaseUrl

    $playwrightArgs = @('--no-install', 'playwright', 'test')

    if ($Grep) {
        $playwrightArgs += @('--grep', $Grep)
    }

    if ($Headed) {
        $playwrightArgs += '--headed'
    }

    & npx @playwrightArgs

    exit $LASTEXITCODE
}
finally {
    Remove-Item Env:\TM_BASE_URL -ErrorAction SilentlyContinue
    Pop-Location
}
