# Shared HTTP mechanics for up.ps1, verify.ps1 and token.ps1. Dot-sourced, not run: it defines
# functions and does nothing on its own. The leading underscore marks it as not being one of the
# commands in docs/development-guide.md.
#
# Invoke-HttpProbe and Get-DevToken are used by all three callers. Everything below them is
# verify.ps1's alone, and lives here rather than there because each one needs several requests
# compared against each other - which a row in verify.ps1's probe table cannot express - and because
# verify.ps1 should stay a description of what is probed rather than how.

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

# Walks the pages of one filtered search and reports whether they partition the result set.
#
# This is TM-006's exit criterion and it cannot be a row in verify.ps1's table: it needs several
# responses compared against each other rather than one body inspected. Skip/Take over a sort that is
# not a total order silently returns the same row on two pages and drops another entirely, and nothing
# in the test suite can see it - the repository is mocked, so LINQ-to-Objects happens to be stable
# where Postgres promises nothing.
#
# sort=Priority is the deliberate choice rather than a neutral one. Priority has four distinct values
# across a dozen-plus rows, so a missing ThenBy(Id) reorders ties on nearly every request; sort=Newest
# over timestamps that are all distinct would pass against an implementation with no tiebreaker at all,
# which is the same trap a sequential create probe falls into for issue keys.
function Test-PagingDisjoint {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [Parameter(Mandatory = $true)][string]$Token,
        # type=Task because every issue this run creates is one, so the filtered set is comfortably
        # larger than Pages * PageSize: four are seeded and the create probes, the concurrent burst and
        # the continuity check add eight more before this runs.
        [string]$Filter = 'type=Task&sort=Priority',
        [int]$PageSize = 3,
        [int]$Pages = 3
    )

    # pageKeys, not pages: PowerShell variable names are case-insensitive, so $pages and the [int]$Pages
    # parameter above are the SAME variable. Assigning an array to it fails the parameter's type
    # constraint, and the cast error is reported against this function's call site with no line number
    # inside it - so the message points at the caller and says nothing about the assignment.
    $pageKeys = @()
    $totals = @()
    $status = 0

    for ($page = 1; $page -le $Pages; $page++) {
        $url = '{0}/api/v1/issues?{1}&page={2}&pageSize={3}' -f $BaseUrl, $Filter, $page, $PageSize
        $result = Invoke-HttpProbe -Method GET -Url $url -BearerToken $Token -ReadBody
        $status = $result.Status

        if ($result.Status -ne 200 -or -not $result.Body) {
            break
        }

        $body = $result.Body | ConvertFrom-Json
        $totals += [int]$body.totalCount
        # The comma keeps this page's keys as a single element rather than flattening them into the
        # outer array, which is what lets the per-page output below be printed page by page.
        $pageKeys += , @($body.items | ForEach-Object { $_.key })
    }

    $keys = @($pageKeys | ForEach-Object { $_ })
    $distinct = @($keys | Sort-Object -Unique).Count
    $shortPages = @($pageKeys | Where-Object { $_.Count -ne $PageSize }).Count
    $stableTotal = (@($totals | Sort-Object -Unique).Count -eq 1)

    return [pscustomobject]@{
        Status = $status
        Total = if ($totals.Count -gt 0) { $totals[0] } else { $null }
        Pages = @($pageKeys | ForEach-Object { ($_ -join ',') })
        Keys = $keys.Count
        Distinct = $distinct
        # All three have to hold. Repeats and drops are the same defect seen from two sides: with a
        # stable total and full pages, a repeat on one page IS a row missing from another.
        Disjoint = ($keys.Count -eq $distinct -and $keys.Count -eq ($Pages * $PageSize))
        FullPages = ($shortPages -eq 0)
        StableTotal = $stableTotal
    }
}

