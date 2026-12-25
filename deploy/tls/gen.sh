#!/usr/bin/env bash
# Per-install API TLS-пакет DataCluster (arch/etcdnode/07-api.md §1):
# CA datacluster-install-ca; серверный серт server (etcdnode — один серт,
# SAN покрывает seed и managed-узлы), клиентский серт seed (clientAuth) для
# /api. Идемпотентен: при существующем ca.pem CA не пересоздаётся; серверный
# серт старых пакетов без DNS:host.docker.internal перегенерируется (CA жив).
# Ротация CA — вручную: rm ca.* и перезапуск. Файлы в git не попадают
# (deploy/tls/.gitignore).
set -euo pipefail
DIR="$(cd "$(dirname "$0")" && pwd)"
cd "$DIR"
SERVER_SAN="DNS:etcdnode,DNS:etcd-seed,DNS:localhost,DNS:host.docker.internal,IP:127.0.0.1"
DAYS=3650

if [ ! -f ca.pem ]; then
  openssl genrsa -out ca.key 4096 2>/dev/null
  openssl req -x509 -new -nodes -key ca.key -sha256 -days "$DAYS" \
    -subj "/CN=datacluster-install-ca" -out ca.pem
fi

issue() { # name cn eku san
  local name="$1" cn="$2" eku="$3" san="$4"
  openssl genrsa -out "$name.key" 2048 2>/dev/null
  openssl req -new -key "$name.key" -subj "/CN=$cn" -out "$name.csr"
  local ext="basicConstraints=CA:FALSE
keyUsage=digitalSignature,keyEncipherment
extendedKeyUsage=$eku"
  [ -n "$san" ] && ext="$ext
subjectAltName=$san"
  openssl x509 -req -in "$name.csr" -CA ca.pem -CAkey ca.key -CAcreateserial \
    -days "$DAYS" -sha256 -out "$name.crt" 2>/dev/null \
    -extfile <(printf '%s\n' "$ext")
  rm -f "$name.csr"
}

# Базовый SAN-набор (arch/etcdnode/00-etcd-contract.md §1): ядро + etcd-seed +
# localhost/host-gateway;managed-имена etcd-node-<i>-<n> добавляет лидер динамически
# до создания контейнера. Старый серт без DNS:host.docker.internal перегенерируем
# (CA жив; маркер есть в полном SERVER_SAN).
if [ ! -f server.crt ] || ! openssl x509 -in server.crt -noout -text 2>/dev/null | grep -q 'DNS:host.docker.internal'; then
  issue server etcdnode serverAuth "$SERVER_SAN"
fi

# Клиентский серт API (различимость в журналах сервера, независимый отзыв)
[ -f seed.crt ] || issue seed seed clientAuth ""

chmod 600 ca.key ./*.key
echo "✓ datacluster-install-ca TLS package: ca.pem, server.crt/server.key (etcdnode: etcd-seed, localhost, host.docker.internal), seed.crt/seed.key (clientAuth)"
