# Shared HTTP probe for up.ps1, verify.ps1 and token.ps1. Dot-sourced, not run: it defines one
# function and does nothing on its own. The leading underscore marks it as not being one of the
# commands in docs/development-guide.md.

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
