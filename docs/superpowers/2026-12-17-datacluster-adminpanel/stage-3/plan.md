# План этапа 3 — StartupPanel

Задача: «DataCluster: админ-панель etcd-контура и управляемые сервисы EtcdNode».
Спека: `docs/superpowers/2026-12-17-datacluster-adminpanel/spec.md` (§5.1–§5.8,
§7.1, §8 этап 3). Канон: `arch/startup-panel/01–05`,
`arch/etcdnode/00-etcd-contract.md` §1, §6.1, §7. Ветка/worktree:
`feat-datacluster-adminpanel` — `/Users/demakaev/ZCodeProject/DataCluster/.worktrees/feat-datacluster-adminpanel`.
Дата: 2026-12-19. Этап 3 — только код StartupPanel, минимальные docker-факты в
`DataCluster.Shared.Docker` и юнит-тесты. Канон не трогается.

## 0.1. Правки по ревью

Первый отчёт (`stage-3/review.md`) — 10 пунктов: 3 критичных, 2 высоких,
3 средних, 1 низкая, 1 NIT.

- **N1 (критично).** `TimeProvider? timeProvider = null`, внутри
  `_timeProvider ?? TimeProvider.System`.
- **N2 (критично).** В `BuildEnv` обязательные runtime-поля `CaKeyPem`,
  `PanelCertPem`, `PanelKeyPem` проходят явный null fail-fast и попадают в
  env только из ненулевых локалов.
- **N3 (критично).** Хэш и env seed'а собираются в `tls-settings`;
  `seed-create` использует готовый env, не собирает его заново; порядок
  проверяется.
- **N4 (высокая).** `DockerCheckTests.cs` включён в T5 и §6; ожидание
  `docker.ok=true` — два образа с `present` каждого.
- **N5 (высокая).** Ветви `already-running` расписаны до конца: полный
  предикат, ремонт при живых managed-узлах и нездоровой панели, обычный
  прогон при отсутствии/несовпадении узлов или лишнем seed, отказ ремонта
  без зачистки.
- **N6 (средняя).** Импорт ZIP полностью парсит сертификаты через X509 API
  и приватные ключи как RSA; добавлен тест «битый серт с корректным
  заголовком».
- **N7 (средняя).** Сводка T3 исправлена: `TlsGeneratorTests — 5`,
  `DockerHostResolverTests — 4`.
- **N8 (средняя).** Счётчик синхронизирован; после повторного ревью T5=5 и
  итог=65.
- **N9 (низкая).** Красная фаза теста пустого пароля описана как
  компиляционная; после заглушки `Validate() == null` проходит.
- **N10 (NIT).** Дубль `StartupRunState.cs` в списке объёма удалён; осталась
  одна строка с уточнением комментария 11 → 12.

### Правки по повторному ревью (`N8`, `N11–N25`)

Повторный отчёт — 16 пунктов: 2 критичных, 6 высоких, 6 средних, 2 низких.

- **N8 (средняя).** В T5 пять заявленных тестовых единиц; таблица §4
  синхронизирована. Итог пересчитан: 65.
- **N11 (критично).** Этап 3 не требует реального наличия
  `datacluster/adminpanel:dev`: образ собирается на этапе 4/5. В T11 нет
  `docker image inspect adminpanel`; в T5 образы покрыты юнит-фактом на
  fake docker (оба имени в списке).
- **N12 (критично).** T11 добавляет обязательную интеграционную серию
  `DataCluster.EtcdNode.IntegrationTests` на свежем Release с `--no-build`;
  ожидание 0 failed, 0 skipped.
- **N13 (высокая).** Существующие фикстуры обновляются явно: fake docker
  с двумя образами (T5), `SeedEnvTests.Tls` с тремя новыми PEM-полями
  (T6), `Valid()` с ненулевым `Password` при отдельном empty-password
  кейсе (T7).
- **N14 (высокая).** `AlreadyRunning_CompletesWithoutActions` обновлён
  до полного здорового контура; добавлен кейс «без панели предикат ложен».
- **N15 (высокая).** Inspect `adminpanel` 404 в T8 даёт
  `PanelHealthy=false`, а не исключение; другой отказ — Failed. В T9 404
  в ensure-ветви остаётся `ABSENT`.
- **N16 (средняя).** Fake получит `CreateHook(ContainerSpec spec,
  string name)` и список `CreateAttempts`; попытка фиксируется до возврата
  ошибки, чтобы тест видел env seed'а.
- **N17 (средняя).** Обычная ветвь `already-running` — явно
  `MarkOk(StepIds.AlreadyRunning, "не запущен")`; тест ассертит состояние
  `Ok` и detail.
- **N18 (средняя).** Добавлен юнит-ассерт: detail `tls-settings` не
  содержит `parameters.Password`; риск закрыт настоящим юнитом, а не grep.
- **N19 (низкая).** Фактический тест `MissingImage_FailsBeforeCreatingAnything`
  явно переименован/дополнен под `DockerCheck_MissingEtcdnode_...`.
- **N20 (низкая).** `StepIdsTests.cs` в T7 описан как создаваемый файл.
- **N21 (высокая).** Fake-семантика 404 inspect `adminpanel` вводится
  в зелёной фазе T8; T9 только использует её в ensure-ветви и не повторяет
  перенос фейка.
- **N22 (высокая).** `ImageCheckTests.cs` явно входит в T5; старые
  `ContainSingle`-ожидания обновляются на ровно два образа с фактическим
  `present`.
- **N23 (высокая).** Поведение «панель отсутствует при живых managed-узлах»
  переведено в ремонт-тест T9. В T8 остаётся только чистый предикат
  «панель отсутствует → ложен», без ассерта шага `already-running`.
- **N24 (средняя).** Нездоровая панель не переводит совпадающий живой
  контур в обычный прогон; обычный прогон — только нет/несовпадение
  managed-узлов или лишний seed.
- **N25 (средняя).** `FakeStartupDocker.DockerHostName` имеет дефолт
  `"docker-host"`; фикстуры T7 явно используют его для unix
  `GetHostInfoAsync`.

## 0. Цель, границы, критерий

**Цель этапа.** Реализовать по принятому канону:

1. поле `password`, его перенос в ZIP и расчёт хэша `$sha256$`;
2. закрытый ключ CA, самоподписанный HTTPS-серт панели и env seed;
3. список образов `datacluster/etcdnode:dev` + `datacluster/adminpanel:dev`;
4. 12 шагов старта с `panel-ready` после `managed-nodes`;
5. docker-факт `State.Health.Status` и предикат здорового контура;
6. ремонт панели в ветке `already-running` без зачистки живого контура;
7. own-only зачистку `adminpanel` при штатной ошибке;
8. обновление UI и юнит-тесты на fake docker.

**Входит:**

- `src/DataCluster.StartupPanel.Core/**`;
- `src/DataCluster.StartupPanel.Api/Program.cs` и `wwwroot/index.html`
  (только обновление общих текстов/комментариев; API-контракт endpoints не
  меняется);
- `src/DataCluster.Shared.Docker/Engine/{IDockerEngine.cs,DockerEngine.cs}`
  и адаптер фасада панели: только три docker-факта — `/info`, health
  контейнера, существование сети;
- `src/tests/DataCluster.StartupPanel.UnitTests/**`;
- `src/tests/DataCluster.Shared.Docker.UnitTests/**` — только тесты новых
  docker-фактов.

