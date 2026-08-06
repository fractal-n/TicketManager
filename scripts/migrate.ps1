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
    # dotnet ef builds and runs the startup project to reach its DbContext. Unset, ASPNETCORE_ENVIRONMENT
    # resolves to Production, appsettings.Development.json is never read, and there is no connection
    # string at all - so `apply` fails with a null-connection error that says nothing about the cause.
    $env:ASPNETCORE_ENVIRONMENT = 'Development'

    $project = 'src/TicketManager.Infrastructure'
    $startupProject = 'src/TicketManager.WebApi'

    switch ($Command) {
        'add' {
            if (-not $Name) {
                Write-Host 'migrate: add needs a descriptive name, e.g. migrate.ps1 add AddIssueLabels'
                exit 1
            }

            # Output dir is pinned here rather than left to EF's default of Migrations/ at the project
            # root, so generated migrations sit beside the DbContext and configurations they belong to.
            & dotnet ef migrations add $Name --project $project --startup-project $startupProject `
                --output-dir Persistence/Migrations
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
