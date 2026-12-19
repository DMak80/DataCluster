# Этап 5 — приёмка и документация: отчёт

Дата: 2026-12-19.
Ветка: `feat-datacluster-adminpanel`.
База приёмки: `b31bed8` (план T10 — jq-приоритет); прогон выполнен по
рабочему дереву с незакоммиченным T19. Приёмка не привязана к
закоммиченному состоянию: финальный прогон на коммите с правками T19 и
код-ревью N32–N38 ещё предстоит (после коммита и повторного ревью).
Docker: `docker-desktop`, `29.10.2`, `aarch64`, Docker Desktop.
Артефакты прогона: `/tmp/datacluster-stage5-01e5b97d110a4f3da263ffc1df8d91c7/`.
Секреты (пароль, приватные ключи, cookie) в журналы не попадают.

## 1. Итог

Приёмочный прогон §7.3 пройден полностью: контур стартует до `Completed`
(12/12 `Ok`), обе панели (старт и админ) работают, мутации и ремонт
выполняются, ZIP export/import поднимает новый контур, self-stop оставляет
контур живым, own-only зачистка не оставляет объектов. Release-сборка и все
серии зелёные; docker после прогона чист.

Результат относится к рабочему дереву (`b31bed8` + незакоммиченный T19) и
является предварительным. Финальный приёмочный прогон на закоммиченном
состоянии — после коммита правок и повторного ревью.

## 2. Гейты

| Гейт | Результат | Доказательство |
|---|---|---|
| Release build | OK: 0 warnings, 0 errors | `build.log` |
| Units, 7 серий | OK: 808 passed / 0 failed / 0 skipped | `unit-*.log`, `unit-skips.txt` |
| SPA (Vitest/tsc/vite) | OK: 9/9 tests, typecheck, build | `frontend.log`, `spa-wwwroot-status.txt` |
| `DataCluster.E2ePrepare` | OK: done in 35 s, 3 локальных образа + probe | `prepare.log`, `images.log`, `prepare-wwwroot-status.txt` |
| Integration AdminPanel | OK: 7/7, 0 failed, 0 skipped | `integration-adminpanel.log` |
| Integration EtcdNode | OK: 55/55, 0 failed, 0 skipped, 6 m 17 s | `integration-etcdnode.log` |
| Чистота после интеграций | OK: нет `dcadm-*`, нет `etcdn-/etcds-/etcdm-/etcdl-/datacluster-test-dcadm-*` | `left-*.txt`, `ps-after-integration.txt` |

Юнит-серии: Shared.Core 70, Shared.Docker 82, Shared.Etcd 98, Shared.Metrics 28,
EtcdNode 324, StartupPanel 110, AdminPanel 96. Скипов в коде нет
(`unit-skips.txt` пуст).

T19 (порядок загрузки managed-конфигурации) покрыт этой приёмкой: `LoadRaw` →
один `Range /settings/**` → merge → `EnsureValid`; seed — env-only, external —
env-валидация + merge `/settings/**`.
Красная/зелёная фазы T19 и её гейты — в
`/tmp/datacluster-stage5-t19-043af2a964a64992b37542a1248346f6/`
(`t19-unit-red.log`, `t19-unit-green.log`, `t19-prepare.log`,
`t19-integration-etcdnode.log`).

## 3. Чек-лист §7.3

