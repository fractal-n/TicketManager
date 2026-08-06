# Fetches a fresh Development bearer token and copies it to the clipboard. Exit 0 means a token was
# minted; non-zero means the API did not answer, or there is no such seeded user.
#
#   scripts/token.ps1
#   scripts/token.ps1 -Email bob@ticketmanager.local
#   $t = scripts/token.ps1                            # only the token reaches the pipeline
#
# The raw token is the only thing written to the success stream. Everything else goes to the host, so
# assigning the result gives a usable token rather than a token plus three status lines.

[CmdletBinding()]
param(
    [string]$Email,
    [string]$BaseUrl = 'http://localhost:8080'
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_probe.ps1')

$token = Get-DevToken -BaseUrl $BaseUrl -Email $Email

if (-not $token) {
    Write-Host ('token: no token from {0}/api/v1/auth/dev-token' -f $BaseUrl)
    Write-Host 'Is the stack up, and is it running in Development? Try scripts/up.ps1.'
    if ($Email) {
        Write-Host ('There may also be no seeded user {0} - see docs/development-guide.md.' -f $Email)
    }
    exit 1
}

# Guarded rather than assumed: Set-Clipboard needs a host that can reach the clipboard, and a
# headless or remote session has none. A failure here is a warning, not an error - the token still
# reaches the success stream below, which is the load-bearing output.
if (Get-Command Set-Clipboard -ErrorAction SilentlyContinue) {
    try {
        Set-Clipboard -Value $token
        Write-Host 'token: copied to clipboard.'
    }
    catch {
        Write-Host 'token: could not reach the clipboard; the token is on stdout.'
    }
}
else {
    Write-Host 'token: Set-Clipboard is unavailable; the token is on stdout.'
}

Write-Output $token
