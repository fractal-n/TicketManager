FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Project files first, restore, then the source: a code-only change then reuses the cached package
# layer. Directory.*.props are required for central package management to resolve versions at all,
# and .editorconfig so the container build applies the same analyzer severities as the host.
COPY Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/TicketManager.Domain/TicketManager.Domain.csproj src/TicketManager.Domain/
COPY src/TicketManager.Application/TicketManager.Application.csproj src/TicketManager.Application/
COPY src/TicketManager.Infrastructure/TicketManager.Infrastructure.csproj src/TicketManager.Infrastructure/
COPY src/TicketManager.WebApi/TicketManager.WebApi.csproj src/TicketManager.WebApi/
RUN dotnet restore src/TicketManager.WebApi/TicketManager.WebApi.csproj

COPY src/ src/
RUN dotnet publish src/TicketManager.WebApi/TicketManager.WebApi.csproj \
    --configuration Release --no-restore --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

# The aspnet image has shipped without curl since .NET 8, and the compose healthcheck has nothing
# else to call /health with. This is also why only api gets a healthcheck: the Aspire dashboard
# image has no shell at all.
RUN apt-get update \
    && apt-get install --yes --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app/publish ./
USER $APP_UID
ENTRYPOINT ["dotnet", "TicketManager.WebApi.dll"]