**Не входит:**

- правки `src/DataCluster.EtcdNode.*`; его интеграционные тесты только
  запускаются гейтом T11;
- перенос AdminPanel, авторизация, mTLS-клиент AdminPanel, SPA-сборка;
- приёмка §7.3 и интеграционные/docker-E2E тесты StartupPanel;
- `docker/**`, `deploy/**`, `dev-stand/**`, `src/tests/DataCluster.E2ePrepare/**`;
- сборка и реальная проверка наличия образа
  `datacluster/adminpanel:dev` — этап 4/5; этап 3 проверяет только оба
  имени на fake docker;
- `arch/**` и другие документы; правка численных бюджетов.

**Критерий достижения.** T1–T11 выполнены. Release-сборка решения зелёная;
юнит-серии `DataCluster.StartupPanel.UnitTests` и
`DataCluster.Shared.Docker.UnitTests` зелёные; `DataCluster.E2ePrepare`
зелёный; интеграционная серия `DataCluster.EtcdNode.IntegrationTests`
зелёная; файлы диффа не выходят за §6; `git status` чистый после коммитов; skipped=0 в юнитах и интеграции EtcdNode; `StartupDefaults` и численные бюджеты не изменены.

## 1. Таблица «пункт спеки/канона → задача»

| Пункт спеки/канона | Что именно покрывается | Задача |
|---|---|---|
| Спека §5.1; `02-api.md` §2; `03-startup-process.md` §3 `tls-settings` | `password`, PUT без обязательности, 400-ветка `tls-settings`, отсутствие использования при `already-running` | T2, T7 |
| Спека §5.1; `00-etcd-contract.md` §7 | хэш `$sha256$` от UTF-8 конкатенации пароля и сети; создание — в `tls-settings` | T2, T7 |
| Спека §5.2; `04-tls-zip.md` §1 | `CaKeyPem`, генерация самоподписанного серта панели, CN/SAN/O/EKU/RSA/срок, хост unix/tcp/ssh | T1, T3 |
| Спека §5.3; `00-etcd-contract.md` §7 | четыре новых env seed'а; сборка — в `tls-settings` | T6, T7 |
| Спека §5.4; `02-api.md` §2.2; `05-deployment.md` §3 | оба образа в списке и юнит-факт `docker-check`/`/api/check` на fake docker | T5, T11 |
| Спека §5.4; `03-startup-process.md` §3 | 12 шагов, `panel-ready` после `managed-nodes`, дедлайн `nodeBootSec`, опрос `scanIntervalSec` | T7 |
| Спека §5.5; `03-startup-process.md` §1–§3 | docker-факт health, предикат, ветви `already-running` и `verify` | T1, T8 |
| Спека §5.5; `00-etcd-contract.md` §6.1; `03-startup-process.md` §3 ветвь (б) | каноническая спека `adminpanel`, ensure/start/create/409, ожидание healthy, отказ без зачистки | T9 |
| Спека §5.6; `03-startup-process.md` §4 | own-only удаление `adminpanel` при штатной ошибке | T10 |
| Спека §5.7; `04-tls-zip.md` §2 | `password` в settings.json, `tls/ca.key`, импорт ровно шести TLS-файлов, отсутствие серта панели в ZIP | T4 |
| Спека §5.8 | канон уже обновлён этапом 1; документация не правится | не требуется |
| Спека §7.1 (панельные юниты); §7.4 | пароль, хэш, хост, SAN, ZIP, шаги, предикат, ремонт, зачистка; fake docker, без скипов | T1–T10 |
| Спека §8 этап 3 | Release-гейт, юниты, E2ePrepare, интеграция EtcdNode | T11 |
| UI `02-api.md` §4; `README.md` §2 | поле пароля, 12 шагов, два образа, сообщение ремонта | T7, T11 |

## 2. Фактическая точка старта и правила исполнения

- Текущий код имеет 11 шагов (`StepIds.All`), один образ, старый `TlsPackage`
  из пяти PEM-полей, не передаёт пароль и ключ CA в seed, а `already-running`
  считает здоровым контуром только наличие работающих managed-контейнеров.
- `DockerContainerInspect` не содержит health; движок не читает `GET /info`
  и не отвечает фактом существования сети. Названия задач ниже не меняют
  сигнатуры, ломающие `IDockerEngine`: host-info и network-exists добавляются
  отдельными интерфейсами, реализуемыми `DockerEngine`.
- `StartupOrchestrator` использует фиксированные `ThresholdsNodeBootSec = 100`
  и `LoopsScanIntervalSec = 5`. Добавляется только подстановка `TimeProvider`
  для детерминированных юнитов; сами значения не меняются.
- Сразу после принятия плана и до первой правки кода зафиксировать:
  `BaseCommit=$(git rev-parse HEAD)`. Работаем последовательно T1→T11.
- Каждая задача начинается с юнитов. Красная фаза — сначала компиляционная
  ошибка на новом имени/поле, после заглушки — падение первого поведенческого
  ассерта. Зелёная фаза минимальна и оставляет репозиторий собираемым.
- Юнит-тесты не используют реального docker и не создают контейнеров; тайминги
  ожидания не ускоряются и не укорачиваются. Для тестов таймаутов `TimeProvider`
  продвигается в условии/фейке, реальных ожиданий нет.
- Численные бюджеты, `arch/**`, `docs/**` (кроме этого каркасного плана и
  будущего `review.md`), EtcdNode и AdminPanel не правятся.

## 3. Задачи

### T1. Docker-факты для серта панели и здоровья

**Цель.** Дать панели управляемые факты: имя docker-хоста (`GET /info`),
существование сети, `State.Health.Status` контейнера.

**Файлы:**

- изменить `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs`;
- изменить `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs`;
- изменить `src/DataCluster.StartupPanel.Core/Docker/IStartupDocker.cs`;
- изменить `src/DataCluster.StartupPanel.Core/Docker/ContourDocker.cs`;
- создать
  `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/DockerEnginePanelFactsTests.cs`;
- изменить `src/tests/DataCluster.StartupPanel.UnitTests/FakeStartupDocker.cs`;
- изменить `src/tests/DataCluster.StartupPanel.UnitTests/PanelSelfStopTests.cs`.

**Точные шаги.**

1. Написать юниты. Красная фаза — компиляция падает на отсутствующих типах и
   методах. После заглушек падают:
   - `InspectContainer_MapsHealthStatus` (`healthy` → `HealthStatus`);
   - `InspectContainer_HealthMissing_IsNull`;
   - `GetHostInfo_200_ReturnsName`;
   - `GetHostInfo_500_IsFailed`;
   - `NetworkExists_200_ReturnsTrue`;
   - `NetworkExists_404_ReturnsFalse`;
   - `NetworkExists_500_IsFailed`.
2. В `Shared.Docker` добавить record `DockerHostInfo(string Name)` и два
   узких интерфейса по образцу `IDockerImageInspector`:

   ```csharp
   public interface IDockerHostInspector
   {
       Task<Result<DockerHostInfo>> GetHostInfoAsync(CancellationToken ct);
   }

   public interface IDockerNetworkInspector
   {
       Task<Result<bool>> NetworkExistsAsync(string name, CancellationToken ct);
   }
   ```

   `DockerEngine` реализует оба. `GET /info` читает `Name`. Существование сети
   проверяется `GET /networks/<name>`: 200 → `Success(true)`, 404 →
   `Success(false)`, другой отказ — `Failed`. Имя сети экранируется
   `Uri.EscapeDataString`.