| Пункт | Результат | Доказательство |
|---|---|---|
| §7.3.1 compose → `POST /api/start` (сеть, 3 узла, пароль) | OK: 202, `Completed` 12/12 `Ok` за 47 с | `compose-up.log`, `startup-params.json`, `state-final.json`, `state-final-check.txt` |
| §7.3.2 3 `etcd-node-*` Running, `adminpanel` Running, seed удалён | OK: сеть 4 контейнера; узлы Running; панель running healthy; seed и его тома отсутствуют | `contour-names.txt`, `network-containers.txt`, `adminpanel-state.txt`, `node-*-state.txt`, `seed-volumes.txt` |
| §7.3.3 `https://<host>:7080`: неверный пароль 401, верный — cookie | OK: healthz 200; HTTP не обслуживается; 401/401/204 + cookie | `healthz-code.txt`, `http-code.txt`, `login-wrong-code.txt`, `login-code.txt`, `cookies.txt` |
| §7.3.4 Обзор/etcd/Воркеры/Алерты, member list, N, алерты | OK: 4 API 200; 3 healthy инстанса; 3 members/1 leader/0 alarms; N=3; workers=3; каталог 9 алертов | `api-*.json`, `*-check.txt`, `alerts-catalog.txt` |
| §7.3.5 рестарт узла из панели | OK: 202; `RestartCount` 0→1; тот же контейнер; 3 members/1 leader/all RUNNING; 3 healthy | `restart-code.txt`, `restart-before.txt`, `restart-after.txt`, `etcd-after-restart-check.txt`, `workers-after-restart-check.txt` |
| §7.3.6 ZIP: `settings.json` с паролем + 6 файлов `tls/`; импорт → повторный старт нового контура | OK: 7 записей; импорт 200; `tlsMode=Import`; новый контур `Completed` 12/12 за 46 с | `export-entries.txt`, `export-settings-check.json`, `import-code.txt`, `second-state-final.json`, `second-state-check.txt` |
| §7.3.7 повторный «Старт» — «уже запущено»; «Стоп» — только панель | OK: repeat start `Completed`, detail «Контур уже запущен — действий не требуется»; self-stop 200, контур жив | `repeat-check.txt`, `contour-after-stop.txt` |
| §7.3.8 ремонт: удалить `adminpanel` при живых узлах → повторный «Старт» | OK: `Completed`, detail «уже запущено — adminpanel восстановлена», новый ID панели, узлы не изменены | `state-repair-*.json`, `repair-state-check.txt`, `adminpanel-id-*.txt`, `node-ids-*-repair.txt` |
| §7.3.9 зачистка: нет контейнеров/томов/сети прогона | OK: `clean-assert.txt` и `second-clean-assert.txt` пусты; порты свободны | `clean-assert.txt`, `second-clean-assert.txt`, `ports-after.txt` |

Дополнительно проверены:

- «Поддерживать N» 3→3: 200, `{"nodes":3}` (`api-config-put.json`).
- effective-config: `source=etcd`, `docker.mode=Plain`, `nodeBootSec=100`,
  `scanIntervalSec=5`, без секретов (`api-effective.json`).
- `/settings/mode=docker` читается из etcd (`settings-mode.txt`).
- панель старта поднимает `adminpanel`; в env панели три etcd-endpoint и нет
  секретов (`adminpanel-env.json`).

## 4. Факты контуров

### Первый контур

- Сеть: `datacluster-contour-01e5b97d110a4f3da263ffc1df8d91c7`; 4 контейнера.
- `adminpanel`: running healthy, публикация `0.0.0.0:7080` (и `[::]:7080`);
  после ремонта ID `9af85156acff0067800fc94d22eb7c21fc6d61ab3fa8b5cfbd130f917c6dc093`.
- `etcd-node-1` `2a23065aa28f473e7fbedb30b90d1a67a15ee53a144101e8264edccf4775a212`,
  `etcd-node-2` `158b34f30461f31c0693b5ce263cd2e6df3cd641b1d714afb2d0906e8638df45`,
  `etcd-node-3` `254ddcc2498ef7022648ca3f81e0868443f0ff0c5c393523f89159a888b29339`;
  образ `datacluster/etcdnode:dev`, политика `unless-stopped`.
- Тома: `etcd-node-{1,2,3}-{data,snapshots}` (6), seed-томов нет.
- Серты: панель — самоподписанный `CN=docker-desktop`, `O=<сеть>`, SAN
  `DNS:docker-desktop`; серверный серт агентов — `CN=etcdnode`,
  issuer `CN=datacluster-install-ca`, SAN покрывает `etcd-node-1..3`; оба
  клиентских серта (`etcdnode`, `adminpanel`) валидны.
- Member list: 3, лидер `etcd-node-1`, alarms 0; узлы `RUNNING`; overview
  `3/3` endpoints, `declaredNodes=3`, `managedNodes=3`.
- Активные алерты (контур без S3-цели): `etcd-snapshot-export-failed`
  (critical), `etcd-snapshot-export-stale` (warning) — штатное состояние
  контура без S3; каталог правил — 9.

### Второй контур (из импортированного ZIP)

- Сеть: та же свободная `datacluster-contour-01e5b97d110a4f3da263ffc1df8d91c7`;
  4 контейнера; `Completed` 12/12 `Ok` за 46 с; `/api/healthz` 200.
