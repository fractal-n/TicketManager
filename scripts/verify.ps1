# Smokes the running API and prints one line per probe: method, path, status, elapsed. Paste the
# output verbatim into validation.md - it is the only proof the Postgres queries work, because no
# test touches the database.
#
# No token is ever printed. This output goes straight into an artifact, and docs/ops-runbook.md is
# explicit that a token must not.

[CmdletBinding()]
param(
    [string[]]$Paths,
    [string]$BaseUrl = 'http://localhost:8080'
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_probe.ps1')

# One token for the whole run, fetched the way scripts/token.ps1 does. A failure here is not fatal:
# the authenticated probes then report 0 and the run goes red, which is the correct signal, rather
# than the script dying before it has printed anything.
$token = Get-DevToken -BaseUrl $BaseUrl

$loginBody = '{"email":"alice@ticketmanager.local","password":"Password123!"}'

# Well-formed JSON that omits a field. System.Text.Json binds the absent property as null, which
# reached Trim() and Pbkdf2() and answered 500 until AuthService started guarding it. Probed here
# and not only in the suite, because the 500 was invisible to every test that sent a complete body.
$incompleteLoginBody = '{"email":"alice@ticketmanager.local"}'

# Expected status belongs to the probe rather than being assumed 200, which is what lets the
# unauthenticated 401 below be an assertion instead of a failure.
$probes = @(
    [pscustomobject]@{ Method = 'GET'; Path = '/alive'; Expect = 200; Auth = $false; Body = $null }
    [pscustomobject]@{ Method = 'GET'; Path = '/health'; Expect = 200; Auth = $false; Body = $null }
    [pscustomobject]@{ Method = 'GET'; Path = '/openapi/v1.json'; Expect = 200; Auth = $false; Body = $null }
    # The unit's exit criterion: an absent token is refused, the same request with one is not.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/users'; Expect = 401; Auth = $false; Body = $null }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/no-such-route'; Expect = 404; Auth = $false; Body = $null }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/auth/login'; Expect = 200; Auth = $false; Body = $loginBody }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/auth/login'; Label = '/api/v1/auth/login (no password)'; Expect = 401; Auth = $false; Body = $incompleteLoginBody }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/auth/dev-token'; Expect = 200; Auth = $false; Body = $null }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/auth/me'; Expect = 200; Auth = $true; Body = $null }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/users'; Expect = 200; Auth = $true; Body = $null }
)

if ($Paths) {
    # -Paths takes "<METHOD> <path>" strings - the form documented in
    # .claude/skills/run-and-verify/SKILL.md. A bare path with no method is read as GET, every
    # override expects 200, and all of them are sent with the token; a probe wanting a 401 or a 409
    # belongs in the table above.
    $probes = foreach ($entry in $Paths) {
        $parts = $entry.Trim() -split '\s+', 2

        if ($parts.Count -eq 2) {
            [pscustomobject]@{
                Method = $parts[0].ToUpperInvariant()
                Path   = $parts[1]
                Expect = 200
                Auth   = $true
                Body   = $null
            }
        }
        else {
            [pscustomobject]@{
                Method = 'GET'
                Path   = $parts[0]
                Expect = 200
                Auth   = $true
                Body   = $null
            }
        }
    }
}

if (-not $token) {
    Write-Host 'verify: no dev token - authenticated probes below will fail. Is the stack up?'
    Write-Host ''
}

$failed = 0

foreach ($probe in $probes) {
    $arguments = @{
        Method = $probe.Method
        Url    = $BaseUrl + $probe.Path
    }

    if ($probe.Auth -and $token) {
        $arguments['BearerToken'] = $token
    }

    if ($probe.Body) {
        $arguments['Body'] = $probe.Body
    }

    $result = Invoke-HttpProbe @arguments

    $verdict = 'ok'
    if ($result.Status -ne $probe.Expect) {
        $verdict = 'FAIL expected {0}' -f $probe.Expect
        $failed++
    }

    # Label, not Path, so two probes of one route can be told apart in the output. Path stays clean
    # because it is concatenated into the URL.
    $label = $probe.Path
    if ($probe.Label) {
        $label = $probe.Label
    }

    Write-Host (
        '{0,-6} {1,-38} {2,3}  {3,5} ms  {4}' -f
            $probe.Method, $label, $result.Status, $result.ElapsedMs, $verdict
    )
}

if ($failed -gt 0) {
    Write-Host ''
    Write-Host ('verify: {0} of {1} probes failed.' -f $failed, @($probes).Count)
    exit 1
}
