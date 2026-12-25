# Этап 13, часть 2 — приведение `plan-2.md` к буквально исполнимому плану: отчёт

**База сверки:** HEAD `dec16ca` (`Этап 14: приёмка — план, гейты и отчёт (1178 юнитов, 94/0/0 интеграции, панель 13/13 Ok)`), worktree `.worktrees/feat-etcd-gateway`, ветка `feat-etcd-gateway`.
**Статус:** `plan-2.md` приведён к буквально исполнимому плану, статус «план на ревью»; ожидает ревью `stage-13/review-2.md`. Код/канон/юниты/`plan-1.md`/`plan-3.md`/`review-*.md` не трогались, коммиты не делались.
**Проверка:** только читающие команды в фоне, полные логи в `/tmp/datacluster-stage13-checks/part2-plan-*`.

## Чек-лист правок

- [x] 1. База, статус, ссылки на принятые этапы (`dec16ca`, `4c3bdb6`, этап 14).
- [x] 2. Актуальные счётчики (юниты 1178, `EtcdNode.IntegrationTests` 94/0/0 база → 95/0/0, `AdminPanel.IntegrationTests` 11/0/0 база → 12/0/0).
- [x] 3. Контракт имён `etcd-node-<i>-<n>` (16-битный installation ID от seed, случайный `<n>`, без `k`), `/etcd/nodes/<n>/{state,placed_on}`, `/etcd/nodes/used/<name>` со значением `<n>`, удаление при очистке, tombstone `REMOVING`, защита только активными контейнерами, transient promote `in sync with leader`.
- [x] 4. `client_ca_key_pem = ApiCaKeyPem` в харнесс-посеве (`ApiTlsProcess.EnsureServerCertCoversAsync`, `Options.BuildApiCertJson`), канонический `passwordHash`, SAN без статических `etcd-node-1..7`.
- [x] 5. Фактические файлы/типы/сигнатуры/env/пути на `dec16ca` (`TestPki`, `EtcdGateway`, `EtcdCredentialStore`, `EtcdHttpException.IsAuthError`, `PasswordHasher`, `DiscoveryPoller`, `IDiscoveryStore`, `WebApplicationFactory<Program>`, `ETCDNODE_BOOTSTRAP_CA_PEM`, `/settings/**`, `/workers/api_tls/etcdnode`).
- [x] 6. Границы дифф-гейта: пересчёт путей относительно `4c3bdb6` и `dec16ca`, явный список 4 новых A-файлов, запрет правок остальных файлов.
- [x] 7. Красная/зелёная фазы, команды проверки, телеметрия/зачистка, budgets (без изменений), откат, таблица «спека → задача», removal внутренних ссылок на несуществующие файлы/секции.

## Сверка с HEAD `dec16ca`

| Факт | Подтверждение (файл / лог) |
|---|---|
| HEAD `dec16ca`, 13 коммитов от `4c3bdb6`; `arch/etcdnode` на `dec16ca` == `5251384`; `spec.md` на `dec16ca` == `1a437ec` | `part2-plan-git.log:1–18`, `part2-plan-arch-diff.log`, `part2-plan-spec.log:1097` |
| 7 юнит-серий: 128/549/70/89/28/160/154 = **1178**, 0 failed / 0 skipped | `stage-14/task-7-report.md:13,30–39`, `part-1-gate-fix-report.md:104–115` |
| `DataCluster.EtcdNode.IntegrationTests` база **94/0/0** (6 фейлов устранены, перезапуска не было) | `stage-14/task-7-report.md:15,58–59`, `part-1-gate-fix-report.md:93–98` |
| `DataCluster.AdminPanel.IntegrationTests` база **11/0/0** (11 `[Fact]` в 11 файлах, последний прогон `stage-12/task-3-report.md:22,235`; в этапе 13/14 новыхFact не добавлялось) | `part2-plan-testfacts.log:30–59`, `part2-plan-adminpanel-count.log:22,31,141–145` |
| Ожидается после задач 1 и 3: EtcdNode **95/0/0** (94+1), AdminPanel **12/0/0** (11+1) | расчёт по базе и по 1 `[Fact]` в каждом новом файле |
| Дифф `4c3bdb6..dec16ca` в гейт-скоупе `arch/ src/ frontend/ deploy/ docker/`: **126 путей (123 M + 3 A)**; 3 A: `EtcdNodeName.cs`, `EtcdNodeNameTests.cs`, `VolumeInspectTests.cs`; `docs/` — 17 путей (1 M + 16 A) | `part2-plan-diffcounts.log`, `part2-plan-diffcounts2.log`, `part2-plan-diffgate.log` |
| Дифф `dec16ca..HEAD` в гейт-скоупе: 0 путей; после частей 1/3 — ровно 4 новых A-файла | `part2-plan-diffcounts2.log`, `part2-plan-diffgate.log:156–222` |

