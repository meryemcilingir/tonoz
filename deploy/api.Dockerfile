# syntax=docker/dockerfile:1
# HospitalityOS API image. Build context: ./backend (see docker-compose.yml).
# Multi-arch (linux/amd64, linux/arm64; .github/workflows/images.yml): the build stage runs on the builder's own
# platform ($BUILDPLATFORM) and publishes a portable, framework-dependent app (IL only, no apphost), so only the small
# runtime stage runs under emulation when the target is another architecture.

# ---------- build ----------
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore layer: only files that affect restore, so code changes do not invalidate it. The packages live in the layer
# itself (no cache mount): a restore layer reused from a build cache (GitHub Actions) must bring its packages along, or
# the publish below finds none (NETSDK1064).
COPY global.json Directory.Build.props Directory.Packages.props HospitalityOS.slnx ./
COPY --parents src/**/*.csproj ./
RUN dotnet restore src/Host/HospitalityOS.Api/HospitalityOS.Api.csproj

# backend/.editorconfig marks EF migrations as generated code (analyzers skip them, as in local and CI builds).
COPY .editorconfig ./
COPY src/ src/
RUN dotnet publish src/Host/HospitalityOS.Api/HospitalityOS.Api.csproj \
        --configuration Release --no-restore --output /app -p:UseAppHost=false

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
# Alpine images run in invariant globalization mode by default. We need real cultures (tr-TR casing,
# de-DE formatting) and IANA time zones (property timezone / business date), so install ICU and tzdata.
RUN apk add --no-cache icu-libs tzdata
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    ASPNETCORE_HTTP_PORTS=8080

# Work order photos (task 3.10, Q13): the volume is mounted here; created owned by the app user so a new named volume
# inherits that owner.
RUN mkdir -p /var/lib/hos/files && chown $APP_UID /var/lib/hos/files
ENV Storage__Root=/var/lib/hos/files

WORKDIR /app
COPY --from=build /app ./

# Non-root user provided by the .NET base image.
USER $APP_UID
EXPOSE 8080

# busybox wget is part of Alpine; used as the container healthcheck. The start period only delays "unhealthy" (a
# passing check counts at once): 60 s leaves room for a slow host or an emulated architecture (images.yml smoke test).
HEALTHCHECK --interval=10s --timeout=3s --start-period=20s --retries=3 \
    CMD wget -q -O /dev/null http://127.0.0.1:8080/health/ready || exit 1

ENTRYPOINT ["dotnet", "HospitalityOS.Api.dll"]
