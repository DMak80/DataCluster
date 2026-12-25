# Образ ЛЮБОГО узла etcd-контура (managed etcd-node-<i>-<n>, seed etcd-seed,
# внешние etcd1/2/3; формат — arch/etcdnode/04-placement.md §2.1):
# etcd + supervisord + self-contained агент EtcdNode —
# ОДИН контейнер (arch/etcdnode/01-agent.md §1). Образ собирается на хосте
# из publish-вывода DataCluster.EtcdNode.App (включая ASP.NET Core runtime — mTLS API
# :8080); локальный образ, в registry не кладётся. Канонический образ etcd
# (quay.io/coreos/etcd:v3.5.21 через локальный registry) очищен от shell/apt —
# supervisord ставится в glibc-носитель (dotnet/runtime: Debian, тот же
# RID-мир linux-arm64/x64, что и publish агента); бинарники etcd/etcdctl/etcdutl
# копируются ИЗ канонического образа (Go-статик, версия etcd — канон). Сборка
# НА ХОСТЕ, в образ — ТОЛЬКО publish-вывод:
#   dotnet publish src/DataCluster.EtcdNode.App/DataCluster.EtcdNode.App.csproj -c Release -r <rid> --self-contained -o artifacts/etcdnode
#   docker build -f docker/etcdnode/Dockerfile \
#     --build-arg ETCDNODE_PUBLISH_DIR=artifacts/etcdnode -t datacluster/etcdnode:dev .
# В registry НЕ класть (локальный образ).

FROM 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21 AS etcd

# Носитель — тоже внешний образ локального registry (images.txt; единая
# адресация FROM-стадий — префикс 192.168.0.1:5000, как у etcd-стадии).
FROM 192.168.0.1:5000/mcr.microsoft.com/dotnet/runtime:11.0

RUN apt-get update \
    && apt-get install -y --no-install-recommends supervisor \
    && rm -rf /var/lib/apt/lists/*

# Канонический etcd (версия — внешний образ, прецедент pg_doorman COPY --from).
COPY --from=etcd /usr/local/bin/etcd /usr/local/bin/etcd
COPY --from=etcd /usr/local/bin/etcdctl /usr/local/bin/etcdctl
COPY --from=etcd /usr/local/bin/etcdutl /usr/local/bin/etcdutl

ARG ETCDNODE_PUBLISH_DIR=artifacts/etcdnode
COPY ${ETCDNODE_PUBLISH_DIR} /opt/etcdnode/
RUN chmod +x /opt/etcdnode/DataCluster.EtcdNode.App

COPY docker/etcdnode/supervisord.conf /etc/supervisor/supervisord.conf
COPY docker/etcdnode/entrypoint.sh /entrypoint.sh
RUN chmod +x /entrypoint.sh

# API :8080 — внутри сети контура, хост-публикация не требуется.
EXPOSE 2379 2380 8080

VOLUME ["/etcd-data", "/snapshots"]

CMD ["/entrypoint.sh"]