## Список исправлений в `plan-2.md`

Все правки точечные, структура и состав задач **1 ∥ 3** сохранены; 682 → 810 строк
после приведения к `dec16ca`, → 844 строки после правок по
[`review-2.md`](review-2.md) п.1–6, → 846 строк после п.7 (ниже 1000, деления
не требует).

1. **Шапка и статус (§1–2):** база `dec16ca` (приняты часть 1 и этап 14),
   `4c3bdb6` — исходная база этапа 13; статус «план на ревью» (вместо
   «заготовка… не ревьюилась»); ссылка на `stage-14/plan.md` и на настоящий
   отчёт; упоминание transient promote `not-in-sync` / `in sync with leader`
   (`part-1-gate-fix-report.md`) как принятого и не меняемого в части 2.
2. **Счётчики (§1.2.3, §5.3–5.4, §6):** 7 юнит-серий
   `128/549/70/89/28/160/154 = 1178` (было `126/527/70/88/…`); базы
   `EtcdNode.IntegrationTests 94/0/0` и `AdminPanel.IntegrationTests 11/0/0`
   (проверено по 11 `[Fact]` и последнему прогону `stage-12/task-3-report.md`,
   а не подставлено 12); после +1/+1 → `95/0/0` и `12/0/0` с явным пересчётом.
3. **Границы дифф-гейта (§1.2.4, §5.5):** вместо устаревших «31 путь /
   27 части 1» пересчитано в гейт-скоупе `arch/ src/ frontend/ deploy/ docker/`
   (docs исключены): `4c3bdb6..dec16ca` = 126 путей (123 M + 3 A; перечислены
   3 A), задача-гейт `dec16ca` = 0 отслеживаемых изменений + ровно 4 `??`
   (явно перечислены), после индексации = 130 путей (123 M + 7 A). Учтена
   невидимость untracked в `git diff` (проверка через `git status --porcelain`,
   чужой `src/.idea/` не трогать). Добавлены точные grep-команды по 4 новым
   файлам, включая запрет старых имён/числовых ключей.
4. **Контракт имён этапа 14 (§1.1, §1.3, §3.2, §4.1, §6):** в задаче 3 заменены
   legacy `/etcd/nodes/{1..3}/state|placed_on` на
   `/etcd/nodes/{16-hex <n>}/{state,placed_on}` и
   `/etcd/nodes/used/<name> = <n>`; добавлены генерация 16-битного
   `InstallationId` и `/settings/etcdnode/installationId`; внешнее имя
   `NodeName` явно не маскируется под managed-контракт; удалён статический SAN
   `etcd-node-1..7` в сертификатах обеих задач (канонический core SAN
   `ApiTlsProcess.CanonicalDns`); в таблице «спека → задача» отражены
   `etcd-node-<i>-<n>`, `/etcd/nodes/used/<name>`, tombstone `REMOVING`,
   защита только активными контейнерами и transient promote.
