# syntax=docker/dockerfile:1.7
# ---------------------------------------------------------------------------
# Sharp Toyota Dashboard - .NET 11 / C# 15, Blazor + SharpCoreDB + SafeWebCore
# ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Restore first so source changes do not invalidate the NuGet layer.
COPY global.json Directory.Build.props ./
COPY src/SharpToyotaClient/SharpToyotaClient.csproj src/SharpToyotaClient/
COPY src/SharpToyotaClient.Dashboard/SharpToyotaClient.Dashboard.csproj src/SharpToyotaClient.Dashboard/
RUN dotnet restore src/SharpToyotaClient.Dashboard/SharpToyotaClient.Dashboard.csproj

COPY src/ src/
# RequiresAspNetWebAssets is set explicitly in the Dashboard csproj because restore runs before
# the Razor sources are copied; without it the framework's blazor.web.js is missing from publish.
RUN dotnet publish src/SharpToyotaClient.Dashboard/SharpToyotaClient.Dashboard.csproj \
    -c Release \
    -o /app/publish \
    /p:UseAppHost=false \
    --no-restore \
    && test -f /app/publish/wwwroot/_framework/blazor.web.js

# ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
ARG RUNTIME_USER=app
WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DASHBOARD_DATA_DIR=/data \
    DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1

RUN mkdir -p /data && chown -R app:app /data

COPY --from=build --chown=app:app /app/publish ./
COPY --chown=root:root docker-entrypoint.sh /usr/local/bin/docker-entrypoint.sh
RUN chmod 0755 /usr/local/bin/docker-entrypoint.sh

# The default image is non-root. Home Assistant bind-mounts /data as root, so its
# separate image is built with RUNTIME_USER=root; docker-entrypoint.sh then repairs
# /data and drops back to `app` with setpriv. Named volumes initialized from this
# image already carry app:app ownership for the default non-root image.
USER ${RUNTIME_USER}
VOLUME ["/data"]
EXPOSE 8080

# The app carries its own probe (`--healthcheck`) so no curl/wget is needed in the image.
HEALTHCHECK --interval=30s --timeout=6s --start-period=25s --retries=3 \
    CMD ["dotnet", "SharpToyotaClient.Dashboard.dll", "--healthcheck"]

ENTRYPOINT ["/usr/local/bin/docker-entrypoint.sh"]
