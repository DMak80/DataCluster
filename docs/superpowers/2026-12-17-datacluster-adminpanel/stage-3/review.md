# Review: stage-3 plan (StartupPanel)

- Вид ревью: план, первое.
- Дата: 2026-12-19.
- Ревьюится: `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md` на коммите `3c47d15841291eed9b2a1c3a49514070a627a8d2`.

## Что сверялось

- Спека: `spec.md` §5.1–§5.8, §7.1, §7.4, §8.
- Канон: `arch/startup-panel/README.md`, `01-module.md`, `02-api.md`, `03-startup-process.md`, `04-tls-zip.md`, `05-deployment.md`; `arch/etcdnode/00-etcd-contract.md` §1, §6.1, §7.
- Фактический код: `src/DataCluster.StartupPanel.*`, `src/DataCluster.Shared.Docker`, `src/DataCluster.Shared.Tls`, соответствующие юнит-тесты.
- Вне объёма: этап 2, этап 4, приёмка §7.3, интеграционные/E2E-тесты, сборка `datacluster/adminpanel:dev`.

## Метод

- Полностью прочитан план; сверены таблица покрытия, порядок задач, сниппеты, тестовые списки, гейты и объём с фактическим кодом и каноном.
- Сборка, тесты, docker-команды и другие команды проверки не запускались. Постоянный хэш из плана и поведение внешних систем по чтению не проверялись.

## Вердикт и счётчики

**Блокеры есть.**

- Критично: 3
- Высокая: 2
- Средняя: 3
- Низкая: 1
- NIT: 1

## Пункты

### Критично

1. **Необязательный `TimeProvider` с `null`-литералом не собирается**
   - **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md:457-460`; `src/Directory.Build.props:4-9`.
   - **Почему дефект:** план предписывает сигнатуру `TimeProvider timeProvider = null` при включённой nullable-аннотации и `TreatWarningsAsErrors=true`; компилятор выдаёт nullable-предупреждение и превращает его в ошибку. Буквальное исполнение T7 не собирается.
   - **Правка:** использовать `TimeProvider? timeProvider = null`, а внутри оркестратора — `_timeProvider ?? TimeProvider.System`.
   - **Доказательство:** в шаге T7 записано «добавить необязательный `TimeProvider timeProvider = null`» (`plan.md:457-460`); проектные свойства включают `Nullable=enable` и `TreatWarningsAsErrors=true` (`src/Directory.Build.props:4-9`).

2. **Прямая запись nullable TLS-полей в неnullable env не собирается**
   - **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md:231-243,401-408`; `src/Directory.Build.props:4-9`.
   - **Почему дефект:** `CaKeyPem`, `PanelCertPem` и `PanelKeyPem` объявляются как `string?`, а T6 предписывает присвоить их значениям словаря `IReadOnlyDictionary<string, string>` без null-гарда. Это nullable-предупреждение/ошибка при `TreatWarningsAsErrors=true`.
   - **Правка:** в T6 добавить явный fail-fast для обязательных runtime-полей (`CaKeyPem`, `PanelCertPem`, `PanelKeyPem`) и присваивать только ненулевые локальные значения.
   - **Доказательство:** T3 задаёт поля `string? CaKeyPem = null`, `string? PanelCertPem = null`, `string? PanelKeyPem = null` (`plan.md:231-243`); T6 записывает прямое присваивание `tls.CaKeyPem`, `tls.PanelCertPem`, `tls.PanelKeyPem` в env (`plan.md:401-408`).

3. **Хэш и env seed'а остаются в `seed-create`, хотя канон собирает их в `tls-settings`**
   - **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md:461-467`; `src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs:195-218`; `arch/startup-panel/03-startup-process.md:39-54`; `arch/startup-panel/02-api.md:30-36`.
   - **Почему дефект:** T7 описывает в `TlsSettingsAsync` только проверку пароля, TLS-пакет и серт панели; `SeedSpecBuilder.BuildEnv` с хэшем остаётся вызываемым через `BuildSpec` в `SeedCreateAsync`. Это расходится с каноном: шаг `tls-settings` проверяет пароль, создаёт хэш и собирает env seed'а, а его факт — «пакет готов, env seed'а собран».
   - **Правка:** в T7 явно перенести сборку env seed'а/хэша в `TlsSettingsAsync` (или зафиксировать собранный seed-env для `SeedCreateAsync`) и добавить проверку этого порядка.
   - **Доказательство:** текущий `SeedCreateAsync` вызывает `SeedSpecBuilder.BuildSpec(parameters, tls)` на шаге `seed-create` (`src/DataCluster.StartupPanel.Core/Docker/StartupOrchestrator.cs:210-212`); T7 не переносит этот вызов (`plan.md:461-467`); канон требует сборки env seed'а на шаге 5 (`arch/startup-panel/03-startup-process.md:39-54`) и создания хэша в `tls-settings` (`arch/startup-panel/02-api.md:30-36`).

### Высокая

4. **После добавления второго образа падает существующий `DockerCheckTests`**
   - **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md:342-348,363-369`; `src/tests/DataCluster.StartupPanel.UnitTests/DockerCheckTests.cs:5-18`.
   - **Почему дефект:** T5 расширяет список образов до двух, но не включает `DockerCheckTests.cs` в обновляемые файлы. Существующий тест ожидает `result.Images.Should().ContainSingle()`, поэтому финальный юнит-гейт упадёт.
   - **Правка:** добавить `DockerCheckTests.cs` в T5/§6 и обновить ожидание до двух образов с учётом `present` каждого.
   - **Доказательство:** T5 меняет `SystemImageList` и проверяет оба образа (`plan.md:360-366`), но в списке файлов T5 нет `DockerCheckTests.cs` (`plan.md:342-348`); текущий тест требует один результат (`src/tests/DataCluster.StartupPanel.UnitTests/DockerCheckTests.cs:12-17`).

