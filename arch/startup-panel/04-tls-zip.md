# StartupPanel — TLS и ZIP

Уровень 3. TLS-пакет установки и формат ZIP-переноса (родитель —
[README.md](README.md); процесс старта — [03-startup-process.md](03-startup-process.md)).

## 1. Генерация TLS на .NET

Генератор — чистый управляемый .NET
(`System.Security.Cryptography.X509Certificates.CertificateRequest`, RSA).
Openssl/CLI и P/Invoke не используются. Конвенции `deploy/tls/gen.sh`
переносятся 1:1:

| Серт/материал | Параметры |
|---|---|
| CA | CN `datacluster-install-ca`, RSA 4096, самоподписанный, 3650 дней |
| закрытый ключ CA | пара к CA `datacluster-install-ca` |
| серверный API-серт | CN `etcdnode`, RSA 2048, 3650 дней, EKU `serverAuth`, keyUsage `digitalSignature,keyEncipherment`; SAN — по [../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md) §1 |
| клиентский API-серт | CN `seed`, RSA 2048, 3650 дней, EKU `clientAuth` (для mTLS `/api`; SAN нет) |
| серт панели | самоподписанный, CN = хост docker-подключения, SAN = DNS-имя или IP хоста, Organization = имя docker-сети, EKU `serverAuth`, RSA 2048, 3650 дней |
| временный CA (бутстрап) | CN `datacluster-bootstrap-ca`, RSA 4096, самоподписанный, срок 1 день; генерируется КАЖДЫМ стартом; только в памяти прогона; в ZIP не входит; правила приёма seed — [../etcdnode/09](../etcdnode/09-api-sections.md) §4 |
| бутстрап-клиентский серт панели | подписывается временным CA; CN `seed`, EKU `clientAuth` (единственное место — [../etcdnode/09](../etcdnode/09-api-sections.md) §4), RSA 2048, срок 1 день; только в памяти прогона; в ZIP не входит |
| внутренний клиентский серт etcdnode (runtime, env seed) | подписывается install CA из `CaKeyPem`; CN `etcdnode`, EKU `clientAuth`, SAN нет, RSA 2048, срок 3650 дней; генерируется КАЖДЫМ стартом нового контура (включая `Import`), хранится только в памяти панели (runtime-пакет), в ZIP не входит; передаётся seed в env `ETCDNODE_API_TLS_CLIENT_CERT`/`ETCDNODE_API_TLS_CLIENT_KEY` |

Стартовый пакет содержит только ядро SAN-набора ([../etcdnode/00-etcd-contract.md](../etcdnode/00-etcd-contract.md)
§1) без предсказуемых managed-имён: случайные имена managed-узлов добавляются
в серт лидером EtcdNode при доводке состава.

Хост для серта панели:

| Способ подключения | Хост |
|---|---|
| `unix` | имя docker-хоста из `GET /info` (`Name`) |
| `tcp` | хост из endpoint (`tcp://host[:port]`) |
| `ssh` | хост из endpoint (`ssh://[user@]host[:port]`) |

Серт панели генерируется КАЖДЫМ стартом под текущий хост и в ZIP не входит:
перенос на другой хост не ломает SAN.

Результат — `TlsPackage` в памяти: PEM-строки CA и его закрытого ключа,
серверного серта/ключа, клиентского серта/ключа, серта/ключа панели
(`CaKeyPem`, `PanelCertPem`, `PanelKeyPem`). Приватные ключи — CA,
серверный, клиентский и панели — и пароль в логи панели не пишутся: ни в
`detail` шагов, ни в сообщения API. Временный CA и бутстрап-клиентский
серт — отдельная пара в памяти прогона (`BootstrapCaCertPem` — публичная
часть временного CA, `BootstrapCaKeyPem`, `BootstrapClientCertPem`,
`BootstrapClientKeyPem`); приватные ключи — в
логи не пишутся (общее правило §4 [01-module.md](01-module.md)).

