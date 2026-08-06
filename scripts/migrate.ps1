# Thin wrapper over `dotnet ef`. Infrastructure owns the DbContext; WebApi is the startup project
# because that is where configuration and DI composition live.
#
#   scripts/migrate.ps1 add AddIssueLabels
#   scripts/migrate.ps1 apply
#   scripts/migrate.ps1 list
#
# Read the generated migration before applying it - EF's guess at a rename is drop-and-create, which
# silently discards data. See docs/development-guide.md, Migrations.

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet('add', 'apply', 'list')]
    [string]$Command,

    [Parameter(Position = 1)]
    [string]$Name
)

$ErrorActionPreference = 'Stop'

Push-Location (Split-Path -Parent $PSScriptRoot)

try {
    $project = 'src/TicketManager.Infrastructure'
    $startupProject = 'src/TicketManager.WebApi'

    switch ($Command) {
        'add' {
            if (-not $Name) {
                Write-Host 'migrate: add needs a descriptive name, e.g. migrate.ps1 add AddIssueLabels'
                exit 1
            }

            & dotnet ef migrations add $Name --project $project --startup-project $startupProject
        }
        'apply' {
            & dotnet ef database update --project $project --startup-project $startupProject
        }
        'list' {
            & dotnet ef migrations list --project $project --startup-project $startupProject
        }
    }

    exit $LASTEXITCODE
}
finally {
    Pop-Location
}
