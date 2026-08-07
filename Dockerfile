# Independent of the build stage below, so BuildKit runs the two in parallel. Debian rather than
# Alpine: this matches the glibc family the aspnet image belongs to, and a musl mismatch surfaces as
# a missing @rollup/rollup-linux-x64-musl, which reads as a code bug rather than a platform one.
FROM node:24-bookworm-slim AS web
WORKDIR /ui

# Manifest first, install, then the source - the same layering as the .csproj copy below, for the
# same reason. .npmrc comes along because npm does not read a parent directory's copy.
COPY ui/package.json ui/package-lock.json ui/.npmrc ./
RUN npm ci

COPY ui/ ./
RUN npm run build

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

# Copied here rather than fed through dotnet publish, and the reason is reproducibility rather than
# tidiness: no wwwroot ever appears in the source tree, so the integration tier - which boots this
# same Program with no web root - behaves identically on every machine. A CSS change also stops
# invalidating the restore and publish layers. WORKDIR is /app, so this is the default WebRoot.
COPY --from=web /ui/dist ./wwwroot

USER $APP_UID
ENTRYPOINT ["dotnet", "TicketManager.WebApi.dll"]
