# StartupPanel — TLS и ZIP

Уровень 3. TLS-пакет установки и формат ZIP-переноса (родитель —
[README.md](README.md); процесс старта — [03-startup-process.md](03-startup-process.md)).

## 1. Генерация TLS на .NET

Генератор — чистый управляемый .NET
(`System.Security.Cryptography.X509Certificates.CertificateRequest`, RSA).
Openssl/CLI и P/Invoke не используются. Конвенции `deploy/tls/gen.sh`
переносятся 1:1:

| Серт | Параметры |
|---|---|
| CA | CN `datacluster-install-ca`, RSA 4096, самоподписанный, 3650 дней |
| серверный | CN `etcdnode`, RSA 2048, 3650 дней, EKU `serverAuth`, keyUsage `digitalSignature,keyEncipherment`, SAN: DNS `etcdnode`, `etcd-seed`, `etcd-node-1..7`, `localhost`, `host.docker.internal`, IP `127.0.0.1` |
| клиентский | CN `seed`, RSA 2048, 3650 дней, EKU `clientAuth` (для mTLS `/api`; SAN нет — как `gen.sh`) |

Результат — `TlsPackage` в памяти: PEM-строки CA, серверного серта/ключа,
клиентского серта/ключа. Приватные ключи в логи панели не пишутся —
ни в `detail` шагов, ни в сообщения API.

## 2. Формат ZIP

Архив settings+сертификаты (перенос настроек панели между запусками):

```
settings.json        // параметры формы: {"network":"…","nodeCount":N,"tlsMode":"…","docker":{…}}
                     // docker — docker-подключение ([02-api.md](02-api.md) §2.1):
                     // {"connectionType":"unix|tcp|ssh","endpoint":"…","tls":{…}|null,"ssh":{…}|null}
tls/ca.pem           // PEM CA
tls/server.crt       // PEM серверного серта
tls/server.key       // PEM серверного ключа
tls/client.crt       // PEM клиентского серта
tls/client.key       // PEM клиентского ключа
```

- `settings.json` — ТОЛЬКО параметры формы (сеть, N, режим TLS,
  docker-подключение — [02-api.md](02-api.md) §2.1) в camelCase
  (как JSON API): `{"network":"…","nodeCount":N,"tlsMode":"…","docker":{…}}`;
  пороги/циклы/слепки в архив не пишутся (всегда дефолты канона).
- Импорт `settings.json` — РЕГИСТРОНЕЗАВИСИМЫЙ: архив со свойствами в
  любом регистре импортируется в свои значения (регистрозависимый разбор
  молча превратил бы канонический архив в дефолты).
- Export (`GET /api/export`) — всегда полный архив: `settings.json` + файлы
  сертов текущего пакета; если TLS-пакет ещё не готов — архив без каталога
  `tls/` (только `settings.json`).
- Import (`POST /api/import`): `settings.json` и каталог `tls/` ОБЯЗАТЕЛЬНЫ
  — десериализация/валидация (сеть непустая, N 1..7, docker-подключение —
  [02-api.md](02-api.md) §2.1) и парсинг всех 5 файлов сертов
  сертов, fail-fast при ошибке; режим становится `import` (нормализуется по
  факту `tls/` в архиве, значение `tlsMode` из `settings.json`
  игнорируется), материал кладётся в память. Архив без `tls/` — валидационная
  ошибка, импорт НЕ применяется (молчаливая генерация запрещена: старт в
  режиме `generate` затёр бы серты другой установки). Битый ZIP, битый JSON
  или неполный набор сертов — 400, импорт не применяется.
- PEM-файлы: `ca.pem` — сертификат CA; `server.crt`/`client.crt` —
  сертификаты; `server.key`/`client.key` — закрытые ключи (PEM).