3. В `DockerContainerInspect` добавить последнее опциональное поле
   `string? HealthStatus = null`; в `ContainerStateDto` добавить
   `Health.Status`, маппинг — в новое поле. Существующие конструкторы и
   тесты не ломаются.
4. `IStartupDocker` добавить `GetHostInfoAsync` и `NetworkExistsAsync`.
   `ContourDocker` держит ссылки на два новых интерфейса движка (cast при
   конструировании, `ApplicationException` при отсутствии реализации) и
   пробрасывает вызовы. `FakeStartupDocker` добавляет свойство
   `public string DockerHostName { get; set; } = "docker-host";` и
   реализует оба факта; `ContainerRecord` получает
   `string? HealthStatus = null`, инспект возвращает его.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --nologo --filter "FullyQualifiedName~DockerEnginePanelFactsTests"
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --nologo
```

Ожидается: первый фильтр — 7 passed, 0 failed, 0 skipped; StartupPanel — все
существующие тесты passed, 0 failed, 0 skipped.

---

### T2. Поле пароля и хэш

**Цель.** Добавить `password` в параметры/ZIP-модель, разрешить пустое
значение валидацией формы и посчитать канонический хэш.

**Файлы:**

- изменить `src/DataCluster.StartupPanel.Core/StartupParameters.cs`;
- создать `src/DataCluster.StartupPanel.Core/PasswordHasher.cs`;
- создать
  `src/tests/DataCluster.StartupPanel.UnitTests/PasswordHashTests.cs`;
- изменить
  `src/tests/DataCluster.StartupPanel.UnitTests/StartupParametersDefaultsTests.cs`.

**Точные шаги.**

1. Написать юниты. Красная фаза:
   - `Password_Default_IsEmpty_AndValidateAllowsIt` — красная фаза только
     компиляционная (`CS0117 Password`). После заглушки пустого поля
     `Validate() == null` проходит: отдельного поведенческого падения для
     допустимого пустого пароля нет, тест фиксирует поведение.
   - `Compute_UsesUtf8PasswordPlusNetwork` — падает `CS0246 PasswordHasher`;
     ожидается `$sha256$74b6e046c1dfe4111233e862d1b0d4ed02ee5f63fcec399a37475589be46aac8`
     для `password="secret"`, `network="dc-net"`;
   - `Compute_ChangesWithPasswordOrNetwork` — после заглушки падает, если
     разные входы дают один хэш;
   - `Compute_KeepsHexLowercaseAndPrefix` — падает на формате.
2. Добавить в `StartupParameters` свойство `public string Password { get; set; } = string.Empty;`
   с комментарием «только память панели; открытое значение — settings.json ZIP;
   в логи и detail не пишется». `Validate()` не добавляет требования пароля:
   пустое значение допустимо на `PUT /api/startup`.
3. Реализовать чистый `PasswordHasher.Compute(string password, string network)`:
   UTF-8-байты конкатенации `password + network` → `SHA256.HashData` →
   `$sha256$` + lowercase hex. Класс не имеет состояния и не пишет логов.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~PasswordHashTests|FullyQualifiedName~StartupParametersDefaultsTests"
```

Ожидается 4 passed в `PasswordHashTests` плюс существующие тесты дефолтов;
0 failed, 0 skipped.

---

### T3. TLS-пакет: ключ CA, серт панели и хост

**Цель.** Расширить пакет ключом CA, генерировать панельный серт под текущий
docker-хост и передавать это в `tls-settings`.

**Файлы:**

- изменить `src/DataCluster.StartupPanel.Core/Tls/TlsPackage.cs`;
- изменить `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs`;
- создать
  `src/DataCluster.StartupPanel.Core/Docker/DockerHostResolver.cs`;
- изменить `src/tests/DataCluster.StartupPanel.UnitTests/TlsGeneratorTests.cs`;
- создать
  `src/tests/DataCluster.StartupPanel.UnitTests/DockerHostResolverTests.cs`.

**Точные шаги.**

1. Изменить `TlsPackage`:

   ```csharp
   public sealed record TlsPackage(
       string CaPem,
       string ServerCertPem,
       string ServerKeyPem,
       string ClientCertPem,
       string ClientKeyPem,
       string? CaKeyPem = null,
       string? PanelCertPem = null,
       string? PanelKeyPem = null);
   ```

   `CaKeyPem` обязателен для runtime-пакета; `Panel*` заполняется в
   `tls-settings` и не входит в ZIP. Обновить все текущие вызовы конструктора.

2. Написать юниты. Красная фаза:
   - `Generate_ContainsCaPrivateKey` — падает на `CaKeyPem.Should().Contain("PRIVATE KEY")`;
   - `WithPanelCertificate_DnsHost_UsesCanonicalSubjectSanOrgEkuAndRsa2048`;
   - `WithPanelCertificate_IpHost_PutsIpSan`;
   - `WithPanelCertificate_IsSelfSigned`;
   - `WithPanelCertificate_GeneratesFreshCertificate` — два вызова дают разные
     serial;
   - `Resolve_Unix_UsesDockerHostName`;
   - `Resolve_Unix_MissingHostName_Fails`;
   - `Resolve_Tcp_UsesEndpointHost`;
   - `Resolve_Ssh_UsesEndpointHostWithoutUserOrPort`.

