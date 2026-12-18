# Панель старта DataCluster (arch/startup-panel/05-deployment.md): сборка
# publish — НА ХОСТЕ, в образ — ТОЛЬКО артефакты (канон «сборка на хосте,
# в контейнер — артефакты»; sdk-стадий и копирования исходников нет).
# Сборка: dotnet publish src/DataCluster.StartupPanel.Api -c Release
#   -r <rid> --self-contained -o artifacts/e2e/startup-panel
#   docker build -f docker/startup-panel/Dockerfile \
#     --build-arg STARTUP_PANEL_PUBLISH_DIR=artifacts/e2e/startup-panel \
#     -t datacluster/startup-panel:dev .
# Образ ЛОКАЛЬНЫЙ (datacluster/startup-panel:dev) — В REGISTRY НЕ КЛАСТЬ.
# База — внешний образ локального registry (aspnet не нужен: publish
# self-contained включает ASP.NET Core runtime). Запуск от root — доступ
# к docker.sock.

FROM 192.168.0.1:5000/mcr.microsoft.com/dotnet/runtime:10.0

ARG STARTUP_PANEL_PUBLISH_DIR=artifacts/e2e/startup-panel
COPY ${STARTUP_PANEL_PUBLISH_DIR} /opt/startup-panel/
RUN chmod +x /opt/startup-panel/DataCluster.StartupPanel.Api

ENV ASPNETCORE_URLS=http://0.0.0.0:8080
EXPOSE 8080

WORKDIR /opt/startup-panel
ENTRYPOINT ["./DataCluster.StartupPanel.Api"]
