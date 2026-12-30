# syntax=docker/dockerfile:1

# One Dockerfile, four images (09 §2). docker compose picks one with "target":
#   api      the Api (it also runs the "evals" Hangfire queue)
#   worker   the ingestion Worker
#   mcp      the MCP server: the tools of the agents
#   migrate  applies the EF Core migrations as the migrator role, then exits

# ---- Build: the SDK image, never shipped ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Project files first: this restore layer stays cached until a package or a project reference changes.
COPY global.json Directory.Build.props Directory.Packages.props dotnet-tools.json .editorconfig ./
COPY src/Domain/TenantRag.Domain.csproj src/Domain/
COPY src/Application/TenantRag.Application.csproj src/Application/
COPY src/Infrastructure/TenantRag.Infrastructure.csproj src/Infrastructure/
COPY src/Api/TenantRag.Api.csproj src/Api/
COPY src/Worker/TenantRag.Worker.csproj src/Worker/
COPY src/McpServer/TenantRag.McpServer.csproj src/McpServer/
RUN dotnet restore src/Api/TenantRag.Api.csproj \
    && dotnet restore src/Worker/TenantRag.Worker.csproj \
    && dotnet restore src/McpServer/TenantRag.McpServer.csproj \
    && dotnet tool restore

# Then the code, which changes most often
COPY src/ src/

FROM build AS publish-api
RUN dotnet publish src/Api/TenantRag.Api.csproj -c Release --no-restore -o /out

FROM build AS publish-worker
RUN dotnet publish src/Worker/TenantRag.Worker.csproj -c Release --no-restore -o /out

FROM build AS publish-mcp
RUN dotnet publish src/McpServer/TenantRag.McpServer.csproj -c Release --no-restore -o /out

# A migrations bundle: one program that applies the migrations, no SDK needed to run it
FROM build AS bundle
RUN dotnet ef migrations bundle --project src/Infrastructure --startup-project src/Infrastructure \
    --configuration Release -o /out/efbundle

# ---- The images: the same small runtime base for all four, so Docker stores it once ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS api
WORKDIR /app
COPY --from=publish-api /out .
# Not root: the user the .NET images provide
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "TenantRag.Api.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS worker
WORKDIR /app
COPY --from=publish-worker /out .
USER $APP_UID
ENTRYPOINT ["dotnet", "TenantRag.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS mcp
WORKDIR /app
COPY --from=publish-mcp /out .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "TenantRag.McpServer.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS migrate
WORKDIR /app
COPY --from=bundle /out/efbundle .
USER $APP_UID
# The connection comes from TENANTRAG_MIGRATOR_CONNECTION (DesignTimeDbContextFactory), so the password
# is never on the command line
ENTRYPOINT ["./efbundle"]