3. Реализовать:

   - `TlsGenerator.Generate()` экспортирует ключ CA пары через
     `ExportPkcs8PrivateKeyPem()` в `CaKeyPem`; панельные поля остаются null;
   - `TlsGenerator.WithPanelCertificate(TlsPackage tls, string host,
     string network)` возвращает новый `TlsPackage`. Серт панели — RSA 2048,
     3650 дней, `notBefore = UtcNow.AddDays(-1)`, `notAfter = UtcNow.AddDays(3650)`,
     самоподписанный, EKU `serverAuth`; subject строится
     `X500DistinguishedNameBuilder`: CN = host, O = network. SAN: если
     `IPAddress.TryParse(host)` — IP, иначе DNS. PEM серта —
     `ExportCertificatePem()`, ключ — `ExportPkcs8PrivateKeyPem()`;
   - `DockerHostResolver.ResolveAsync(IStartupDocker docker, DockerSettings
     settings, CancellationToken ct)`: `unix` → `GetHostInfoAsync`; пустой
     `Name` или ошибка — `ApplicationException("не удалось получить имя docker-хоста")`;
     `tcp`/`ssh` → `EndpointScheme.Parse(settings.Endpoint).Host` (для ssh —
     уже без `user@` и порта).

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~TlsGeneratorTests|FullyQualifiedName~DockerHostResolverTests"
```

Ожидается существующие TLS-тесты плюс 9 новых passed; 0 failed, 0 skipped.

---

### T4. ZIP версии с паролем и шестью TLS-файлами

**Цель.** Переносить `password` и `tls/ca.key`, требовать полный набор и не
включать серт панели.

**Файлы:**

- изменить `src/DataCluster.StartupPanel.Core/Zip/StartupZipCodec.cs`;
- изменить
  `src/tests/DataCluster.StartupPanel.UnitTests/StartupZipCodecTests.cs`.

**Точные шаги.**

1. Обновить тесты. Красная фаза:
   - `Export_SixTlsFiles_AndNoPanelCertificate` — текущий экспорт не создаёт
     `tls/ca.key`;
   - `Roundtrip_KeepsPasswordAndCaKey` — компиляция/ассерт на расширенном
     `TlsPackage`; этот же тест проверяет `password` в `settings.json` и
     `tls/ca.key` после импорта;
   - `Import_WithoutCaKey_IsRejected` — текущий импорт принимает архив без
     `ca.key`;
   - `Import_InvalidPrivateKey_IsRejected` — текущий импорт не проверяет
     приватные PEM;
   - `Import_OldFiveFileArchive_IsRejected`;
   - `Import_CorruptCertificateWithPemHeader_IsRejected` — тело серта битое,
     PEM-заголовок корректный; импорт не применяется.
   Обновить существующие `TlsPackage`-фикстуры.
2. Реализовать:

   - `Export` всегда пишет `settings.json` (с `password` — стандартная
     camelCase-сериализация) и при готовом пакете ровно шесть файлов:
     `tls/ca.pem`, `tls/ca.key`, `tls/server.crt`, `tls/server.key`,
     `tls/client.crt`, `tls/client.key`. `PanelCertPem`/`PanelKeyPem` в архив
     не пишутся;
   - `Import` требует все шесть файлов; отсутствие любого —
     `ApplicationException` «В архиве нет <path> — импорт не применяется»;
   - сертификаты `ca.pem`, `server.crt`, `client.crt` полностью парсятся
     управляемым X509-API (после удаления PEM-маркеров —
     `X509CertificateLoader.LoadCertificate`); корректный заголовок с битым
     телом даёт `ApplicationException`;
   - `ca.key`, `server.key`, `client.key` полностью проверяются как
     приватный RSA-ключ: PEM `BEGIN PRIVATE KEY`/`BEGIN RSA PRIVATE KEY`
     и `RSA.Create().ImportFromPem`; не-RSA/битый ключ —
     `ApplicationException`; материал кладётся в расширенный `TlsPackage` с
     `CaKeyPem`, без панельного материала;
   - `password` сохраняется как обычное поле формы, регистронезависимый
     разбор JSON и fail-fast валидация параметров сохраняются.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~StartupZipCodecTests"
```

Ожидается все тесты класса passed, 0 failed, 0 skipped.

---

### T5. Два образа в проверке и docker-check

**Цель.** Требовать оба образа контура на шаге `docker-check` и показывать их
в API/UI-данных.

**Файлы:**

- изменить `src/DataCluster.StartupPanel.Core/Images/SystemImages.cs`;
- изменить `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`;
- изменить `src/tests/DataCluster.StartupPanel.UnitTests/DockerCheckTests.cs`;
- изменить `src/tests/DataCluster.StartupPanel.UnitTests/ImageCheckTests.cs`;
- изменить
  `src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs`.

**Точные шаги.**

1. Написать юниты — 5 единиц. Обновить существующую фикстуру fake docker
   (`Build()` и `FakeStartupDocker`) так, чтобы базовые сценарии содержали
   оба образа; каждый негативный тест явно удаляет из `Images` только
   целевой образ. Красная фаза:
   - `List_ContainsEtcdNodeAndAdminpanel` — красная: текущий список содержит
     только etcdnode; зелёная — оба образа в каноническом порядке;
   - `Check_ReportsBothImages` — fake содержит только etcdnode, второй
     present=false;
   - обновление существующего
     `DockerCheckTests.Run_DockerOk_ReturnsImages`: при `docker.ok=true`
     ожидается ровно два результата — `datacluster/etcdnode:dev` и
     `datacluster/adminpanel:dev`, каждый с фактическим `present`;
   - обновление существующих `ImageCheckTests`: удалить/заменить все
     `ContainSingle()`-ожидания; при успешном списке — ровно два имени
     (`etcdnode`, `adminpanel`) и `present` каждого, при отсутствующем
     одном — этот образ `present=false`;
   - `DockerCheck_MissingAdminpanel_FailsBeforeCreatingAnything` — красная:
     прогон не падает и начинает создавать сеть; зелёная: `docker-check`
     Failed до сети/контейнеров;
   - фактический существующий тест
     `MissingImage_FailsBeforeCreatingAnything` в
     `StartupOrchestratorTests` переименовать/дополнить в
     `DockerCheck_MissingEtcdnode_FailsBeforeCreatingAnything`; добавить
     ассерты, что не создано ни сети, ни контейнеров.
2. Добавить в `SystemImageList` второй элемент
   `new("datacluster/adminpanel:dev", ImageOrigins.Local)` (порядок: etcdnode,
   adminpanel).
3. `DockerCheckAsync` проверяет оба образа. `Ok` — если `All(c => c.Present)`;
   отсутствие любого — `ApplicationException` с именами отсутствующих
   образов и подсказкой E2ePrepare. Деталь успеха —
   `образы datacluster/etcdnode:dev, datacluster/adminpanel:dev на месте`.
4. `/api/images` и `/api/check` остаются на том же списке, поэтому их контракт
   обновляется без изменений кода в `Program.cs`, кроме комментария, если он
   остался про один образ. Обновления `ImageCheckTests` — переработка
   существующих ожиданий, а не новая тестовая единица в счётчике T5.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~DockerCheckTests|FullyQualifiedName~ImageCheckTests|FullyQualifiedName~StartupOrchestratorTests"
```

Ожидается 5 заявленных тестовых единиц passed, 0 failed, 0 skipped.

---

### T6. Env seed'а: пароль-хэш, ключ CA и TLS панели

**Цель.** Передать seed'у все новые ключи и не раскрыть пароль.

**Файлы:**

- изменить `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs`;
- изменить `src/tests/DataCluster.StartupPanel.UnitTests/SeedEnvTests.cs`.

**Точные шаги.**

1. Обновить тесты. Существующая фикстура `SeedEnvTests.Tls` получает
   ненулевые `CaKeyPem`, `PanelCertPem`, `PanelKeyPem`; без них тесты
   runtime-обязательств не имеют смысла. Красная фаза:
   - `Env_ContainsPasswordHash` — ожидается
     `ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH` от `PasswordHasher`;
   - `Env_DoesNotContainPlainPassword`;
   - `Env_ContainsCaKeyAndPanelTls` — три новых ключа
     `ETCDNODE_API_TLS_CLIENT_CA_KEY`,
     `ETCDNODE_ADMINPANEL__TLS__CERT`, `ETCDNODE_ADMINPANEL__TLS__KEY`;
   - `Spec_HasNoHostPorts_HasSocketAndContourNetwork` обновляется для нового
     `TlsPackage`, но все прежние docker-инварианты сохраняются.
2. `BuildEnv(parameters, tls)` перед записью новых значений выполняет
   null fail-fast обязательных runtime-полей и присваивает только ненулевые
   локалы:

   ```csharp
   var caKeyPem = tls.CaKeyPem
       ?? throw new ApplicationException("TLS runtime package incomplete: CaKeyPem is missing");
   var panelCertPem = tls.PanelCertPem
       ?? throw new ApplicationException("TLS runtime package incomplete: PanelCertPem is missing");
   var panelKeyPem = tls.PanelKeyPem
       ?? throw new ApplicationException("TLS runtime package incomplete: PanelKeyPem is missing");
   ```

   Затем добавляет ровно:

   ```text
   ETCDNODE_API_TLS_CLIENT_CA_KEY            = caKeyPem
   ETCDNODE_ADMINPANEL__AUTH__PASSWORD_HASH  = PasswordHasher.Compute(parameters.Password, parameters.Network)
   ETCDNODE_ADMINPANEL__TLS__CERT            = panelCertPem
   ETCDNODE_ADMINPANEL__TLS__KEY             = panelKeyPem
   ```

   Значения проходят только как env; `detail`, `lastError` и логи их не
   получают. Вызов `BuildEnv` остаётся чистой функцией; место вызова — шаг
   `tls-settings` (T7). Спека контейнера seed'а остаётся без host-портов,
   с сетью формы, docker.sock и временными томами.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~SeedEnvTests"
```

