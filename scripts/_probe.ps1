# Shared HTTP mechanics for up.ps1, verify.ps1 and token.ps1. Dot-sourced, not run: it defines
# functions and does nothing on its own. The leading underscore marks it as not being one of the
# commands in docs/development-guide.md.
#
# Invoke-HttpProbe and Get-DevToken are used by all three callers. The two below them are verify.ps1's
# alone, and live here rather than there because they are HTTP plumbing built on the same HttpClient
# pattern - verify.ps1 stays a description of what is probed rather than how.

if (-not ('System.Net.Http.HttpClient' -as [type])) {
    # PowerShell 5.1 runs on .NET Framework, which does not load System.Net.Http by default. On 7.x
    # the type is already present and this branch never runs.
    Add-Type -AssemblyName System.Net.Http
}

function Invoke-HttpProbe {
    param(
        [Parameter(Mandatory = $true)][string]$Method,
        [Parameter(Mandatory = $true)][string]$Url,
        [string]$BearerToken,
        [string]$Body,
        [string]$ContentType = 'application/json',
        [switch]$ReadBody,
        [int]$TimeoutSeconds = 10
    )

    $client = New-Object System.Net.Http.HttpClient
    $client.Timeout = [TimeSpan]::FromSeconds($TimeoutSeconds)

    $httpMethod = New-Object System.Net.Http.HttpMethod($Method)
    $request = New-Object System.Net.Http.HttpRequestMessage($httpMethod, $Url)

    if ($BearerToken) {
        $request.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $BearerToken)
    }

    if ($PSBoundParameters.ContainsKey('Body')) {
        $request.Content = New-Object System.Net.Http.StringContent($Body, [System.Text.Encoding]::UTF8, $ContentType)
    }

    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $status = 0
    $content = $null

    try {
        # HttpClient rather than Invoke-WebRequest: 5.1's cmdlet throws on every non-2xx and has no
        # -SkipHttpErrorCheck, so an expected 401 or 409 would have to be read back off an exception.
        # The .GetAwaiter().GetResult() that docs/coding-standards.md bans is a rule about blocking a
        # request thread - a script has neither one of those nor an await to use on 5.1.
        $response = $client.SendAsync($request).GetAwaiter().GetResult()
        $status = [int]$response.StatusCode

        if ($ReadBody) {
            $content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        }

        $response.Dispose()
    }
    catch {
        # Connection refused, DNS failure, or timeout. 0 is not a status any server can return, so
        # callers can treat it as "did not answer" without ambiguity.
        $status = 0
    }
    finally {
        $stopwatch.Stop()
        if ($request.Content) {
            $request.Content.Dispose()
        }
        $request.Dispose()
        $client.Dispose()
    }

    return [pscustomobject]@{
        Method    = $Method.ToUpperInvariant()
        Url       = $Url
        Status    = $status
        ElapsedMs = [int]$stopwatch.Elapsed.TotalMilliseconds
        Body      = $content
    }
}

# Fetches a Development token the way scripts/token.ps1 does, for callers that need one before they
# can probe anything authenticated. Returns $null when the API did not answer or the user is absent,
# which the caller reports rather than dying on - a missing token is a finding, not a crash.
function Get-DevToken {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [string]$Email
    )

    $url = $BaseUrl + '/api/v1/auth/dev-token'
    if ($Email) {
        $url = $url + '?email=' + [uri]::EscapeDataString($Email)
    }

    $result = Invoke-HttpProbe -Method GET -Url $url -ReadBody

    if ($result.Status -ne 200 -or -not $result.Body) {
        return $null
    }

    # ConvertFrom-Json is present on 5.1. The property name is camelCase because the API serialises
    # with JsonSerializerDefaults.Web.
    return ($result.Body | ConvertFrom-Json).accessToken
}