# Reads a whole sorted result and checks the sequence is genuinely in that order.
#
# The priority case needs a real comparison rather than a look at the first row. Priority is stored as
# the enum NAME, so an ORDER BY on the column sorts alphabetically - Critical, High, Low, Medium -
# which ALSO puts Critical first. Only Medium-before-Low separates the correct ordering from the
# alphabetical one, so this walks the whole sequence against the intended rank.
#
# EVERY page, not the first hundred rows, and that is not thoroughness for its own sake. verify.ps1
# adds roughly seven Medium issues per run, so within a dozen runs Medium alone would fill the first
# page, the Low group would fall off the end, and the one comparison that discriminates would quietly
# stop being made - a probe that still reports ok while testing nothing.
function Test-SortOrder {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [Parameter(Mandatory = $true)][string]$Token,
        [Parameter(Mandatory = $true)][ValidateSet('Newest', 'Oldest', 'Priority')][string]$Sort,
        [int]$PageSize = 100,
        # A backstop against an unbounded loop, not a coverage decision - if it is ever reached the
        # caller is told rather than handed a silently partial answer.
        [int]$MaxPages = 20
    )

    $items = @()
    $status = 0
    $page = 1
    $truncated = $false

    while ($true) {
        $url = '{0}/api/v1/issues?sort={1}&page={2}&pageSize={3}' -f $BaseUrl, $Sort, $page, $PageSize
        $result = Invoke-HttpProbe -Method GET -Url $url -BearerToken $Token -ReadBody
        $status = $result.Status

        if ($result.Status -ne 200 -or -not $result.Body) {
            return [pscustomobject]@{
                Status = $status
                Count = 0
                Sequence = ''
                Ordered = $false
                Truncated = $false
            }
        }

        $batch = @(($result.Body | ConvertFrom-Json).items)
        $items += $batch

        if ($batch.Count -lt $PageSize) {
            break
        }

        $page++

        if ($page -gt $MaxPages) {
            $truncated = $true
            break
        }
    }

    if ($Sort -eq 'Priority') {
        $rank = @{ 'Critical' = 0; 'High' = 1; 'Medium' = 2; 'Low' = 3 }
        $values = @($items | ForEach-Object { $rank[$_.priority] })
        # Run-length summary rather than a hundred names: "Critical x2 High x3 Medium x8 Low x4" shows
        # the Medium-before-Low ordering that is the whole assertion, on one line an artifact can carry.
        $sequence = Compress-Runs (@($items | ForEach-Object { $_.priority }))
    }
    else {
        # Key numbers stand in for CreatedAt, which the summary response does not carry. DatabaseSeeder
        # staggers the seeded timestamps oldest-first and every later create is newer still, so
        # ascending CreatedAt means an ascending key number across the whole table.
        $numbers = @($items | ForEach-Object { [int]($_.key -split '-')[-1] })
        # Negated so one non-decreasing check covers both directions.
        $values = if ($Sort -eq 'Newest') { @($numbers | ForEach-Object { - $_ }) } else { $numbers }
        $sequence = if ($items.Count -gt 0) {
            '{0} .. {1}' -f $items[0].key, $items[$items.Count - 1].key
        }
        else {
            ''
        }
    }

    $ordered = $true
    for ($i = 1; $i -lt $values.Count; $i++) {
        if ($values[$i] -lt $values[$i - 1]) {
            $ordered = $false
        }
    }

    return [pscustomobject]@{
        Status = $status
        Count = $items.Count
        Sequence = $sequence
        Ordered = $ordered
        Truncated = $truncated
    }
}