Ожидается все тесты класса passed, 0 failed, 0 skipped.

---

### T7. 12 шагов и `panel-ready`

**Цель.** Перевести доску и автомат на 12 шагов; добавить ожидание Running +
healthy `adminpanel` после `managed-nodes`.

**Файлы:**

- изменить `src/DataCluster.StartupPanel.Core/State/StepIds.cs`;
- изменить `src/DataCluster.StartupPanel.Core/State/StartupRunState.cs`
  (только комментарий 11 → 12);
- изменить `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs`;
- изменить `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`;
- создать
  `src/tests/DataCluster.StartupPanel.UnitTests/StepIdsTests.cs`;
- изменить
  `src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs`;
- изменить `src/tests/DataCluster.StartupPanel.UnitTests/FakeStartupDocker.cs`.

**Точные шаги.**

1. Написать юниты — 7 единиц. Существующая фикстура `Valid()` в
   `StartupOrchestratorTests` обновляется ненулевым `Password`; допустимый
   пустой пароль остаётся отдельным тестовым кейсом. `FakeStartupDocker`
   в T7 использует дефолт `DockerHostName = "docker-host"` (T1), поэтому
   unix-подключение `GetHostInfoAsync` детерминированно возвращает это
   имя. Красная фаза:
   - `StepIds_All_MatchesTwelveStepCanon` — список из 11 элементов и нет
     `panel-ready`;
   - `HappyPath_CompletesWithAllTwelveStepsOk` — доска из 11 шагов и падение
     на отсутствии `panel-ready`;
   - `TlsSettings_EmptyPassword_FailsWithDetailPasswordRequired`;
   - `TlsSettings_DetailDoesNotContainPassword` — detail шага не содержит
     `parameters.Password`;
   - `TlsSettings_FillsRuntimePackageAndSeedEnv` —
     `CreateHook(ContainerSpec spec, string name)` ловит env seed'а на
     `seed-create` и обрывает прогон. Красная: `tls-settings` не готовит
     runtime/env. Зелёная: `tls-settings` Ok, `seed-create` Failed по
     обрыву, сохранённый runtime-пакет полон, пойманный env совпадает с
     переданным в `BuildSpec` перегрузкой;
   - `PanelReady_WaitsForRunningHealthyPanel` — fake поднимает adminpanel
     Running + healthy; текущая машина не опрашивает панель;
   - `PanelReady_Timeout_FailsRun` — fake держит `created`/unhealthy и через
     `FakeTimeProvider` переводит время за 101 с; прогон падает и выполняет
     штатную зачистку.
2. Добавить `StepIds.PanelReady = "panel-ready"` между `ManagedNodes` и
   `SeedExit`; `All` становится 12 элементов; заголовок — «Готовность adminpanel».
   Комментарий класса меняется с 11 на 12.
3. В `StartupOrchestrator`:
   - добавить необязательный `TimeProvider? timeProvider = null`; внутри
     оркестратора использовать `_timeProvider ?? TimeProvider.System`.
     `WaitUntilAsync` берёт время из этого провайдера; значение дедлайна и
     интервала остаются `ThresholdsNodeBootSec` и `LoopsScanIntervalSec`;
   - добавить поле `IReadOnlyDictionary<string, string>? _seedEnv`;
   - в `TlsSettingsAsync` при пустом `parameters.Password` бросать
     `ApplicationException("пароль обязателен")` до генерации/import TLS;
     для Generate и Import резолвить хост docker-подключения, вызывать
     `TlsGenerator.WithPanelCertificate(tls, host, parameters.Network)`,
     сохранить runtime-пакет через `_store.SetTls` и вызвать
     `SeedSpecBuilder.BuildEnv(parameters, runtimeTls)` — результат
     `_seedEnv`. В detail писать только режим TLS и N, без пароля, env и
     PEM;
   - `SeedCreateAsync` обязан использовать готовый `_seedEnv`:
     `SeedSpecBuilder.BuildSpec(parameters, tls, _seedEnv ?? throw ...)`;
     сборка env на шаге `seed-create` запрещена. Добавить перегрузку
     `BuildSpec(..., IReadOnlyDictionary<string, string> env)`, которая не
     вызывает `BuildEnv`; прежний API не используется оркестратором;
   - вызвать `PanelReadyAsync` после `ManagedNodesAsync` и до `SeedExitAsync`;
   - `PanelReadyAsync` листит/инспектирует `adminpanel` и ждёт факт
     `Running == true && HealthStatus == "healthy"`. Успех —
     `Ok("adminpanel Running, health healthy")`. Истечение —
     `ApplicationException("adminpanel не стала healthy за 100 с")`;
   - `FakeStartupDocker` в сценарии старта seed'а поднимает managed-узлы и
     добавляет `adminpanel` в сети формы с состоянием `running`,
     `HealthStatus = "healthy"`; тем самым имитируется лидер EtcdNode. Он
     остаётся фейком docker-фактов, а не логики etcd. Сигнатура фикстуры —
     `CreateHook(ContainerSpec spec, string name)`; новый список
     `CreateAttempts` пополняется парой `(spec, name)` **до** вызова hook и
     до возврата ошибки, поэтому тест на обрыве `seed-create` видит env
     спеки. `Created` по-прежнему содержит только успешные создания.
4. UI-таблица шагов заполняется из API, поэтому её количество обновляется
   автоматически; комментарий панели в HTML меняется в T11.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~StepIdsTests|FullyQualifiedName~StartupOrchestratorTests"
