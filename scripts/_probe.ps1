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
# Skip/Take over a sort that is not a total order silently repeats one row and drops another, and no
# test can see it - the repository is mocked. sort=Priority is deliberate: its four values mean a
# missing ThenBy(Id) reorders ties constantly, where sort=Newest over distinct timestamps would pass
# with no tiebreaker at all.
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
# Priority is stored as the enum NAME, so ORDER BY sorts alphabetically - Critical, High, Low, Medium
# - which ALSO puts Critical first. Only Medium-before-Low discriminates. Every page, not the first
# hundred rows: creates accumulate, and Medium filling page one would retire that comparison silently.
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

# Asserts epicId matches the whole subtree beneath an epic, not only its direct children.
#
# The epic's id is fetched, not hard-coded: seeded issue ids are Guid.CreateVersion7(), unlike the
# fixed user and project ids. TM-7, TM-8 and TM-9 are the GRANDCHILDREN that separate a two-level
# query from a direct-children one.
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

# The hashed bundle. Its filename is chosen by the build, so no row in verify.ps1's table can name
# it - this reads index.html, takes the /assets/ paths it references, and fetches each one.
#
# The body check is the entire assertion, and it guards a failure no status code can see. Static file
# middleware skips any request that already matched an endpoint, so with UseStaticFiles below
# UseRouting in Program.cs the SPA catch-all has matched first and every asset answers 200 carrying
# index.html. The page then renders blank while a status-only probe stays green.
function Test-SpaAssets {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl
    )

    $index = Invoke-HttpProbe -Method GET -Url ($BaseUrl + '/') -ReadBody
    $assetPaths = @()

    if ($index.Status -eq 200 -and $index.Body) {
        foreach ($hit in [regex]::Matches($index.Body, '(?:src|href)="(/assets/[^"]+)"')) {
            $assetPaths += $hit.Groups[1].Value
        }
    }

    $served = 0
    $html = 0

    foreach ($assetPath in $assetPaths) {
        $asset = Invoke-HttpProbe -Method GET -Url ($BaseUrl + $assetPath) -ReadBody

        if ($asset.Status -eq 200) {
            $served++
        }

        # Lower-cased before comparing: the doctype's own casing is not guaranteed, and a needle that
        # misses here would report the broken ordering as healthy.
        if ($asset.Body -and $asset.Body.ToLowerInvariant().Contains('<!doctype')) {
            $html++
        }
    }

    return [pscustomobject]@{
        IndexStatus = $index.Status
        Count = $assetPaths.Count
        Served = $served
        Html = $html
        Paths = ($assetPaths -join ' ')
    }
}