# Asserts epicId matches the whole subtree beneath an epic rather than only its direct children.
#
# The epic's id has to be fetched rather than hard-coded: DatabaseSeeder generates issue ids with
# Guid.CreateVersion7(), unlike the user and project ids, which are fixed precisely so a probe means
# the same thing after a volume reset.
#
# The seeded tree makes the assertion sharp. TM-3 and TM-4 are TM-1's stories; TM-7 and TM-8 hang off
# TM-3 and TM-9 off TM-4. So the three GRANDCHILDREN are what separate a two-level query from a
# direct-children one, and TM-2, TM-5 and TM-10 belong to the other epic entirely.
function Test-EpicSubtree {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [Parameter(Mandatory = $true)][string]$Token,
        [string]$EpicKey = 'TM-1',
        [string[]]$Expected = @('TM-3', 'TM-4', 'TM-7', 'TM-8', 'TM-9'),
        [string[]]$Excluded = @('TM-2', 'TM-5', 'TM-10')
    )

    $epicUrl = '{0}/api/v1/issues/{1}' -f $BaseUrl, $EpicKey
    $epic = Invoke-HttpProbe -Method GET -Url $epicUrl -BearerToken $Token -ReadBody

    if ($epic.Status -ne 200 -or -not $epic.Body) {
        return [pscustomobject]@{
            Status = $epic.Status
            Keys = ''
            Missing = ($Expected -join ' ')
            Unexpected = ''
        }
    }

    $epicId = ($epic.Body | ConvertFrom-Json).id

    # pageSize=100 so the whole subtree lands on one page and a missing key means missing rather than
    # merely on page 2.
    $url = '{0}/api/v1/issues?epicId={1}&pageSize=100' -f $BaseUrl, $epicId
    $result = Invoke-HttpProbe -Method GET -Url $url -BearerToken $Token -ReadBody

    if ($result.Status -ne 200 -or -not $result.Body) {
        return [pscustomobject]@{
            Status = $result.Status
            Keys = ''
            Missing = ($Expected -join ' ')
            Unexpected = ''
        }
    }

    $keys = @(($result.Body | ConvertFrom-Json).items | ForEach-Object { $_.key })

    return [pscustomobject]@{
        Status = $result.Status
        Keys = (@($keys | Sort-Object) -join ' ')
        Missing = (@($Expected | Where-Object { $keys -notcontains $_ }) -join ' ')
        Unexpected = (@($Excluded | Where-Object { $keys -contains $_ }) -join ' ')
    }
}

# The board's two properties no test can reach, in one request.
#
# Column order IS observable here, unlike the ordering inside a search page, because columns is a JSON
# array - so this checks the five arrive in workflow order rather than alphabetically or in whatever
# order rows came back. The ordering inside each column is Postgres's, and key numbers stand in for
# CreatedAt for the reason Test-SortOrder gives.
function Test-BoardOrdering {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [Parameter(Mandatory = $true)][string]$Token,
        [string]$ProjectKey = 'TM'
    )

    $expected = @('Backlog', 'Todo', 'InProgress', 'InReview', 'Done')

    $url = '{0}/api/v1/boards/{1}' -f $BaseUrl, $ProjectKey
    $result = Invoke-HttpProbe -Method GET -Url $url -BearerToken $Token -ReadBody

    if ($result.Status -ne 200 -or -not $result.Body) {
        return [pscustomobject]@{
            Status = $result.Status
            Columns = ''
            WorkflowOrder = $false
            Ascending = $false
        }
    }

    $columns = @(($result.Body | ConvertFrom-Json).columns)
    $statuses = @($columns | ForEach-Object { $_.status })
    $ascending = $true
    $summary = @()

    foreach ($column in $columns) {
        $numbers = @($column.items | ForEach-Object { [int]($_.key -split '-')[-1] })

        for ($i = 1; $i -lt $numbers.Count; $i++) {
            if ($numbers[$i] -lt $numbers[$i - 1]) {
                $ascending = $false
            }
        }

        $summary += ('{0}={1}' -f $column.status, $numbers.Count)
    }

    return [pscustomobject]@{
        Status = $result.Status
        Columns = ($summary -join ' ')
        WorkflowOrder = (($statuses -join ',') -eq ($expected -join ','))
        Ascending = $ascending
    }
}

# Collapses a sequence into "value xN value xN", so a long ordering fits on one line without losing
# the transitions that are the point of reading it.
function Compress-Runs {
    param([string[]]$Values)

    $parts = @()
    $current = $null
    $count = 0

    foreach ($value in $Values) {
        if ($value -eq $current) {
            $count++
            continue
        }

        if ($null -ne $current) {
            $parts += ('{0} x{1}' -f $current, $count)
        }

        $current = $value
        $count = 1
    }

    if ($null -ne $current) {
        $parts += ('{0} x{1}' -f $current, $count)
    }

    return ($parts -join ' ')
}
