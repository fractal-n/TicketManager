# Smokes the running API, one line per probe. Pasted verbatim into validation.md - the only proof the
# Postgres queries work, because no test touches the database. Never prints a token.
#
# Re-runnable: every mutating probe either restores what it changed or owns the row it changed.
# Creates accumulate deliberately.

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

# Seeded ids and rows the issue probes below lean on. DatabaseSeeder fixes both, so these mean the
# same thing after a volume reset.
$aliceId = '0199a000-0000-7000-8000-000000000001'
$bobId = '0199a000-0000-7000-8000-000000000002'
$unknownUserId = '00000000-0000-0000-0000-000000000000'

$createBody = '{"projectKey":"TM","type":"Task","title":"Verify probe issue","priority":"Low"}'

# An Epic may never have a parent, so this is a hierarchy violation rather than a workflow one - the
# other half of what maps to 409. TM-3 is a seeded Story.
$badHierarchyBody = '{"projectKey":"TM","type":"Epic","title":"Bad parent","parentKey":"TM-3"}'

$noTitleBody = '{"projectKey":"TM","type":"Task"}'
$unknownProjectBody = '{"projectKey":"ZZ","type":"Task","title":"No such project"}'

# The status code is the whole assertion. Concatenated, the -- truncates the statement to
# WHERE key = 'TM' and the create SUCCEEDS with 201. Parameterised, Postgres looks for a project
# literally keyed TM'-- and answers 404. So 404 means bound, 201 means not.
$injectionBody = '{"projectKey":"TM''--","type":"Task","title":"Injection probe"}'

