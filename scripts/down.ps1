# Stops the stack. -Volumes also drops the database volume, which is how a wedged schema is reset.

[CmdletBinding()]
param(
    [switch]$Volumes
)

$ErrorActionPreference = 'Stop'

Push-Location (Split-Path -Parent $PSScriptRoot)

try {
    $composeArgs = @('compose', 'down')
    if ($Volumes) {
        $composeArgs += '--volumes'
    }

    & docker @composeArgs
    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