- `adminpanel` `bb8058d1161d360e5b510c110a1a1a4389c071f11d5f76245544f6d3a89e46b5`
  running healthy, публикация `0.0.0.0:7080`.
- `etcd-node-1` `4922c1a73557a7a27a8748f081e381d7debda6e0d28a5c05a4666df80504585b`,
  `etcd-node-2` `2cabc76e81e17fcbaa408a406fbd40db7668062f7e66febcf00918f63acc2b2e`,
  `etcd-node-3` `63412afbd2706ca2ab9d688e3e5d92cea916cddd8202cab15aa19cdb06008154`.
- Self-stop 200; контур после остановки панели жив (`adminpanel` running
  healthy, три узла running); own-only зачистка чистая.

## 5. Дефекты

На повторной приёмке новых дефектов продукта не найдено. Найден и исправлен
T19 — продуктовый дефект: managed-узел валидировал env до merge
`/settings/**` и уходил в crash-loop с `invalid topology`; продуктовый код
менялся только в T19 (`Options.cs`). В процедуре приёмки уточнены две гонки
проверок (не продукт): ожидание снапшота `/api/overview` после старта и
ожидание роста `RestartCount` перед проверкой восстановления после рестарта.
Оба уточнения внесены в план.

## 6. Чистота docker

```text
docker ps -a --format '{{.Names}}'            -> пусто
docker network ls --format '{{.Name}}'        -> bridge, host, none
docker volume ls | grep '^(etcd-node-|etcd-seed)' -> пусто
lsof -nP -iTCP:5080 / -iTCP:7080              -> пусто
clean-assert.txt, second-clean-assert.txt     -> пусто
ports-after.txt                               -> пусто
```

## 7. Непроверенное и ограничения

- Доступ с другой машины не проверялся: HTTPS вызывался с docker-хоста по
  его non-loopback адресу (`192.168.0.29`), серт проверен `curl -k`/openssl.
- S3-цель в приёмочном контуре отсутствует; алерты экспорта слепков —
  ожидаемое состояние, не дефект панели.
- Браузерный UI визуально не проверялся; SPA-маршруты проверены HTTP 200.
- T19 находится в рабочем дереве без коммита (по указанию); поэтому гейт
  объёма T18.2 применён в варианте: `scope-code` равен ровно трём файлам
  T19, `scope-canon` пуст. Финальный приёмочный прогон и гейт объёма на
  закоммиченном состоянии ещё предстоят (после коммита и повторного ревью).

## 8. Гейт объёма T18.2/T18.4 (предварительный: рабочее дерево без коммита)

База сравнения — `b31bed8`. Гейт выполнен по рабочему дереву (`git diff` без
`..HEAD` + untracked) в варианте для T19 без коммита (по указанию):

| Файл гейта | Результат |
|---|---|
| `scope-code.txt` | ровно три файла T19: `src/DataCluster.EtcdNode.App/Options.cs`, `src/tests/DataCluster.EtcdNode.UnitTests/App/SettingsFromEtcdTests.cs`, `src/tests/DataCluster.EtcdNode.UnitTests/Fakes/FakeEtcdGateway.cs` |
| `scope-canon.txt` | пусто (`arch/**` кроме `arch/roadmap/` не менялся) |
| `scope-wwwroot.txt` | пусто |
| `scope-all.txt` | `README.md`, `AGENTS.md`, `arch/roadmap/infrastructure.md`, `stage-5/plan.md`, `stage-5/report.md`, три файла T19 — только разрешённые пути |

`README.md`, `AGENTS.md`, `arch/roadmap/infrastructure.md` и `report.md`
присутствуют в `scope-all.txt`. После записи этого раздела гейт T18.2
повторён: `scope-canon` и `scope-wwwroot` пусты, `scope-code` содержит ровно
три разрешённых файла T19, `scope-all` содержит только разрешённые пути.

T18.3 (`t18-3-check.txt`): все 7 юнит-логов и 2 интеграционных лога —
`Failed: 0`, `Skipped: 0`; `build.log` — `Build succeeded`;
`prepare.log` — `[PHASE] e2e-prepare: done in 35 s`; `frontend.log` —
9/9 tests без ошибок.

Финальный гейт объёма и приёмочный прогон T1–T18 на коммите с правками
T19/N32–N38 — после коммита и повторного ревью.