# Expect belongs to the probe, so a 401 is an assertion rather than a failure. BodyExcludes is the
# half a filter needs: ?status=Done returning EVERY issue still satisfies BodyContains.
$probes = @(
    [pscustomobject]@{ Method = 'GET'; Path = '/alive'; Expect = 200; Auth = $false; Body = $null }
    [pscustomobject]@{ Method = 'GET'; Path = '/health'; Expect = 200; Auth = $false; Body = $null }
    # Reads the PUBLISHED document, unlike OpenApiDocumentTests which reads it in-process - so this is
    # the half that catches the .xml being dropped from the publish output.
    #
    # Needles carry a space after each colon: this is the ONE endpoint here serving indented JSON, so
    # the compact '"key":"TM-11"' form used everywhere else matches nothing against it.
    [pscustomobject]@{ Method = 'GET'; Path = '/openapi/v1.json'; Expect = 200; Auth = $false; Body = $null; BodyContains = @('"summary": "Searches issues, with filtering, sorting and paging."', '"description": "Free text, matched case-insensitively against the title and the key."', '"name": "assigneeId"'); BodyExcludes = @('Enum.TryParse', '<para>') }
    # The unit's exit criterion: an absent token is refused, the same request with one is not.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/users'; Expect = 401; Auth = $false; Body = $null }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/no-such-route'; Expect = 404; Auth = $false; Body = $null }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/auth/login'; Expect = 200; Auth = $false; Body = $loginBody }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/auth/login'; Label = '/api/v1/auth/login (no password)'; Expect = 401; Auth = $false; Body = $incompleteLoginBody }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/auth/dev-token'; Expect = 200; Auth = $false; Body = $null }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/auth/me'; Expect = 200; Auth = $true; Body = $null }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/users'; Expect = 200; Auth = $true; Body = $null }

    # ---- issues: read, and the enum names the JSON converter is responsible for
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues/TM-11'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"key":"TM-11"', '"status":"Todo"', '"type":"Bug"') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues/tm-11'; Label = '/api/v1/issues/tm-11 (lower case)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"key":"TM-11"') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues/TM-999'; Expect = 404; Auth = $true; Body = $null; BodyContains = @('TM-999', 'traceId') }

    # ---- issues: the transition table, end to end. TM-11 is seeded Todo, so this round trip
    # restores it and the probe stays re-runnable.
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues/TM-11/transition'; Label = 'TM-11/transition Todo->InProgress'; Expect = 200; Auth = $true; Body = '{"toStatus":"InProgress"}' }
    # The re-read, and the reason it is here rather than trusting the 200 above: an AsNoTracking on
    # the mutation path answers 200 with the new status in its body and writes nothing to Postgres.
    # Only reloading the row can tell the two apart, and no test can - the repository is mocked.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues/TM-11'; Label = 'TM-11 (after transition)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"status":"InProgress"') }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues/TM-11/transition'; Label = 'TM-11/transition back to Todo'; Expect = 200; Auth = $true; Body = '{"toStatus":"Todo"}' }
    # The illegal move, against seeded TM-5 which is Done - so it changes nothing and stays a stable
    # 409 on every run. Both state names and the traceId are the unit's exit criterion.
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues/TM-5/transition'; Label = 'TM-5/transition Done->InProgress'; Expect = 409; Auth = $true; Body = '{"toStatus":"InProgress"}'; BodyContains = @('Done', 'InProgress', 'traceId') }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues/TM-11/transition'; Label = 'TM-11/transition (bad enum)'; Expect = 400; Auth = $true; Body = '{"toStatus":"Sideways"}'; BodyContains = @('traceId') }

    # ---- issues: the history the transitions above wrote
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues/TM-11/activity'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"field":"Status"', '"newValue":"InProgress"') }

    # ---- issues: assignment. TM-4 is seeded unassigned, and this round trip restores that.
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues/TM-4/assign'; Label = 'TM-4/assign to Bob'; Expect = 200; Auth = $true; Body = ('{"assigneeId":"' + $bobId + '"}') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues/TM-4'; Label = 'TM-4 (after assign)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @($bobId) }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues/TM-4/assign'; Label = 'TM-4/assign to nobody'; Expect = 200; Auth = $true; Body = '{"assigneeId":null}' }
    # Without the existence check this is the Restrict foreign key aborting the save as a 500.
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues/TM-4/assign'; Label = 'TM-4/assign unknown user'; Expect = 404; Auth = $true; Body = ('{"assigneeId":"' + $unknownUserId + '"}') }

    # ---- issues: PATCH, absent versus explicit null. TM-12 is seeded with no story points.
    [pscustomobject]@{ Method = 'PATCH'; Path = '/api/v1/issues/TM-12'; Label = 'TM-12 patch storyPoints=3'; Expect = 200; Auth = $true; Body = '{"storyPoints":3}' }
    # Title asserted alongside: it was absent from the body above, so it must be untouched.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues/TM-12'; Label = 'TM-12 (after patch)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"storyPoints":3', '"title":"Stagger seeded timestamps"') }
    [pscustomobject]@{ Method = 'PATCH'; Path = '/api/v1/issues/TM-12'; Label = 'TM-12 patch storyPoints=null'; Expect = 200; Auth = $true; Body = '{"storyPoints":null}' }
    # The explicit null cleared it. If the converter collapsed absent and null this would still read 3.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues/TM-12'; Label = 'TM-12 (after clear)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"storyPoints":null') }
    # Status is not on the update contract, so this is discarded and TM-12 stays in Backlog.
    [pscustomobject]@{ Method = 'PATCH'; Path = '/api/v1/issues/TM-12'; Label = 'TM-12 patch status=Done (ignored)'; Expect = 200; Auth = $true; Body = '{"status":"Done"}'; BodyContains = @('"status":"Backlog"') }

    # ---- issues: create, and the ways it is refused
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues'; Label = '/api/v1/issues (create)'; Expect = 201; Auth = $true; Body = $createBody; BodyContains = @('"key":"TM-', '"status":"Backlog"', '"priority":"Low"') }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues'; Label = '/api/v1/issues (Epic with parent)'; Expect = 409; Auth = $true; Body = $badHierarchyBody; BodyContains = @('Epic', 'Story', 'traceId') }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues'; Label = '/api/v1/issues (no title)'; Expect = 400; Auth = $true; Body = $noTitleBody; BodyContains = @('title', 'traceId') }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues'; Label = '/api/v1/issues (unknown project)'; Expect = 404; Auth = $true; Body = $unknownProjectBody; BodyContains = @('ZZ', 'traceId') }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues'; Label = '/api/v1/issues (no token)'; Expect = 401; Auth = $false; Body = $createBody; BodyContains = @('traceId') }
    [pscustomobject]@{ Method = 'POST'; Path = '/api/v1/issues'; Label = '/api/v1/issues (SQL in projectKey)'; Expect = 404; Auth = $true; Body = $injectionBody }
    # Run straight after the injection attempt: the tables are still there.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues/TM-1'; Label = 'TM-1 (after injection probe)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"key":"TM-1"') }

    # ---- issues: search. Placed after the creates above so the paging checks at the end of this
    # script have more Tasks than they page through.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues'; Label = '/api/v1/issues (search)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"page":1', '"pageSize":25', '"totalCount":') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues'; Label = '/api/v1/issues (no token)'; Expect = 401; Auth = $false; Body = $null; BodyContains = @('traceId') }
    # ILIKE, not LIKE. Postgres LIKE is case-sensitive, so a lower-cased needle matching a stored
    # upper-case key is the whole assertion of the second row - the first only proves title matching.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?q=transition'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('Add the transition table') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?q=tm-11'; Label = '?q=tm-11 (lower case key)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"key":"TM-11"') }
    # The two LIKE wildcards, sent as themselves. %25 is a percent sign after URL decoding, and neither
    # it nor an underscore appears in any seeded or probe-created title or key - so escaped, both match
    # nothing. Unescaped they become the pattern %%% and %_%, which match every row in the table. Empty
    # versus everything, which is why totalCount is asserted rather than the absence of some key.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?q=%25'; Label = '?q=%25 (literal percent)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"items":[]', '"totalCount":0') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?q=_'; Label = '?q=_ (literal underscore)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"items":[]', '"totalCount":0') }
    # BodyExcludes is what makes these two assertions rather than smoke: a filter that ignored its
    # argument entirely would satisfy BodyContains on its own.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?status=Done'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"status":"Done"'); BodyExcludes = @('"status":"Todo"', '"status":"Backlog"') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?type=Epic'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"type":"Epic"'); BodyExcludes = @('"type":"Task"', '"type":"Bug"') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?priority=Critical'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"priority":"Critical"'); BodyExcludes = @('"priority":"Low"') }
    # IssueSummary carries no reporter, so Alice's id can only appear here as an assignee.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?assigneeId=unassigned'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"assigneeId":null'); BodyExcludes = @($aliceId) }
    [pscustomobject]@{ Method = 'GET'; Path = ('/api/v1/issues?assigneeId=' + $bobId); Label = '?assigneeId=<bob>'; Expect = 200; Auth = $true; Body = $null; BodyContains = @($bobId); BodyExcludes = @('"assigneeId":null', $aliceId) }
    # Labels are specified and deliberately unimplemented, and an unknown query parameter is discarded
    # rather than refused - so this returns unfiltered results instead of a 400. Probed so the gap is
    # observed behaviour rather than an assumption about minimal-API binding.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?label=bug&status=Done'; Label = '?label=bug (ignored)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"status":"Done"') }

    # ---- issues: search, and the ways it is refused. The first two are different code paths that
    # look identical from outside: binding fails before any application code runs, while a number
    # binds to an undefined member and IssueService rejects it by name.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?status=Sideways'; Label = '?status=Sideways (unparseable)'; Expect = 400; Auth = $true; Body = $null; BodyContains = @('traceId') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?status=99'; Label = '?status=99 (undefined member)'; Expect = 400; Auth = $true; Body = $null; BodyContains = @('status', 'traceId') }
    # Enum binding is case-sensitive and no typed parameter binds an empty value, so a client omits a
    # filter it is not applying. Both are pinned here because both look like bugs to a reader who has
    # met /api/v1/issues/tm-11 answering 200.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?status=todo'; Label = '?status=todo (wrong case)'; Expect = 400; Auth = $true; Body = $null; BodyContains = @('traceId') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?status='; Label = '?status= (empty value)'; Expect = 400; Auth = $true; Body = $null; BodyContains = @('traceId') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?page=0'; Expect = 400; Auth = $true; Body = $null; BodyContains = @('page', 'traceId') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?pageSize=500'; Expect = 400; Auth = $true; Body = $null; BodyContains = @('pageSize', 'traceId') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?assigneeId=alice'; Expect = 400; Auth = $true; Body = $null; BodyContains = @('assigneeId', 'traceId') }
    # A page past the end is a legitimate request for an empty page, not an error - and it is the one
    # that would answer 500 if the Skip arithmetic overflowed to a negative OFFSET.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/issues?page=100000&pageSize=100'; Label = '?page=100000 (past the end)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"items":[]') }

    # ---- boards
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/boards/TM'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"status":"Backlog"', '"status":"Todo"', '"status":"InProgress"', '"status":"InReview"', '"status":"Done"', '"projectKey":"TM"') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/boards/tm'; Label = '/api/v1/boards/tm (lower case)'; Expect = 200; Auth = $true; Body = $null; BodyContains = @('"projectKey":"TM"') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/boards/ZZ'; Expect = 404; Auth = $true; Body = $null; BodyContains = @('ZZ', 'traceId') }
    [pscustomobject]@{ Method = 'GET'; Path = '/api/v1/boards/TM'; Label = '/api/v1/boards/TM (no token)'; Expect = 401; Auth = $false; Body = $null; BodyContains = @('traceId') }

    # ---- the SPA, served by this same container on this same port. One origin is why every row here
    # and every row above share a Host header, and why there is no CORS policy to probe.
    #
    # Anonymous, all of them: the bundle is served before UseAuthorization runs, which is the one
    # anonymous surface in Program.cs not spelled by an .AllowAnonymous().

    # Without this row a Dockerfile that lost its COPY --from=web ships an API-only image and nothing
    # notices - every probe above still passes. /assets/ is what separates the BUILT index.html from
    # ui/index.html copied by hand, which references /src/main.tsx instead.
    [pscustomobject]@{ Method = 'GET'; Path = '/'; Label = '/ (SPA index)'; Expect = 200; Auth = $false; Body = $null; BodyContains = @('id="root"', '/assets/'); BodyExcludes = @('/src/main.tsx') }
    # A refresh on a client-side route. Without the SPA fallback this is 404, and the app works
    # perfectly until someone presses F5 - which a probe that only follows links never reaches.
    [pscustomobject]@{ Method = 'GET'; Path = '/board'; Label = '/board (deep client route)'; Expect = 200; Auth = $false; Body = $null; BodyContains = @('id="root"') }
    # Two segments, deliberately. A fallback pattern written {path} rather than {*path} serves /board
    # and 404s this, so neither row stands in for the other.
    [pscustomobject]@{ Method = 'GET'; Path = '/issues/TM-7'; Label = '/issues/TM-7 (two segments)'; Expect = 200; Auth = $false; Body = $null; BodyContains = @('id="root"') }
    # No version segment. The row above pins /api/v1/no-such-route; a SPA fallback scoped to
    # '/api/v1/{*path}' rather than '/api/{*path}' serves index.html here and leaves that one green.
    [pscustomobject]@{ Method = 'GET'; Path = '/api/nope'; Label = '/api/nope (unversioned)'; Expect = 404; Auth = $false; Body = $null; BodyContains = @('traceId'); BodyExcludes = @('id="root"') }
    # An unshipped favicon does not 404 - it falls through to index.html and answers 200 - so only the
    # body can tell a real one from the fallback. Same shape as the asset trap below.
    [pscustomobject]@{ Method = 'GET'; Path = '/favicon.svg'; Expect = 200; Auth = $false; Body = $null; BodyContains = @('<svg'); BodyExcludes = @('id="root"') }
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

    if ($probe.BodyContains -or $probe.BodyExcludes) {
        $arguments['ReadBody'] = $true
    }

    $result = Invoke-HttpProbe @arguments

    $verdict = 'ok'
    if ($result.Status -ne $probe.Expect) {
        $verdict = 'FAIL expected {0}' -f $probe.Expect
        $failed++
    }
    elseif ($probe.BodyContains -or $probe.BodyExcludes) {
        # String.Contains, not -like: a needle carrying a bracket would be read as a wildcard class
        # and quietly match nothing.
        $missing = @()
        foreach ($needle in $probe.BodyContains) {
            if (-not $result.Body -or -not $result.Body.Contains($needle)) {
                $missing += $needle
            }
        }

        $present = @()
        foreach ($needle in $probe.BodyExcludes) {
            if ($result.Body -and $result.Body.Contains($needle)) {
                $present += $needle
            }
        }

        # Both reported when both fail, so one run says everything wrong with the response rather than
        # hiding the second half behind the first.
        $problems = @()
        if ($missing.Count -gt 0) {
            $problems += 'missing {0}' -f ($missing -join ' | ')
        }
        if ($present.Count -gt 0) {
            $problems += 'should not contain {0}' -f ($present -join ' | ')
        }

        if ($problems.Count -gt 0) {
            $verdict = 'FAIL body {0}' -f ($problems -join '; ')
            $failed++
        }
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

# Outside the token gate below, and that is deliberate: the bundle is anonymous, so a run that could
# not mint a dev token must still report on the one probe able to see a JS file answering with HTML.
if (-not $Paths) {
    $assets = Test-SpaAssets -BaseUrl $BaseUrl

    $verdict = 'ok'
    if ($assets.Count -eq 0) {
        $verdict = 'FAIL index.html referenced no /assets/ file'
        $failed++
    }
    elseif ($assets.Served -ne $assets.Count) {
        $verdict = 'FAIL {0} of {1} assets did not answer 200' -f ($assets.Count - $assets.Served), $assets.Count
        $failed++
    }
    elseif ($assets.Html -gt 0) {
        # The whole reason this probe exists. Every asset still answered 200.
        $verdict = 'FAIL {0} asset(s) answered with index.html - UseStaticFiles is below UseRouting' -f $assets.Html
        $failed++
    }

    Write-Host ''
    Write-Host (
        '{0,-6} {1,-38} {2}  {3}' -f
            'GET', 'SPA assets are not HTML', ("index $($assets.IndexStatus), $($assets.Count) refs, $($assets.Served) served"), $verdict
    )
    Write-Host ('       {0}' -f $assets.Paths)
}

# The probes that need more than one request in flight, or more than one response compared, so they
# cannot be expressed as rows in the table above. Skipped without a token, because they would report a
# misleading failure rather than a useful one.
#
# The ordering here is load-bearing for the paging check: the burst and continuity probes below create
# eight Tasks, and Test-PagingDisjoint walks nine rows of a type=Task filter.
if ($token -and -not $Paths) {
    Write-Host ''

    $burst = Invoke-ConcurrentCreates -BaseUrl $BaseUrl -Token $token -Count 5
    $distinct = @($burst.Keys | Sort-Object -Unique).Count
    $created = @($burst.Statuses | Where-Object { $_ -eq 201 }).Count

    $verdict = 'ok'
    if ($created -ne 5 -or $distinct -ne 5) {
        $verdict = 'FAIL expected 5 created and 5 distinct'
        $failed++
    }

    Write-Host (
        '{0,-6} {1,-38} {2}  {3}' -f
            'POST', 'x5 concurrent create', ("201 x$created, $distinct distinct keys"), $verdict
    )
    Write-Host ('       keys {0}' -f (($burst.Keys | Sort-Object) -join ' '))

    $continuity = Test-KeyContinuity -BaseUrl $BaseUrl -Token $token

    $verdict = 'ok'
    if (-not $continuity.Consecutive) {
        $verdict = 'FAIL a rejected create consumed a key'
        $failed++
    }

    # The refused attempt's status is printed too: without it, a failure here cannot be told apart from
    # the hierarchy rule having stopped rejecting that body at all.
    Write-Host (
        '{0,-6} {1,-38} {2}  {3}' -f
            'POST', 'key continuity across a 409', ("$($continuity.First) then $($continuity.Second), refused $($continuity.Rejected)"), $verdict
    )

    # TM-006's exit criterion. Every key printed, because "the pages are disjoint" is a claim and the
    # keys are the evidence - and because the keys move between runs as creates accumulate, so a reader
    # comparing two validation.md files needs to see what was actually walked.
    $paging = Test-PagingDisjoint -BaseUrl $BaseUrl -Token $token

    $verdict = 'ok'
    if (-not $paging.Disjoint -or -not $paging.FullPages -or -not $paging.StableTotal) {
        $verdict = 'FAIL repeated, missing or short page'
        $failed++
    }

    Write-Host (
        '{0,-6} {1,-38} {2}  {3}' -f
            'GET', 'paging disjoint, type=Task priority', ("$($paging.Keys) keys, $($paging.Distinct) distinct, total $($paging.Total)"), $verdict
    )
    foreach ($page in $paging.Pages) {
        Write-Host ('       page {0}' -f $page)
    }

    # Three sorts, one function. Priority is the one that matters: it is stored as the enum name, so an
    # ORDER BY on the column sorts alphabetically - Critical, High, Low, Medium - and that also puts
    # Critical first, so the run-length output below is what tells the two apart. Medium must precede
    # Low.
    foreach ($sort in @('Priority', 'Oldest', 'Newest')) {
        $order = Test-SortOrder -BaseUrl $BaseUrl -Token $token -Sort $sort

        $verdict = 'ok'
        if (-not $order.Ordered) {
            $verdict = 'FAIL sequence is not in that order'
            $failed++
        }
        elseif ($order.Truncated) {
            # Reported rather than passed over: a partially-walked result is a weaker assertion than
            # the one this probe claims to make, and silence would read as full coverage.
            $verdict = 'ok, but stopped at the page cap - only a prefix was checked'
        }

        Write-Host (
            '{0,-6} {1,-38} {2}  {3}' -f
                'GET', ('sort=' + $sort), ("$($order.Count) rows"), $verdict
        )
        Write-Host ('       {0}' -f $order.Sequence)
    }

    # The epic subtree, which is the one clause whose EF translation was not obvious. Grandchildren
    # present is what separates it from a direct-children query.
    $subtree = Test-EpicSubtree -BaseUrl $BaseUrl -Token $token

    $verdict = 'ok'
    if ($subtree.Missing -or $subtree.Unexpected) {
        $verdict = 'FAIL missing [{0}] unexpected [{1}]' -f $subtree.Missing, $subtree.Unexpected
        $failed++
    }

    Write-Host (
        '{0,-6} {1,-38} {2}  {3}' -f
            'GET', 'epicId=TM-1 subtree', ("status $($subtree.Status)"), $verdict
    )
    Write-Host ('       keys {0}' -f $subtree.Keys)

    $board = Test-BoardOrdering -BaseUrl $BaseUrl -Token $token

    $verdict = 'ok'
    if (-not $board.WorkflowOrder -or -not $board.Ascending) {
        $verdict = 'FAIL columns out of workflow order or rows out of CreatedAt order'
        $failed++
    }

    Write-Host (
        '{0,-6} {1,-38} {2}  {3}' -f
            'GET', 'board columns and row order', ("status $($board.Status)"), $verdict
    )
    Write-Host ('       {0}' -f $board.Columns)

    # Last: it creates a Task, and Test-PagingDisjoint above walks nine rows of a type=Task filter.
    # Every step's value is printed, because "each step consumed the previous one" is only readable
    # if the values are on the page.
    $journey = Test-NarrativeJourney -BaseUrl $BaseUrl

    $verdict = 'ok'
    if (-not $journey.Ok) {
        if ($journey.Reached -lt 10) {
            # A short run and a failed run are different findings.
            $verdict = 'FAIL stopped after {0} of 10 steps' -f $journey.Reached
        }
        else {
            $verdict = 'FAIL a step did not consume the previous one'
        }
        $failed++
    }

    Write-Host ''
    Write-Host (
        '{0,-6} {1,-38} {2}  {3}' -f
            'CHAIN', 'narrative journey, login to activity', ("$($journey.Reached)/10 steps"), $verdict
    )

    foreach ($step in $journey.Steps) {
        $mark = 'ok  '
        if (-not $step.Ok) {
            $mark = 'FAIL'
        }
        Write-Host ('       {0} {1,-18} {2}' -f $mark, $step.Name, $step.Detail)
    }
}

if ($failed -gt 0) {
    Write-Host ''
    Write-Host ('verify: {0} probe(s) failed.' -f $failed)
    exit 1
}