```

Ожидается 7 заявленных тестовых единиц passed, 0 failed, 0 skipped.

---

### T8. Предикат здорового контура

**Цель.** Ввести один docker-предикат для `already-running` и `verify`: сеть
есть, ровно N работающих managed-узлов, seed отсутствует, `adminpanel`
Running + healthy.

**Файлы:**

- создать `src/DataCluster.StartupPanel.Core/Docker/ContourHealth.cs`;
- изменить `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`;
- создать
  `src/tests/DataCluster.StartupPanel.UnitTests/ContourHealthTests.cs`;
- изменить
  `src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs`;
- изменить `src/tests/DataCluster.StartupPanel.UnitTests/FakeStartupDocker.cs`.

**Точные шаги.**

1. Написать юниты. Красная фаза:
   - `HealthyContour_IsTrue` — сеть, N узлов, seed нет, панель healthy;
   - `MissingNetwork_IsFalse`;
   - `WrongManagedCount_IsFalse`;
   - `SeedPresent_IsFalse`;
   - `PanelNotRunningOrUnhealthy_IsFalse` — в том числе панель
     отсутствует (`inspect` 404), но тест проверяет только чистый факт
     предиката;
   - `InspectAdminpanel_404_IsPanelHealthyFalse` — 404 inspect не
     выбрасывает исключение;
   - `Verify_FailsOnPanelFact`;
   - обновление существующего `AlreadyRunning_CompletesWithoutActions`:
     полный здоровый контур — сеть, N managed-узлов, seed отсутствует,
     adminpanel Running + healthy; шаги 3–12 остаются Pending;
   - `AlreadyRunning_NodeCountMismatch_IsNotAlreadyRunning`;
   - `AlreadyRunning_SeedPresent_IsNotAlreadyRunning`.
2. Реализовать чистый фасад:

   ```csharp
   public sealed record ContourHealthResult(
       bool NetworkExists, int RunningNodes, bool SeedAbsent, bool PanelHealthy);

   public static class ContourHealth
   {
       public static async Task<ContourHealthResult> CheckAsync(
           IStartupDocker docker, string network, int nodeCount, CancellationToken ct);
   }
   ```

   В зелёной фазе T8 обновить `FakeStartupDocker`: отсутствующий
   `adminpanel` возвращает inspect-результат `DockerHttpException` 404 как
   штатный docker-факт отсутствия, без обобщённой ошибки контура; эта
   семантика существует с T8, а не с T9. `ContourHealth` трактует 404 как
   `PanelHealthy=false`. Любой другой отказ вызова — исключение с
   `network=<имя>`, `nodes`, `seed` или `panel` в тексте; это переводит
   шаг в `Failed` штатно.
3. `AlreadyRunningAsync` сначала вычисляет предикат. При полном `true` —
   `CompleteAlreadyRunning("Контур уже запущен — действий не требуется")`.
   Для кейса отсутствия панели тесты ассертят только
   `CheckAsync(...).PanelHealthy == false` и не ассертят состояние/detail
   шага `already-running`: введение ремонт-ветви закрепляется в T9.
   `VerifyAsync` использует тот же предикат и при отказе пишет, какой
   docker-факт не выполнен: сеть/число узлов/seed/панель. Текущий вызов
   `RunningManagedAsync` остаётся только внутри предиката.
4. `HappyPath_CompletesWithAllTwelveStepsOk` обновляется: после `panel-ready`
   `verify` требует сеть, N узлов, отсутствие seed и healthy панель.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~ContourHealthTests|FullyQualifiedName~StartupOrchestratorTests"
```

Ожидается 10 заявленных тестовых единиц passed, 0 failed, 0 skipped;
фейк уже поддерживает 404 inspect `adminpanel`.

---

### T9. Ремонт `adminpanel` при живых узлах

**Цель.** В ветке `already-running` поднять нездоровую панель канонической
спекой, дождаться healthy и не зачищать живой контур при неудаче.

**Файлы:**

- создать
  `src/DataCluster.StartupPanel.Core/Docker/AdminPanelSpecBuilder.cs`;
- изменить `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`;
- создать
  `src/tests/DataCluster.StartupPanel.UnitTests/AdminPanelRepairTests.cs`;
- изменить
  `src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs`;
- изменить `src/tests/DataCluster.StartupPanel.UnitTests/FakeStartupDocker.cs`.

**Точные шаги.**

1. Написать юниты. Красная фаза:
   - `PanelMissing_IsCreatedWithCanonicalSpec_AndRunCompletes`;
   - `PanelStopped_IsStarted_AndRunCompletes`;
   - `AlreadyRunning_WithoutPanel_StartsPanelAndWaitsHealthy` — все
     прочие факты healthy, панель отсутствует; оркестратор выполняет
     ensure/start и ждёт healthy; при недоступном здоровье — Failed без
     зачистки;
   - `PanelStart_Idempotent304_IsSuccess`;
   - `PanelCreateConflict409_IsSuccess`;
   - `PanelRepair_Success_DetailAlreadyRunning`;
   - `PanelRepairTimeout_FailsWithoutCleanup`;
   - `PanelRepairDockerError_FailsWithoutCleanup`;
   - `RepairFailure_KeepsManagedNodesAndNetwork`;
2. Реализовать `AdminPanelSpecBuilder`:

   - `Name = "adminpanel"`;
   - image `datacluster/adminpanel:dev`;
   - `Ports = [new PortMap(8080, 7080)]`;
   - `Hostname = Name`, `NetworkAliases = [Name]`, `Network = parameters.Network`;
   - `Env` — только `ADMINPANEL_ETCD__ENDPOINTS__0..N-1 =
     http://etcd-node-<k>:2379` для k=1..N; TLS и хэш панель читает из etcd,
     в env не передаются;
   - `RestartPolicy = "unless-stopped"`;
   - тома и `Binds` не задаются.
3. В `StartupOrchestrator` закрепить переход `AlreadyRunningAsync`:

   - полный предикат (`NetworkExists && RunningNodes == nodeCount &&
     SeedAbsent && PanelHealthy`) →
     `CompleteAlreadyRunning("Контур уже запущен — действий не требуется")`,
     шаги 3–12 не исполняются;
   - ремонт (`NetworkExists && RunningNodes == nodeCount && SeedAbsent &&
     !PanelHealthy`) → `EnsurePanelAsync(docker, parameters)` и ожидание
     docker-health `healthy` в бюджете `nodeBootSec` с опросом
     `scanIntervalSec`; успех —
     `CompleteAlreadyRunning("уже запущено — adminpanel восстановлена")`;
     неудача — `PanelRepairFailedException`, `MarkFailed` и `return` без
     зачистки;
   - обычный прогон — только если managed-узлов нет или их число не
     равно N, либо `SeedAbsent == false` (в том числе при лишнем
     `etcd-seed`); нездоровая панель сама не переводит совпадающий живой
     контур в обычный прогон. Метод делает
     `MarkOk(StepIds.AlreadyRunning, "не запущен")`; управление передаётся
     шагу `cleanup-repeat`; тест ассертит `Ok` и detail;
   - inspect по имени `adminpanel`; 404
     (`DockerHttpException.StatusCode == 404`) — `ABSENT` в ensure-ветви;
     другой отказ — ремонт Failed;
   - `ABSENT` → `CreateContainerAsync`; 409 «already exists» — успех;
   - затем `StartContainerAsync` (304 — успех) и `WaitUntilAsync` health;
   - удалять/пересоздавать контейнер при дрифте запрещено: ветвь ремонта
     только ensure/start по канону.

4. В `RunAsync` обработать `PanelRepairFailedException` отдельным `catch`
   до общего catch: `MarkFailed(StepIds.AlreadyRunning, detail)`, возврат без
   `ContourCleanup`; общий catch с зачисткой для этой ветви не вызывается.
5. Использовать фейк из T8: absent-inspect `adminpanel` уже возвращает
   `DockerHttpException` 404, а ensure-ветвь переводит этот 404 в `ABSENT`.
   Дополнительные правки фикстуры только для ремонта: сигнатура
   `CreateHook(ContainerSpec spec, string name)` и список `CreateAttempts`
   позволяют вызвать 409/ошибку после фиксации попытки; `StartHook` умеет
   304/ошибку; `PanelWaitInspectHook` позволяет в юните таймаута сдвинуть
   `FakeTimeProvider` за 101 с без реальной задержки.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~AdminPanelRepairTests|FullyQualifiedName~StartupOrchestratorTests"
