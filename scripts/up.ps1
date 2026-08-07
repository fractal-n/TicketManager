# Brings the stack up and waits for health. Exit 0 means every container is healthy and the
# dashboard answers; non-zero means it is not, with the api log tail already printed.

[CmdletBinding()]
param(
    [switch]$Rebuild
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_probe.ps1')

Push-Location (Split-Path -Parent $PSScriptRoot)

try {
    $composeArgs = @('compose', 'up', '--detach', '--wait', '--wait-timeout', '180')
    if ($Rebuild) {
        $composeArgs += '--build'
    }

    & docker @composeArgs

    if ($LASTEXITCODE -ne 0) {
        Write-Host ''
        Write-Host 'up: the stack did not reach a healthy state.'
        & docker compose ps
        Write-Host ''
        # The last startup line names the stage that failed. Read it before anything else.
        & docker compose logs api --tail 50
        exit 1
    }

    & docker compose ps

    # --wait only proves `running` for a service with no healthcheck, and the Aspire dashboard image
    # ships without a shell to run one with, so its port is probed from the host instead.
    $dashboard = Invoke-HttpProbe -Method GET -Url 'http://localhost:18888'

    if ($dashboard.Status -eq 0) {
        Write-Host ''
        Write-Host 'up: dashboard container is running but nothing answers on 18888.'
        exit 1
    }

    Write-Host ''
    # First, because it is the one a person opens. Same port as the API: the api container serves the
    # built SPA from wwwroot, which is why no CORS policy exists anywhere.
    Write-Host 'TicketManager UI    http://localhost:8080/'
    Write-Host 'Scalar API browser  http://localhost:8080/scalar'
    Write-Host 'Health              http://localhost:8080/health'
    Write-Host 'Liveness            http://localhost:8080/alive'
    Write-Host ('Aspire dashboard    http://localhost:18888   (HTTP {0})' -f $dashboard.Status)

    # The dev token this script's contract in docs/development-guide.md promises. Scalar is already
    # pre-populated with the same token, so this is for curl and for pasting elsewhere. Strip this
    # line from anything copied into an artifact.
    Write-Host ''
    $token = Get-DevToken -BaseUrl 'http://localhost:8080'

    if ($token) {
        Write-Host ('Dev bearer token    {0}' -f $token)
        Write-Host 'Fresh one any time  scripts/token.ps1   (add -Email to switch user)'
    }
    else {
        Write-Host 'Dev bearer token    unavailable - /api/v1/auth/dev-token did not answer.'
    }
}
finally {
    Pop-Location
}
