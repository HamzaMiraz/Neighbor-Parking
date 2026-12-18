# NeighborParking — single image: Angular client served by the ASP.NET Core API.

# ---------- 1. Build the Angular client ----------
FROM node:24-alpine AS client
WORKDIR /src/client
ENV NG_CLI_ANALYTICS=false
COPY src/client/package.json src/client/package-lock.json src/client/.npmrc ./
RUN npm ci --no-audit --no-fund
COPY src/client/ ./
# angular.json writes to ../NeighborParking.Api/wwwroot
RUN npx ng build --configuration production

# ---------- 2. Build and publish the API ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY global.json nuget.config Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/NeighborParking.Api/NeighborParking.Api.csproj src/NeighborParking.Api/
RUN dotnet restore src/NeighborParking.Api/NeighborParking.Api.csproj
COPY src/NeighborParking.Api/ src/NeighborParking.Api/
COPY --from=client /src/NeighborParking.Api/wwwroot/ src/NeighborParking.Api/wwwroot/
RUN dotnet publish src/NeighborParking.Api/NeighborParking.Api.csproj -c Release -o /app --no-restore -p:UseAppHost=false

# ---------- 3. Runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0 \
    DOTNET_NOLOGO=1
COPY --from=api /app ./
# Built-in non-root user of the official .NET images.
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
  CMD ["dotnet", "NeighborParking.Api.dll", "healthcheck"]
ENTRYPOINT ["dotnet", "NeighborParking.Api.dll"]
