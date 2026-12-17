#!/bin/sh
# Entrypoint узла EtcdNode (arch/etcdnode/01-agent.md §1): гвард обязательных
# env + supervisord (nodaemon, PID 1). ETCD_ARGS формирует агент EtcdNodeSpecBuilder
# (managed) либо поставка (seed/внешние узлы).
set -eu
: "${ETCD_ARGS:?ETCD_ARGS is required (etcd flags: --name, peer/client URLs, --initial-cluster-state, ...)}"
mkdir -p /etcd-data /snapshots
exec /usr/bin/supervisord -c /etc/supervisor/supervisord.conf