5. **Ветвление `already-running` для ремонта описано не до конца**
   - **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md:530-535,585-598`; `arch/startup-panel/03-startup-process.md:56-69`.
   - **Почему дефект:** T8 предписывает при любом неполном предикате продолжать полный прогон, а T9 добавляет `EnsurePanelAsync`, но не определяет, при каком именно неполном состоянии она вызывается. Исполнителю придётся догадываться, как отделить «узлы живы, панель нездорова» от «узлов нет/состав не совпал», хотя канон задаёт разные ветви.
   - **Правка:** в T9 явно описать переход: полный предикат — `Completed`; рабочие managed-узлы при нездоровой панели — ремонт; отсутствие/несовпадение managed-узлов или лишний seed — обычный прогон; неудача ремонта — без зачистки.
   - **Доказательство:** T8 записывает «При неполном — продолжение полного прогона» (`plan.md:530-535`); T9 вводит ремонт, но не меняет условие входа в него (`plan.md:585-598`); канон определяет ветви (а)–(в) (`arch/startup-panel/03-startup-process.md:56-69`).

### Средняя

6. **Импорт ZIP проверяет серты только по префиксу PEM**
   - **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md:310-325`; `arch/startup-panel/04-tls-zip.md:65-73`.
   - **Почему дефект:** план требует только `BEGIN CERTIFICATE` для сертификатов и RSA-парсинг для ключей. Это не обеспечивает заявленный каноном парсинг всех PEM-материалов fail-fast; сертификат с корректным заголовком, но битым телом пройдёт импорт.
   - **Правка:** дополнить T4 парсингом сертификатов управляемым X509-API и явным отклонением не-RSA приватных ключей; добавить негативный тест на битый сертификат.
   - **Доказательство:** план требует только проверку `BEGIN CERTIFICATE` (`plan.md:319-321`); канон требует «парсинг всех PEM-материалов, fail-fast» (`arch/startup-panel/04-tls-zip.md:65-73`).

7. **В сводке тестов T3 приписывает девять тестов не тому классу**
   - **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md:245-255,734-737`.
   - **Почему дефект:** в T3 перечислено девять новых тестов суммарно: пять в `TlsGeneratorTests` и четыре в `DockerHostResolverTests`. Сводка же указывает `DockerHostResolverTests — 9`.
   - **Правка:** исправить строку сводки на `TlsGeneratorTests — 5`, `DockerHostResolverTests — 4`.
   - **Доказательство:** списки красной фазы T3 содержат девять тестов, из которых четыре начинаются с `Resolve_` (`plan.md:245-255`); таблица §4 относит все девять к `DockerHostResolverTests` (`plan.md:736`).

8. **Итоговый минимальный счётчик новых тестов не совпадает с перечнями**
   - **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md:745-748`.
   - **Почему дефект:** сумма заявленных новых тестов по задачам равна 60 (7 + 4 + 9 + 6 + 4 + 3 + 6 + 8 + 8 + 5), а итог требует минимум 61. Проверка гейта по счётчику неоднозначна.
   - **Правка:** исправить итоговое число или явно добавить один недостающий тест и указать его в задаче/таблице охвата.
   - **Доказательство:** перечни тестов в T1–T10 дают 60; итоговая формулировка в §4 — «минимальный ожидаемый прирост/переработка — 61 поведенческий тест» (`plan.md:745-748`).

### Низкая

9. **Красная фаза теста дефолтного пароля описана неверно**
   - **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md:182-185`; `src/DataCluster.StartupPanel.Core/StartupParameters.cs:28-37`.
   - **Почему дефект:** после заглушки пустого `Password` и без изменения `Validate()` ассерт `Validate() == null` проходит, поэтому названная причина «падение после заглушки» не воспроизводится; тест красный только на компиляции.
   - **Правка:** уточнить, что для этого теста красная фаза — компиляционная, а поведенческое покрытие пустого допустимого пароля не требует отдельного падения.
   - **Доказательство:** T2 обещает после заглушки падение `Validate() == null` (`plan.md:182-185`); текущая валидация не добавляет требования пароля и вернёт `null` при пустом поле (`src/DataCluster.StartupPanel.Core/StartupParameters.cs:30-37`).

### NIT

10. **`StartupRunState.cs` дублируется в списке объёма**
   - **Где:** `docs/superpowers/2026-12-17-datacluster-adminpanel/stage-3/plan.md:783,796-797`.
   - **Почему дефект:** файл упомянут как общий изменяемый файл и затем повторно отдельной строкой для комментария; список объёма читается неоднозначно.
   - **Правка:** оставить одну строку с уточнением «только комментарий 11 → 12».
   - **Доказательство:** файл уже перечислен среди изменяемых (`plan.md:783`) и повторно перечислен ниже (`plan.md:796-797`).

## Итог

Осталось открытым 10 пунктов: 3 критичных, 2 высоких, 3 средних, 1 низкий, 1 NIT. После исправления критичных и высоких пунктов требуется полное повторное ревью плана.