5. **Бутстрап и TLS-посев (§1.1, §3.1, §3.2):** `ETCDNODE_API_TLS_CLIENT_CA_KEY=ApiCaKeyPem`
   с обоснованием (`Options.BuildApiCertJson`, `ApiTlsProcess.EnsureServerCertCoversAsync`
   требует `client_ca_pem` + `client_ca_key_pem`); assertion
   `client_ca_key_pem == ApiCaKeyPem` и `updated_by:"etcdnode-seed"`;
   проверка `/settings/etcdnode/installationId`; вместо неканонического
   `it-panel-hash` — канонический `$sha256$…` через `SHA256.HashData`
   (`arch/etcdnode/00-etcd-contract.md` §7) без новой зависимости; уточнён
   список повторов 401/403 при POST пароля и факт единственной строки
   `пароль предложен` при идемпотентном повторе.
6. **Фактические типы/сигнатуры/пути на `dec16ca` (§2–§4):** `Api.TestPki`
   (`GenerateCa`/`IssueCertificate`), `EtcdGateway` (конструктор, `IsAuthError`),
   `EtcdCredentialStore`, `PasswordHasher`, `DiscoveryPoller`/`IDiscoveryStore`/
   `WorkerEndpoint`, `WebApplicationFactory<Program>`, `PasswordEndpointTests.Body`,
   `TlsChain.ValidateChain`/`TlsMaterial.LoadPem`, `WaitReadyAsync`
   (30 × (3 с + 1 с)), `EnsureEtcdNodeImageAsync`, локальный `ProbeFreeTcpPort`
   в `LiveEtcdNodeFixture` (метод из другого тестового проекта недоступен),
   полный явный env-список задачи 3, `items.Should().HaveCount(2)` как точный
   assertion красной фазы 4.3, ссылки на `ApiModule.cs`, `Program.cs`,
   `Options.cs`, `EffectiveConfig.cs`, `PasswordHandler.cs`, `EtcdAuthProcess.cs`,
   `ApiTlsProcess.cs`, `EtcdDomainParser.cs`, `AdminPanelKeysHandler.cs`,
   `WorkersQuery.cs`, `PanelSettingsRefresher.cs`, `SnapshotRefresher.cs`
   проверены по коду `dec16ca`.
7. **Инфраструктура, телеметрия, откат (§2, §3.3, §4.3, §5):** свежие образы
   на `dec16ca`, `/tmp`-обход `NUGET_PACKAGES`/`NUGET_AUDIT=false` при отказе
   записи в `~/.nuget/packages` (`stage-14/task-7-report.md:44`), создание
   `docker-config/cli-plugins` (`stage-14/task-7-report.md:72`), 9 каталогов
   артефактов AdminPanel (8 существующих fixture-классов + 1 новый),
   откат на `dec16ca` с сохранением этапа 14; budgets/таймауты не менялись.
8. **Устранены внутренние ссылки на несуществующие файлы/секции:** убран
   список неопределённых `N*` (N3/N4/N5/N7/N9/N10/N19/N21/N27–N31) — заменён
   явными требованиями с ссылками на разделы плана и файлы кода.

## Правки по первому ревью плана (`stage-13/review-2.md`, вердикт «блокеры есть»)