```

Ожидается 9 заявленных тестовых единиц passed, 0 failed, 0 skipped.

---

### T10. Зачистка `adminpanel`

**Цель.** При штатной ошибке удаления добавить контейнер панели в own-only
зачистку, при неудаче ремонта — не удалять живой контур.

**Файлы:**

- изменить `src/DataCluster.StartupPanel.Core/Docker/ContourCleanup.cs`;
- создать
  `src/tests/DataCluster.StartupPanel.UnitTests/ContourCleanupTests.cs`;
- изменить
  `src/tests/DataCluster.StartupPanel.UnitTests/StartupOrchestratorTests.cs`.

**Точные шаги.**

1. Написать юниты. Красная фаза:
   - `Cleanup_RemovesAdminpanel_OwnOnly`;
   - `Cleanup_MissingAdminpanel_404IsSuccess`;
   - `StepFailure_RemovesAdminpanelWithOtherObjects`;
   - `RepairFailure_DoesNotCallCleanup` (усиливает тесты T9);
   - `Cleanup_KeepsOtherContainers` — чужой контейнер остаётся.
2. `ContourCleanup.RunAsync` после контейнеров `etcd-node-*`/`etcd-seed`
   вызывает `RemoveContainerAsync(AdminPanelSpecBuilder.Name, force: true)`.
   404 — успех за счёт docker-семантики. Порядок остаётся: контейнеры →
   тома → сеть. `adminpanel` не листится по префиксу и удаляется по точному
   имени.
3. Проверить, что ветвь ремонта не попадает в общий catch: общая зачистка
   не вызывается, поэтому managed-узлы, сеть и `adminpanel` сохраняются.

**Проверка.**

```bash
DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --nologo --filter "FullyQualifiedName~ContourCleanupTests|FullyQualifiedName~StartupOrchestratorTests"
```

Ожидается все тесты классов passed, 0 failed, 0 skipped.

---

### T11. UI и финальный Release-гейт

**Цель.** Показать оператору поле пароля, два образа, 12 шагов и сообщение
ремонта; прогнать обязательные гейты и зафиксировать объём.

**Файлы:**

- изменить `src/DataCluster.StartupPanel.Api/wwwroot/index.html`;
- изменить `src/DataCluster.StartupPanel.Api/Program.cs` — только комментарии
  `11 шагов` → `12 шагов`, если остались;
- создать артефакты гейта в `/tmp/datacluster-stage3-gate.log`.

**Точные шаги.**

1. UI:
   - добавить в «Параметры старта» поле `<input id="password" type="password">`
     с подписью «Пароль панели»; при загрузке заполнять `p.password`, при
     сохранении включать `password` в payload; пустое значение сохраняется;
   - обновить текст секции «Образы»: оба образа `datacluster/etcdnode:dev`
     и `datacluster/adminpanel:dev`, отсутствие любого блокирует старт;
   - обновить подсказку шагов и заголовок описания на 12 шагов;
   - явно вывести `step.detail` шага `already-running` — текущий рендер уже
     делает это, но тест-проверка текста должна убедиться, что
     «уже запущено — adminpanel восстановлена» виден в `detail` без правки
     логики UI;
   - пароль не отображается открытым текстом в HTML (`type="password"`),
     ZIP Export/Import остаются обычными кнопками.
2. Release-сборка:

   ```bash
   DOTNET_CLI_UI_LANGUAGE=en dotnet build src/DataCluster.slnx -c Release --nologo
   ```

   Ожидается код 0, 0 предупреждений как ошибок.
3. Юнит-гейты только с `--no-build`:

   ```bash
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.StartupPanel.UnitTests -c Release --no-build --nologo
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.Shared.Docker.UnitTests -c Release --no-build --nologo
   ```

   Ожидается все tests passed, 0 failed, 0 skipped.
4. Подготовка статики:

   ```bash
   DOTNET_CLI_UI_LANGUAGE=en dotnet run --project src/tests/DataCluster.E2ePrepare -c Release
   ```

   Ожидается `[PHASE] e2e-prepare: done` и код 0. Образ `adminpanel` не
   собирается и его реальное наличие не проверяется на этапе 3.
5. Интеграционная серия EtcdNode на свежем Release, только с `--no-build`
   после Release-сборки и юнитов (правка Shared.Docker):

   ```bash
   DOTNET_CLI_UI_LANGUAGE=en dotnet test src/tests/DataCluster.EtcdNode.IntegrationTests -c Release --no-build --nologo
   ```

   Ожидается 0 failed, 0 skipped. Провал — обязательная остановка и разбор:
   Shared.Docker не должен ломать существующий контур EtcdNode.
6. Гейты правил:

   - скипов нет:
     `grep -R -nE '\[Fact\(Skip|\[Theory\(Skip|Skip\s*=' src/tests/DataCluster.StartupPanel.UnitTests src/tests/DataCluster.Shared.Docker.UnitTests` — вывод пустой (код 1 допустим и означает отсутствие совпадений);
   - численные бюджеты не тронуты:
     `git diff --name-only "$BaseCommit"..HEAD -- src/DataCluster.StartupPanel.Core/StartupDefaults.cs` — вывод пустой;
     `git diff --exit-code "$BaseCommit"..HEAD -- src/DataCluster.StartupPanel.Core/StartupDefaults.cs` — код 0;
   - этап 3 не утверждает наличие `datacluster/adminpanel:dev`: нет команды
     `docker image inspect adminpanel`, а сборка этого образа — этап 4/5;
   - объём кода не выходит за §6:
     `git diff --name-only "$BaseCommit"..HEAD -- src docker deploy arch docs`
     содержит только файлы из §6, кроме служебных
     `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/**`;
   - `git status --short` после коммитов пустой.
7. Все выводы гейтов писать в
   `/tmp/datacluster-stage3-gate.log` (`cmd >> /tmp/datacluster-stage3-gate.log 2>&1`),
   не обрезать. При провале — остановка задач и разбор причины; численные
   бюджеты не менять.

**Проверка.** Выполняется командами шагов 2–7; итог фиксируется в логе.

## 4. Тестовый охват и счётчики

| Область | Тесты | Единиц | Ожидание |
|---|---|---|---|
| Shared.Docker факты | `DockerEnginePanelFactsTests` | 7 | 7 passed |
| Пароль/хэш | `PasswordHashTests` | 4 | 4 passed |
| TLS/хост/SAN | `TlsGeneratorTests` — 5, `DockerHostResolverTests` — 4 | 9 | 9 passed |
| ZIP | `StartupZipCodecTests` | 6 | 6 passed |
| Образы | `DockerCheckTests`, `ImageCheckTests`, `StartupOrchestratorTests` | 5 | все passed; `ImageCheckTests` — переработка |
| Seed env | `SeedEnvTests` | 3 | все passed |
| Шаги/panel-ready | `StepIdsTests`, `StartupOrchestratorTests` | 7 | все passed |
| Предикат | `ContourHealthTests`, `StartupOrchestratorTests` | 10 | все passed |
| Ремонт | `AdminPanelRepairTests`, `StartupOrchestratorTests` | 9 | все passed |
| Зачистка | `ContourCleanupTests`, `StartupOrchestratorTests` | 5 | все passed |

Сумма заявленных новых/переработанных тестовых единиц:
`7 + 4 + 9 + 6 + 5 + 3 + 7 + 10 + 9 + 5 = 65`. Итоговый фильтр
StartupPanel должен вернуть только Passed/Failed (0 skipped); обновлённые
существующие тесты входят в счётчик как переработка. Дополнительные тесты во
время реализации допускаются только как покрытие уже заявленного поведения,
не как новое требование.

## 5. Риски и способ обнаружения

| Риск | Последствие | Обнаружение/митигация |
|---|---|---|
| Расширение `IDockerEngine` ломает EtcdNode-фейки или интеграционный контур | Этап затрагивает вне скоупа, сборка/интеграция падают | T1 добавляет отдельные `IDockerHostInspector`/`IDockerNetworkInspector`; T11 запускает юниты Shared.Docker и обязательную серию `DataCluster.EtcdNode.IntegrationTests` с `--no-build` |
| `TlsPackage` меняет конструкторы | Множественные ошибки компиляции, затерянный ключ CA | T3 сначала обновляет тесты и все вызовы; тест `Generate_ContainsCaPrivateKey` блокирует пустой `CaKeyPem` |
| Старый ZIP без `ca.key` проходит импорт | Выпуск клиентских сертов невозможен после восстановления | T4 — негативный тест `Import_WithoutCaKey_IsRejected`; импорт не применяется |
| Серт панели попал бы в ZIP | Перенос установки «зафиксировал» SAN чужого хоста | T4 — тест `Export_SixTlsFiles_AndNoPanelCertificate`; ZIP пишет только шесть файлов |
| Пароль оказался в detail/логах | Секрет раскрывается в UI/логах | T6 — тест отсутствия пароля в env; T7 — юнит-ассерт, что detail `tls-settings` не содержит `parameters.Password`; T2/T6 — `PasswordHasher` без логов |
| `already-running` зачистит живой контур при неудаче ремонта | Потеря работающих узлов | T9/T10 — ассерты `Containers`/`Networks` остаются, `RemovedContainers` не содержит узлов |
| Таймаут ремонта тестируется реальной задержкой 100 с | Долгий/зависший юнит | `TimeProvider` + сдвиг времени в фейке; план запрещает sleep-поллинг и правку бюджета |
| Образ adminpanel ещё не собран на этапе 3 | Реальный запуск контура невозможен | Этап 3 не проверяет реальное наличие и не собирает образ; T5 покрывает оба имени на fake docker, а сборка/реальная проверка остаются этапом 4/5 |
| UI не показывает сообщение ремонта | Оператор не понимает исход повторного старта | detail шага `already-running` выводится существующим рендером; T11 — проверка файла и ручной просмотр diff |

## 6. Объём и файлы

**Изменяемые/создаваемые файлы:**

- `src/DataCluster.Shared.Docker/Engine/IDockerEngine.cs`;
- `src/DataCluster.Shared.Docker/Engine/DockerEngine.cs`;
- `src/DataCluster.StartupPanel.Core/Docker/IStartupDocker.cs`;
- `src/DataCluster.StartupPanel.Core/Docker/ContourDocker.cs`;
- `src/DataCluster.StartupPanel.Core/Docker/DockerHostResolver.cs`;
- `src/DataCluster.StartupPanel.Core/Docker/AdminPanelSpecBuilder.cs`;
- `src/DataCluster.StartupPanel.Core/Docker/ContourCleanup.cs`;
- `src/DataCluster.StartupPanel.Core/Docker/ContourHealth.cs`;
- `src/DataCluster.StartupPanel.Core/Docker/SeedSpecBuilder.cs`;
- `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs`;
- `src/DataCluster.StartupPanel.Core/Images/SystemImages.cs`;
- `src/DataCluster.StartupPanel.Core/PasswordHasher.cs`;
- `src/DataCluster.StartupPanel.Core/StartupParameters.cs`;
- `src/DataCluster.StartupPanel.Core/State/StepIds.cs`;
- `src/DataCluster.StartupPanel.Core/State/StartupRunState.cs` — только
  комментарий «11 шагов» → «12 шагов»;
- `src/DataCluster.StartupPanel.Core/Tls/TlsGenerator.cs`;
- `src/DataCluster.StartupPanel.Core/Tls/TlsPackage.cs`;
- `src/DataCluster.StartupPanel.Core/Zip/StartupZipCodec.cs`;
- `src/DataCluster.StartupPanel.Api/Program.cs`;
- `src/DataCluster.StartupPanel.Api/wwwroot/index.html`;
- `src/tests/DataCluster.StartupPanel.UnitTests/FakeStartupDocker.cs`;
- `src/tests/DataCluster.StartupPanel.UnitTests/{PasswordHashTests.cs,StepIdsTests.cs,ContourHealthTests.cs,AdminPanelRepairTests.cs,ContourCleanupTests.cs,DockerHostResolverTests.cs}`;
- обновляемые существующие тесты
  `DockerCheckTests.cs`, `StartupOrchestratorTests.cs`,
  `StartupParametersDefaultsTests.cs`, `StartupZipCodecTests.cs`,
  `SeedEnvTests.cs`, `ImageCheckTests.cs`, `TlsGeneratorTests.cs`,
  `PanelSelfStopTests.cs`;
- `src/tests/DataCluster.Shared.Docker.UnitTests/Engine/DockerEnginePanelFactsTests.cs`;
- лог `/tmp/datacluster-stage3-gate.log` — вне git.

**Не трогать:**

- `arch/**` и все документы, кроме служебной папки этапа;
- `src/DataCluster.EtcdNode.*` — только запускаемая интеграционная серия,
  правки запрещены; `src/DataCluster.AdminPanel.*`;
- `docker/**`, `deploy/**`, `dev-stand/**`;
- `src/tests/DataCluster.E2ePrepare/**`;
- `src/DataCluster.Shared.Tls/**`;
- `src/DataCluster.StartupPanel.Core/StartupDefaults.cs` и все численные
  бюджеты;
- `pg/**`, `../Puzzle/**` — только чтение при необходимости.

## 7. Коммиты

Ветка feature, коммитить можно; пуш и мерж — только по отдельному решению
лида. Предлагаемый порядок:

1. `feat(datacluster): startup panel docker facts and password` — T1, T2.
2. `feat(datacluster): startup panel tls package and zip` — T3, T4.
3. `feat(datacluster): startup panel images and seed env` — T5, T6.
4. `feat(datacluster): startup panel twelve steps and health` — T7, T8.
5. `feat(datacluster): startup panel repair and cleanup` — T9, T10.
6. `feat(datacluster): startup panel stage 3 gate` — T11.

## 8. Порядок и откаты

- Строго T1 → T2 → T3 → T4 → T5 → T6 → T7 → T8 → T9 → T10 → T11.
- Провал юнита в задаче: не переходить к следующей; анализировать лог/ассерт,
  возвращать задачу в красную фазу, править минимально.
- Провал Release-сборки: исправить сборку до перехода к E2ePrepare; тесты с
  `--no-build` не запускать на старом бинаре.
- Провал E2ePrepare: остановить этап, разобрать per-process логи
  `/tmp/datacluster-e2e-static-process-*.log`; сборку/таймауты не расширять.
- Провал интеграционной серии EtcdNode: остановить гейт, разобрать логи и
  править точечно в скоупе этапа; скип не разрешён.
- Реальное наличие `datacluster/adminpanel:dev` вне этапа 3: не проверять;
  сборка и приемка этого образа — этап 4/5.
- Отката кода достаточно: этап не мигрирует данные; `git reset --hard
  "$BaseCommit"` допустим только до начала принятой работы и после явного
  решения ревью, иначе править точечно.
