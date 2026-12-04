# The server and its web client in one image. Build from the repository root:
#   docker build -f StealthDesk.Web.Server/Dockerfile -t stealthdesk-server .

# Build with the SDK; only the published output reaches the final image.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# The project files first: the restore layer is reused until a dependency changes, not on every code change.
COPY .editorconfig Directory.Build.props Directory.Build.targets Directory.Packages.props ./
COPY StealthDesk.Web.Server/StealthDesk.Web.Server.csproj StealthDesk.Web.Server/
COPY StealthDesk.Web.Client/StealthDesk.Web.Client.csproj StealthDesk.Web.Client/
COPY shared/StealthDesk.Branding/StealthDesk.Branding.csproj shared/StealthDesk.Branding/
COPY shared/StealthDesk.Contracts/StealthDesk.Contracts.csproj shared/StealthDesk.Contracts/
COPY shared/StealthDesk.Core/StealthDesk.Core.csproj shared/StealthDesk.Core/
COPY shared/StealthDesk.Observability/StealthDesk.Observability.csproj shared/StealthDesk.Observability/
COPY shared/StealthDesk.RemoteControl/StealthDesk.RemoteControl.csproj shared/StealthDesk.RemoteControl/
RUN dotnet restore StealthDesk.Web.Server/StealthDesk.Web.Server.csproj

COPY StealthDesk.Web.Server/ StealthDesk.Web.Server/
COPY StealthDesk.Web.Client/ StealthDesk.Web.Client/
COPY shared/ shared/
RUN dotnet publish StealthDesk.Web.Server/StealthDesk.Web.Server.csproj \
  --configuration Release --no-restore --output /app -p:UseAppHost=false

# The Windows agent the server hands out: a zip of the agent and its desktop client, each one executable carrying its
# own runtime. Built in parallel with the server.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS agent
WORKDIR /src
COPY .editorconfig Directory.Build.props Directory.Build.targets Directory.Packages.props ./
COPY StealthDesk.Agent/StealthDesk.Agent.csproj StealthDesk.Agent/
COPY StealthDesk.Agent.Core/StealthDesk.Agent.Core.csproj StealthDesk.Agent.Core/
COPY StealthDesk.Agent.Windows/StealthDesk.Agent.Windows.csproj StealthDesk.Agent.Windows/
COPY StealthDesk.DesktopClient/StealthDesk.DesktopClient.csproj StealthDesk.DesktopClient/
COPY shared/StealthDesk.Branding/StealthDesk.Branding.csproj shared/StealthDesk.Branding/
COPY shared/StealthDesk.Contracts/StealthDesk.Contracts.csproj shared/StealthDesk.Contracts/
COPY shared/StealthDesk.Core/StealthDesk.Core.csproj shared/StealthDesk.Core/
COPY shared/StealthDesk.Hosting/StealthDesk.Hosting.csproj shared/StealthDesk.Hosting/
COPY shared/StealthDesk.Observability/StealthDesk.Observability.csproj shared/StealthDesk.Observability/
COPY shared/StealthDesk.Realtime/StealthDesk.Realtime.csproj shared/StealthDesk.Realtime/
RUN dotnet restore StealthDesk.Agent/StealthDesk.Agent.csproj --runtime win-x64

COPY StealthDesk.Agent/ StealthDesk.Agent/
COPY StealthDesk.Agent.Core/ StealthDesk.Agent.Core/
COPY StealthDesk.Agent.Windows/ StealthDesk.Agent.Windows/
COPY StealthDesk.DesktopClient/ StealthDesk.DesktopClient/
COPY shared/ shared/
RUN dotnet publish StealthDesk.Agent/StealthDesk.Agent.csproj -p:PublishProfile=Windows --output /publish/agent \
  && dotnet publish StealthDesk.DesktopClient/StealthDesk.DesktopClient.csproj -p:PublishProfile=Windows --output /publish/desktop-client

# The desktop client's video mode needs ffmpeg: a pinned, hash-checked build, run as its own process (never linked),
# with its GPLv3 notice carried into the zip since it's redistributed. Bumping the version here means updating both
# the URL and the hash.
ARG FFMPEG_VERSION=9.0.2
ARG FFMPEG_SHA256=60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba
RUN apt-get update && apt-get install --yes --no-install-recommends unzip && rm -rf /var/lib/apt/lists/* \
  && curl -fsSL --retry 5 --retry-delay 10 -o /tmp/ffmpeg.zip "https://github.com/GyanD/codexffmpeg/releases/download/${FFMPEG_VERSION}/ffmpeg-${FFMPEG_VERSION}-essentials_build.zip" \
  && echo "${FFMPEG_SHA256}  /tmp/ffmpeg.zip" | sha256sum --check --strict \
  && unzip -j /tmp/ffmpeg.zip "ffmpeg-${FFMPEG_VERSION}-essentials_build/bin/ffmpeg.exe" "ffmpeg-${FFMPEG_VERSION}-essentials_build/LICENSE" -d /ffmpeg \
  && mv /ffmpeg/LICENSE /ffmpeg/ffmpeg-LICENSE.txt

# The two executables and nothing else that publishing leaves next to them, plus the ffmpeg build above.
RUN mkdir -p /bundle/DesktopClient /agent \
  && cp /publish/agent/StealthDesk.Agent.exe /bundle/ \
  && cp /publish/desktop-client/StealthDesk.DesktopClient.exe /bundle/DesktopClient/ \
  && cp /ffmpeg/ffmpeg.exe /ffmpeg/ffmpeg-LICENSE.txt /bundle/DesktopClient/ \
  && pwsh -NoProfile -Command "Compress-Archive -Path /bundle/* -DestinationPath /agent/StealthDesk.Agent.zip"

# Run on the ASP.NET runtime alone.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final

# Version and source, as OCI labels. The release build passes the version; a local build says "dev".
ARG VERSION=dev
ARG REVISION=unknown
LABEL org.opencontainers.image.title="StealthDesk server" \
      org.opencontainers.image.description="StealthDesk's server and web client." \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.revision="${REVISION}" \
      org.opencontainers.image.source="https://github.com/fkauanGIT/StealthDesk" \
      org.opencontainers.image.licenses="Apache-2.0 with Commons Clause"

# curl, for the health check below: the runtime image has no HTTP client of its own.
RUN apt-get update \
  && apt-get install --yes --no-install-recommends curl \
  && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app .
# Served at /downloads/agent/windows; install commands name its SHA-256.
COPY --from=agent /agent/StealthDesk.Agent.zip downloads/windows/
# The terms the image is shared under travel with it.
COPY LICENSE ./

# The image's own unprivileged "app" user, never root. ASP.NET listens on 8080, a port it may open.
USER $APP_UID
EXPOSE 8080

# Healthy once the server answers and its database does; starting includes the migrations, hence the grace period.
HEALTHCHECK --interval=30s --timeout=10s --start-period=60s --retries=3 \
  CMD curl --fail --silent --show-error http://localhost:8080/health/ready || exit 1

ENTRYPOINT ["dotnet", "StealthDesk.Web.Server.dll"]