| Пункт | Важность | Статус | Что изменено в `plan-2.md` |
|---|---|---|---|
| 1 (`review-2.md:29–33`) | Критично | исправлено | Убрано ожидание `"updated_by":"etcdnode-seed"` из §3.1 (env) и §3.2; в §3.1/§3.2 явно описано, что `Api.TestPki.IssueCertificate` выдаёт DNS-only SAN без EKU `serverAuth` и IP-SAN `127.0.0.1` (`ApiTlsValidator.cs:11–21`), поэтому после открытия `EtcdAuthGate` лидер (`ReconcileLoop`) на первом тике `ApiTlsProcess.TickAsync` перевыпускает серт с `"updated_by":"etcdnode"`, сохраняя `client_ca_pem`/`client_ca_key_pem = env.ApiCaKeyPem`. В §3.2 п.5 добавлен polling credentialed `GetAsync("/workers/api_tls/etcdnode")` до `"updated_by":"etcdnode"` (≤30 с, шаг 1 с) с проверкой сохранённого CA-материала и обновлённого `cert_pem`. |
| 2 (`review-2.md:35–39`) | Высокая | исправлено | В §3.2 добавлен п.4 «ожидание `BOOTSTRAP_WRITE`» перед assertions: поллинг credentialed `GetAsync("/etcd/config")` и `GetAsync("/settings/etcdnode/installationId")` до появления всех bootstrap-ключей (≤30 с, шаг 1 с, существующий бюджет), после чего выполняются assertions п.5; нумерация п.5→6, п.6→7, п.7→8 и ссылки в §6 обновлены. |
| 3 (`review-2.md:41–45`) | Средняя | исправлено | §3.1 предписывает fail-fast проверку `docker image inspect --format '{{.Id}}' datacluster/etcdnode:dev` (вывод не сохраняется); §2 и §5.5 явно разрешают эту строку наравне с `docker inspect --format` при gating `grep 'inspect'`, без сохранения полного inspect/`Config.Env`. |
| 4 (`review-2.md:47–51`) | Низкая | исправлено | §4.1 ссылка на образец ожидания заменена на `Docker/EtcdMembershipEnvironment.WaitReadyAsync`, `EtcdMembershipEnvironment.cs:347–373` (30×(3 с+1 с)) вместо `EtcdContainerFixture.cs:180–198`. |
| 5 (`review-2.md:53–57`) | Низкая | исправлено | Во всех вызовах `EtcdGateway` в §3.2 и §4.1 (`RangeAsync`, `GetAsync`, `AuthUserAddAsync`, `AuthUserGrantRoleAsync`, `AuthEnableAsync`) добавлен обязательный `ct = TestContext.Current.CancellationToken`. |
| 6 (`review-2.md:59–63`) | Низкая | исправлено | В таблицу §6 «спека → задача» добавлена строка «§6.2 «Секции и авторизация»: уже покрыто этапами 3–12, часть 2 не дублирует \| — (регрессия) \| `ApiSectionsTests`, `PasswordEndpointTests`». |

## Правка по повторному ревью (`stage-13/review-2.md`, п.7)

| Пункт | Важность | Статус | Что изменено в `plan-2.md` |
|---|---|---|---|
| 7 (`review-2.md:42–46`) | Низкая | исправлено | В §3.2 п.5 (`plan-2.md:381–385`) исправлено объяснение выпуска `/workers/api_tls/clients/etcdnode`: на бутстрапе его пишет `SeedBootstrapProcess.WriteMissingClientCertAsync` (`SeedBootstrapProcess.cs:99–106,128–158`, `arch/etcdnode/00-etcd-contract.md:32`), а не `ApiTlsProcess.ProcessClientsAsync` (при `ETCDNODE_NODES=0` `Options.cs:616–630` сервисов с `api-client=true` нет). Assertion (`"cert_pem"`, `"updated_by":"etcdnode"`) не изменён. |

Пересчитано: `plan-2.md` — 846 строк; база `dec16ca`, счётчики (1178 юнитов; 94/0/0→95 и 11/0/0→12) и границы диффа (126 путей `4c3bdb6..dec16ca` + 4 A от `dec16ca` = 130) не менялись. Реализация и коммиты не выполнялись.

## Непроверенное

- Сборка/тесты/live-прогоны/`E2ePrepare` при ревизии плана не запускались (задача — только приведение плана); фактические тексты ошибок в красной фазе, длительности и поведение контейнеров проверяются исполнителями по логам.
- Живой прогон `DataCluster.AdminPanel.IntegrationTests` не входил в гейты `stage-14/task-7-report.md:117`; база 11 подтверждена по коду и последнему зафиксированному прогону (`stage-12/task-3-report.md`).
