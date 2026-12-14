# NeuRail server image (R1.4, Q9, DEC-063). Build: docker compose up --build, or docker build -t neurail .
# Base images are pinned by digest; Dependabot proposes updates.

# --- Build stage: restore and publish with the SDK ---
FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:90e7fd8e883c907d946b623372587fbca8c4f89e10823881f38409610c907fde AS build
WORKDIR /source

# Restore first, from the project files only, so the package layer is reused while the code changes.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/NeuRail.Analyzers/NeuRail.Analyzers.csproj src/NeuRail.Analyzers/
COPY src/NeuRail.Core/NeuRail.Core.csproj src/NeuRail.Core/
COPY src/NeuRail.Engine/NeuRail.Engine.csproj src/NeuRail.Engine/
COPY src/NeuRail.Infrastructure/NeuRail.Infrastructure.csproj src/NeuRail.Infrastructure/
COPY src/NeuRail.Web/NeuRail.Web.csproj src/NeuRail.Web/
COPY src/NeuRail.Web.Client/NeuRail.Web.Client.csproj src/NeuRail.Web.Client/
COPY src/NeuRail.Widgets/NeuRail.Widgets.csproj src/NeuRail.Widgets/
RUN dotnet restore src/NeuRail.Web/NeuRail.Web.csproj

COPY src/ src/
RUN dotnet publish src/NeuRail.Web/NeuRail.Web.csproj --no-restore -c Release -o /app -p:CI=true

# --- Runtime stage: ASP.NET Core runtime only, as the image's non-root user ---
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:db6fcdd710c211641d62440426fc18c60a374901a3d50a9861efb033d09dfd5c AS runtime
WORKDIR /app

# /data holds the database, keys, files, mail and the HTTPS certificate. It belongs to the app user, so a new named
# volume mounted there starts with the same owner.
RUN mkdir /data && chown "$APP_UID" /data
VOLUME /data

# Server-side calls to user-supplied URLs may not reach private networks or the Docker host, except an Ollama on the
# host at host.docker.internal:11434 (docs/SECURITY.md → Outbound requests).
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_HTTPS_PORTS=8443 \
    Flowchemy__DataDirectory=/data \
    Flowchemy__Https__CertificatePath=https/neurail.pfx \
    Flowchemy__Mail__PickupDirectory=mail \
    Flowchemy__Network__AllowPrivateNetworks=false \
    Flowchemy__Network__AllowedPrivateEndpoints__0=host.docker.internal:11434 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1

COPY --from=build /app .
USER $APP_UID
EXPOSE 8080 8443

# The app probes itself over HTTPS: the runtime image has no curl (DEC-063).
HEALTHCHECK --interval=30s --timeout=10s --start-period=30s --retries=3 \
    CMD ["dotnet", "NeuRail.Web.dll", "--health-check"]

ENTRYPOINT ["dotnet", "NeuRail.Web.dll"]
