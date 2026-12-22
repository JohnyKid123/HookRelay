# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY HookRelay.sln Directory.Build.props ./
COPY src/HookRelay.Core/HookRelay.Core.csproj src/HookRelay.Core/
COPY src/HookRelay.Infrastructure/HookRelay.Infrastructure.csproj src/HookRelay.Infrastructure/
COPY src/HookRelay.Api/HookRelay.Api.csproj src/HookRelay.Api/
COPY tests/HookRelay.UnitTests/HookRelay.UnitTests.csproj tests/HookRelay.UnitTests/
COPY tests/HookRelay.IntegrationTests/HookRelay.IntegrationTests.csproj tests/HookRelay.IntegrationTests/

RUN dotnet restore src/HookRelay.Api/HookRelay.Api.csproj

COPY src/ src/
RUN dotnet publish src/HookRelay.Api/HookRelay.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080

COPY --from=build /app/publish .
HEALTHCHECK --interval=15s --timeout=5s --start-period=20s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/health || exit 1

ENTRYPOINT ["dotnet", "HookRelay.Api.dll"]
