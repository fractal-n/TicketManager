# Reports whether the stack is up at session start, so a session knows before it guesses.
# Purely informational — always exits 0.

$ErrorActionPreference = 'SilentlyContinue'

if (-not (Test-Path 'docker-compose.yml')) {
    Write-Host 'TicketManager: docs-only phase — no compose file yet.'
    exit 0
}

$running = docker compose ps --services --filter status=running 2>$null

if (-not $running) {
    Write-Host 'TicketManager: stack is DOWN. Run scripts/up.ps1 before anything that needs the API.'
    exit 0
}

Write-Host "TicketManager: running services — $($running -join ', ')"

# Surface an unhealthy container immediately; discovering it mid-task wastes a cycle.
$unhealthy = docker compose ps --format json 2>$null |
    ForEach-Object { $_ | ConvertFrom-Json } |
    Where-Object { $_.Health -and $_.Health -ne 'healthy' }

if ($unhealthy) {
    Write-Host "TicketManager: UNHEALTHY — $($unhealthy.Service -join ', '). See docs/ops-runbook.md."
}

exit 0
