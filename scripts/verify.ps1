# Smokes the running API and prints one line per probe: method, path, status, elapsed. Paste the
# output verbatim into validation.md - it is the only proof the Postgres queries work, because no
# test touches the database.

[CmdletBinding()]
param(
    [string[]]$Paths,
    [string]$BaseUrl = 'http://localhost:8080'
)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_probe.ps1')

# Expected status belongs to the probe rather than being assumed 200, so a later unit can assert the
# 401 on an unauthenticated request or the 409 on an illegal transition without changing this shape.
$probes = @(
    [pscustomobject]@{ Method = 'GET'; Path = '/alive'; Expect = 200 }
    [pscustomobject]@{ Method = 'GET'; Path = '/health'; Expect = 200 }
    [pscustomobject]@{ Method = 'GET'; Path = '/openapi/v1.json'; Expect = 200 }
)

if ($Paths) {
    # -Paths takes "<METHOD> <path>" strings - the form documented in
    # .claude/skills/run-and-verify/SKILL.md. A bare path with no method is read as GET, and every
    # override expects 200; a probe wanting a 401 or a 409 belongs in the table above.
    $probes = foreach ($entry in $Paths) {
        $parts = $entry.Trim() -split '\s+', 2

        if ($parts.Count -eq 2) {
            [pscustomobject]@{
                Method = $parts[0].ToUpperInvariant()
                Path   = $parts[1]
                Expect = 200
            }
        }
        else {
            [pscustomobject]@{ Method = 'GET'; Path = $parts[0]; Expect = 200 }
        }
    }
}

$failed = 0

foreach ($probe in $probes) {
    $result = Invoke-HttpProbe -Method $probe.Method -Url ($BaseUrl + $probe.Path)

    $verdict = 'ok'
    if ($result.Status -ne $probe.Expect) {
        $verdict = 'FAIL expected {0}' -f $probe.Expect
        $failed++
    }

    Write-Host (
        '{0,-6} {1,-34} {2,3}  {3,5} ms  {4}' -f
            $probe.Method, $probe.Path, $result.Status, $result.ElapsedMs, $verdict
    )
}

if ($failed -gt 0) {
    Write-Host ''
    Write-Host ('verify: {0} of {1} probes failed.' -f $failed, @($probes).Count)
    exit 1
}
