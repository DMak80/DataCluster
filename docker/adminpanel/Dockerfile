# Production-образ AdminPanel (arch/adminpanel/01-architecture.md §9):
# SPA собирается node-стадией, затем publish Api, runtime-слой содержит только
# артефакты. Образ локальный (datacluster/adminpanel:dev-prod-build) — в registry
# не кладётся.

FROM 192.168.0.1:5000/library/node:22-alpine AS frontend
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json frontend/.npmrc ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

FROM 192.168.0.1:5000/mcr.microsoft.com/dotnet/sdk:10.0 AS publish
WORKDIR /src
COPY src/ ./src/
RUN dotnet publish src/DataCluster.AdminPanel.Api/DataCluster.AdminPanel.Api.csproj -c Release -o /app --nologo

FROM 192.168.0.1:5000/mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=publish /app ./
COPY --from=frontend /src/src/DataCluster.AdminPanel.Api/wwwroot ./wwwroot
ENV ASPNETCORE_URLS=https://0.0.0.0:8080
EXPOSE 8080
USER app
HEALTHCHECK CMD curl -fk https://127.0.0.1:8080/api/healthz || exit 1
ENTRYPOINT ["dotnet", "/app/DataCluster.AdminPanel.Api.dll"]