# Fires Count creates at once and reports the statuses and keys that came back.
#
# A sequential loop cannot test what this tests. Issue keys come from reading Project.IssueSequence,
# incrementing it, and inserting - and read-then-write is only wrong when two of them overlap. Run one
# at a time, an implementation with no lock at all passes. Run together, the loser either queues on the
# project row and gets the next key, or reads the same sequence value and collides on the unique index.
function Invoke-ConcurrentCreates {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [Parameter(Mandatory = $true)][string]$Token,
        [int]$Count = 5,
        [int]$TimeoutSeconds = 30
    )

    $client = New-Object System.Net.Http.HttpClient
    $client.Timeout = [TimeSpan]::FromSeconds($TimeoutSeconds)
    $client.DefaultRequestHeaders.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $Token)

    $body = '{"projectKey":"TM","type":"Task","title":"Concurrent create probe"}'
    $tasks = New-Object System.Collections.ArrayList
    $statuses = @()
    $keys = @()

    try {
        for ($i = 0; $i -lt $Count; $i++) {
            $request = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Post, ($BaseUrl + '/api/v1/issues'))
            $request.Content = New-Object System.Net.Http.StringContent($body, [System.Text.Encoding]::UTF8, 'application/json')

            # Not awaited inside the loop, deliberately: awaiting here would serialise the requests and
            # turn this back into the sequential probe that proves nothing.
            [void]$tasks.Add($client.SendAsync($request))
        }

        # WaitAll throws if any request faulted at the transport level, and verify.ps1 runs with
        # $ErrorActionPreference = 'Stop' - so letting that propagate would abort the run and print
        # nothing. A burst that could not connect is a finding to report, not a reason to die. Each
        # task's own state is inspected below, so there is nothing to recover here.
        try {
            [System.Threading.Tasks.Task]::WaitAll([System.Threading.Tasks.Task[]]$tasks.ToArray())
        }
        catch {
            Write-Verbose ('concurrent burst: at least one request faulted - {0}' -f $_.Exception.Message)
        }

        foreach ($task in $tasks) {
            if ($task.Status -ne [System.Threading.Tasks.TaskStatus]::RanToCompletion) {
                # 0 for the same reason Invoke-HttpProbe uses it: no server returns it, so a caller can
                # read it as "did not answer" without ambiguity.
                $statuses += 0
                continue
            }

            $response = $task.Result
            $statuses += [int]$response.StatusCode
            $content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()

            if ($content) {
                $key = ($content | ConvertFrom-Json).key
                if ($key) {
                    $keys += $key
                }
            }

            $response.Dispose()
        }
    }
    finally {
        $client.Dispose()
    }

    return [pscustomobject]@{
        Statuses = $statuses
        Keys     = $keys
    }
}

# Creates, then makes a create the hierarchy has to refuse, then creates again.
#
# The refused attempt reaches Issue.Create only after Project.NextIssueKey() has already incremented
# the tracked project, so it is the case that tells you whether the transaction actually rolled back.
# Rolled back, the key was never consumed and the two successful keys are consecutive. Leaked, the
# second key skips one - and nothing else anywhere would report it.
function Test-KeyContinuity {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [Parameter(Mandatory = $true)][string]$Token
    )

    $url = $BaseUrl + '/api/v1/issues'
    $createBody = '{"projectKey":"TM","type":"Task","title":"Key continuity probe"}'
    # An Epic may never have a parent. TM-3 is a seeded Story, so this is refused by the hierarchy rule
    # rather than by anything about the project or the title.
    $rejectedBody = '{"projectKey":"TM","type":"Epic","title":"Key continuity reject","parentKey":"TM-3"}'

    $first = Invoke-HttpProbe -Method POST -Url $url -BearerToken $Token -Body $createBody -ReadBody
    $rejected = Invoke-HttpProbe -Method POST -Url $url -BearerToken $Token -Body $rejectedBody -ReadBody
    $second = Invoke-HttpProbe -Method POST -Url $url -BearerToken $Token -Body $createBody -ReadBody

    $firstKey = Get-CreatedIssueKey $first
    $secondKey = Get-CreatedIssueKey $second

    $consecutive = $false
    if ($firstKey -and $secondKey -and $rejected.Status -eq 409) {
        $firstNumber = [int]($firstKey -split '-')[-1]
        $secondNumber = [int]($secondKey -split '-')[-1]
        $consecutive = ($secondNumber - $firstNumber) -eq 1
    }

    return [pscustomobject]@{
        First       = $firstKey
        Second      = $secondKey
        Rejected    = $rejected.Status
        Consecutive = $consecutive
    }
}

function Get-CreatedIssueKey {
    param($Result)

    if ($Result.Status -ne 201 -or -not $Result.Body) {
        return $null
    }

    return ($Result.Body | ConvertFrom-Json).key
}