# One issue's whole life, every step consuming the one before it. Nothing here is hard-coded: every
# other probe is independent, so none of them can see a value that survives one request and not the
# next.
#
# Two choices carry the weight. The token comes from POST /auth/login, which verify.ps1 otherwise
# proves only to ANSWER - it asserts the 200 and discards the body. The user id comes from
# GET /auth/me rather than the login response, because that reads it back out of the token's claims.
function Test-NarrativeJourney {
    param(
        [Parameter(Mandatory = $true)][string]$BaseUrl,
        [string]$Email = 'alice@ticketmanager.local',
        [string]$Password = 'Password123!',
        [string]$ProjectKey = 'TM'
    )

    $steps = New-Object System.Collections.ArrayList

    # Ticks, because the search step asserts this title matches exactly ONE issue and verify.ps1
    # accumulates issues across runs. Digits only: a title carrying % or _ would be a LIKE wildcard,
    # and the ?q=%25 and ?q=_ rows in verify.ps1 assert that both match nothing.
    $title = 'Journey probe ' + [DateTime]::UtcNow.Ticks

    $loginBody = '{"email":"' + $Email + '","password":"' + $Password + '"}'
    $login = Invoke-HttpProbe -Method POST -Url ($BaseUrl + '/api/v1/auth/login') -Body $loginBody -ReadBody
    $token = $null
    if ($login.Status -eq 200 -and $login.Body) {
        $token = ($login.Body | ConvertFrom-Json).accessToken
    }
    # Never the value: this output is pasted into validation.md, where a token must not appear.
    $tokenState = 'missing'
    if ($token) {
        $tokenState = 'acquired, ' + $token.Length + ' chars'
    }
    [void]$steps.Add((New-JourneyStep '1 login' ('status ' + $login.Status + ', token ' + $tokenState) ($null -ne $token)))
    if (-not $token) {
        return New-JourneyResult $steps
    }

    $me = Invoke-HttpProbe -Method GET -Url ($BaseUrl + '/api/v1/auth/me') -BearerToken $token -ReadBody
    $userId = $null
    if ($me.Status -eq 200 -and $me.Body) {
        $userId = ($me.Body | ConvertFrom-Json).id
    }
    [void]$steps.Add((New-JourneyStep '2 me' ('status ' + $me.Status + ', userId ' + (Format-Presence $userId)) ($null -ne $userId)))
    if (-not $userId) {
        return New-JourneyResult $steps
    }

    $createBody = '{"projectKey":"' + $ProjectKey + '","type":"Task","title":"' + $title + '"}'
    $created = Invoke-HttpProbe -Method POST -Url ($BaseUrl + '/api/v1/issues') -BearerToken $token -Body $createBody -ReadBody
    $key = Get-CreatedIssueKey $created
    [void]$steps.Add((New-JourneyStep '3 create' ('status ' + $created.Status + ', key ' + (Format-Presence $key)) ($null -ne $key)))
    if (-not $key) {
        return New-JourneyResult $steps
    }

    # A create that 201s but is not findable satisfies the create probe and the search probe
    # separately. Only the pair catches it.
    $searchUrl = '{0}/api/v1/issues?q={1}' -f $BaseUrl, [uri]::EscapeDataString($title)
    $search = Invoke-HttpProbe -Method GET -Url $searchUrl -BearerToken $token -ReadBody
    $found = @()
    if ($search.Status -eq 200 -and $search.Body) {
        $found = @(($search.Body | ConvertFrom-Json).items | ForEach-Object { $_.key })
    }
    $searchOk = ($found.Count -eq 1 -and $found[0] -eq $key)
    [void]$steps.Add((New-JourneyStep '4 search by title' ($found.Count.ToString() + ' match(es): ' + ($found -join ' ')) $searchOk))

    $board = Invoke-HttpProbe -Method GET -Url ($BaseUrl + '/api/v1/boards/' + $ProjectKey) -BearerToken $token -ReadBody
    $columnBefore = Get-BoardColumnForKey $board.Body $key
    [void]$steps.Add((New-JourneyStep '5 board before' ($key + ' in column ' + (Format-Presence $columnBefore)) ($columnBefore -eq 'Backlog')))

    # Two moves, because Backlog -> InProgress is not an edge in the table.
    $transitionUrl = '{0}/api/v1/issues/{1}/transition' -f $BaseUrl, $key
    $toTodo = Invoke-HttpProbe -Method POST -Url $transitionUrl -BearerToken $token -Body '{"toStatus":"Todo"}' -ReadBody
    $toProgress = Invoke-HttpProbe -Method POST -Url $transitionUrl -BearerToken $token -Body '{"toStatus":"InProgress"}' -ReadBody
    $transitionOk = ($toTodo.Status -eq 200 -and $toProgress.Status -eq 200)
    [void]$steps.Add((New-JourneyStep '6 transition x2' ('Backlog->Todo ' + $toTodo.Status + ', Todo->InProgress ' + $toProgress.Status) $transitionOk))

    # To whoever /auth/me said we are, not a seeded id.
    $assign = Invoke-HttpProbe -Method POST -Url ('{0}/api/v1/issues/{1}/assign' -f $BaseUrl, $key) -BearerToken $token -Body ('{"assigneeId":"' + $userId + '"}') -ReadBody
    [void]$steps.Add((New-JourneyStep '7 assign to self' ('status ' + $assign.Status) ($assign.Status -eq 200)))

    # A mutation that answers 200 and writes nothing is invisible until the row is read back, and
    # no test can see it - the repository is mocked.
    $reread = Invoke-HttpProbe -Method GET -Url ('{0}/api/v1/issues/{1}' -f $BaseUrl, $key) -BearerToken $token -ReadBody
    $status = $null
    $assignee = $null
    if ($reread.Status -eq 200 -and $reread.Body) {
        $issue = $reread.Body | ConvertFrom-Json
        $status = $issue.status
        $assignee = $issue.assigneeId
    }
    $rereadOk = ($status -eq 'InProgress' -and $assignee -eq $userId)
    [void]$steps.Add((New-JourneyStep '8 reload' ('status ' + (Format-Presence $status) + ', assignee matches token ' + ($assignee -eq $userId)) $rereadOk))

    # The only assertion anywhere that the id /auth/me reported is the id that reached Activity.
    $activity = Invoke-HttpProbe -Method GET -Url ('{0}/api/v1/issues/{1}/activity' -f $BaseUrl, $key) -BearerToken $token -ReadBody
    $actor = $null
    if ($activity.Status -eq 200 -and $activity.Body) {
        foreach ($row in @(($activity.Body | ConvertFrom-Json).items)) {
            if ($row.field -eq 'Status' -and $row.newValue -eq 'InProgress') {
                $actor = $row.actorId
            }
        }
    }
    $activityOk = ($null -ne $actor -and $actor -eq $userId)
    [void]$steps.Add((New-JourneyStep '9 activity actor' ('Status->InProgress actor ' + (Format-Presence $actor) + ', matches token ' + ($actor -eq $userId)) $activityOk))

    $boardAfter = Invoke-HttpProbe -Method GET -Url ($BaseUrl + '/api/v1/boards/' + $ProjectKey) -BearerToken $token -ReadBody
    $columnAfter = Get-BoardColumnForKey $boardAfter.Body $key
    [void]$steps.Add((New-JourneyStep '10 board after' ($key + ' in column ' + (Format-Presence $columnAfter)) ($columnAfter -eq 'InProgress')))

    return New-JourneyResult $steps
}

function New-JourneyStep {
    param([string]$Name, [string]$Detail, [bool]$Ok)

    return [pscustomobject]@{
        Name   = $Name
        Detail = $Detail
        Ok     = $Ok
    }
}

# Steps stop at the first missing value, so Reached tells the caller whether it read a short run or a
# complete one. Ten silently becoming three would otherwise still print "ok" for everything it did.
function New-JourneyResult {
    param($Steps)

    return [pscustomobject]@{
        Steps   = @($Steps)
        Reached = @($Steps).Count
        Ok      = (@($Steps | Where-Object { -not $_.Ok }).Count -eq 0 -and @($Steps).Count -eq 10)
    }
}

# A value or the word missing, so a blank in the output cannot be read as a value that happened to be
# empty.
function Format-Presence {
    param($Value)

    if ($null -eq $Value -or $Value -eq '') {
        return 'missing'
    }

    return [string]$Value
}

# Which column holds a key, or $null if no column does. Returns the status name rather than a boolean
# so a card in the WRONG column reports where it actually is.
function Get-BoardColumnForKey {
    param($Body, [string]$Key)

    if (-not $Body) {
        return $null
    }

    foreach ($column in @(($Body | ConvertFrom-Json).columns)) {
        foreach ($item in @($column.items)) {
            if ($item.key -eq $Key) {
                return $column.status
            }
        }
    }

    return $null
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