Runtime-поля `TlsPackage` `InternalClientCertPem`/`InternalClientKeyPem`
(внутренний клиент CN `etcdnode`, подписан install CA) заполняются на
`tls-settings` методом `WithInternalClient`; в ZIP не сериализуются (в архиве
по-прежнему ровно `settings.json` + 6 файлов `tls/*`). Временный
бутстрап-материал панели очищается по завершении прогона (успех или ошибка);
в env seed передаются только `BootstrapCaCertPem`, серверный TLS
install-пакета и внутренний клиент CN `etcdnode`; `BootstrapCaKeyPem`,
`BootstrapClientCertPem`/`BootstrapClientKeyPem` остаются только у панели и в
seed не передаются.

## 2. Формат ZIP

Архив settings+сертификаты (перенос настроек панели между запусками):

```
settings.json        // параметры формы: {"network":"…","nodeCount":N,"tlsMode":"…","password":"…","etcdPassword":"…","docker":{…}}
                     // docker — docker-подключение ([02-api.md](02-api.md) §2.1):
                     // {"connectionType":"unix|tcp|ssh","endpoint":"…","tls":{…}|null,"ssh":{…}|null}
tls/ca.pem           // PEM CA
tls/ca.key           // PEM закрытого ключа CA
tls/server.crt       // PEM серверного серта
tls/server.key       // PEM серверного ключа
tls/client.crt       // PEM клиентского серта
tls/client.key       // PEM клиентского ключа
```

- `settings.json` — параметры формы (сеть, N, режим TLS, `password` в
  открытом тексте рядом с сетью, `etcdPassword` в открытом тексте (как `password`),
  docker-подключение —
  [02-api.md](02-api.md) §2.1) в camelCase
  (как JSON API): `{"network":"…","nodeCount":N,"tlsMode":"…","password":"…","etcdPassword":"…","docker":{…}}`;
  пороги/циклы/слепки в архив не пишутся (всегда дефолты канона).
- Импорт `settings.json` — РЕГИСТРОНЕЗАВИСИМЫЙ: архив со свойствами в
  любом регистре импортируется в свои значения (регистрозависимый разбор
  молча превратил бы канонический архив в дефолты).
- Export (`GET /api/export`) — всегда полный архив: `settings.json` + все 6
  файлов `tls/`; если TLS-пакет ещё не готов — архив без каталога `tls/`
  (только `settings.json`).
- Import (`POST /api/import`): `settings.json` и все 6 файлов `tls/*`
  (`ca.pem`, `ca.key`, `server.crt`, `server.key`, `client.crt`,
  `client.key`) ОБЯЗАТЕЛЬНЫ (временный CA в архив не входит и при импорте
  не требуется: генерируется заново на старте) — десериализация/валидация (сеть непустая,
  N 1..7, docker-подключение — [02-api.md](02-api.md) §2.1) и парсинг всех
  PEM-материалов, fail-fast при ошибке; без `tls/ca.key` — 400, импорт НЕ
  применяется: выпуск клиентских сертов невозможен. Режим становится
  `import` (нормализуется по факту полного `tls/`, значение `tlsMode` из
  `settings.json` игнорируется), материал кладётся в память. Битый ZIP,
  битый JSON или неполный набор — 400, импорт не применяется.
- `password` восстанавливается импортом как обычное поле формы; отсутствие
  пароля при старте нового контура делает шаг `tls-settings` неуспешным
  ([03-startup-process.md](03-startup-process.md) §3).
- `etcdPassword` импортируется как обычное поле формы; при старте НОВОГО
  контура его отсутствие делает шаг `tls-settings` неуспешным
  ([03-startup-process.md](03-startup-process.md) §3) — наравне с паролем
  контура.
- PEM-файлы: `ca.pem` — сертификат CA; `ca.key` — закрытый ключ CA;
  `server.crt`/`client.crt` — сертификаты; `server.key`/`client.key` —
  закрытые ключи (PEM). Серт и ключ панели в ZIP не входят.
