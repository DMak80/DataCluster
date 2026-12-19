# Этап 5 — приёмка и документация: отчёт

Дата: 2026-12-19.
Ветка: `feat-datacluster-adminpanel`.
Коммит приёмки: `121774c4c6aef9f306f0face1e9e04ae6d05f843`.
Docker: `docker-desktop`, `29.10.2`, `aarch64`, Docker Desktop.
Артефакты прогона: `/tmp/datacluster-stage5-69544143f6f046d6b3a3a73d2a9b4504/`.
Секреты (пароль, приватные ключи, cookie) в журналы не попадают.

## 1. Итог

Финальный приёмочный прогон T1–T18 на закоммиченном состоянии `121774c`
пройден полностью: контур стартует до `Completed` (12/12 `Ok`), обе панели
работают, мутации и ремонт выполняются, ZIP export/import поднимает новый
контур, self-stop оставляет контур живым, own-only зачистка не оставляет
объектов. Release-сборка и все серии зелёные; docker после прогона чист.
Правки T19 и код-ревью N32–N42 входят в состояние приёмки.

## 2. Гейты

| Гейт | Результат | Доказательство |
|---|---|---|
| Release build | OK: 0 warnings, 0 errors | `build.log` |
| Units, 7 серий | OK: 809 passed / 0 failed / 0 skipped | `unit-*.log`, `unit-skips.txt` |
| SPA (Vitest/tsc/vite) | OK: 4 test files, 9/9 tests, typecheck, build | `frontend.log`, `spa-wwwroot-status.txt` |
| `DataCluster.E2ePrepare` | OK: done in 49 s, 3 локальных образа + probe | `prepare.log`, `images.log`, `prepare-wwwroot-status.txt` |
| Integration AdminPanel | OK: 7/7, 0 failed, 0 skipped, 4 s | `integration-adminpanel.log` |
| Integration EtcdNode | OK: 55/55, 0 failed, 0 skipped, 6 m 30 s | `integration-etcdnode.log` |
| Чистота после интеграций | OK: нет `dcadm-*`, нет `etcdn-/etcds-/etcdm-/etcdl-/datacluster-test-dcadm-*` | `left-*.txt`; `testcontainers-ryuk` завершился, `final-docker-clean.txt` |

Юнит-серии: Shared.Core 70, Shared.Docker 82, Shared.Etcd 98, Shared.Metrics 28,
EtcdNode 325, StartupPanel 110, AdminPanel 96. Итого 809 passed; скипов в коде
нет (`unit-skips.txt` пуст).

## 3. Чек-лист §7.3

| Пункт | Результат | Доказательство |
|---|---|---|
| §7.3.1 compose → `POST /api/start` (сеть, 3 узла, пароль) | OK: 202, `Completed` 12/12 `Ok` за 48 с | `compose-up.log`, `startup-params.json`, `state-final.json`, `state-final-check.txt` |
| §7.3.2 3 `etcd-node-*` Running, `adminpanel` Running, seed удалён | OK: сеть 4 контейнера; узлы Running; панель running healthy; seed и его тома отсутствуют; 6 томов узлов | `contour-names.txt`, `network-containers.txt`, `adminpanel-state.txt`, `node-*-state.txt`, `seed-volumes.txt`, `node-volumes.txt` |
| §7.3.3 `https://<host>:7080`: неверный пароль 401, верный — cookie | OK: healthz 200; HTTP не обслуживается; 401/401/204 + cookie | `healthz-code.txt`, `http-code.txt`, `login-wrong-code.txt`, `login-code.txt`, `cookies.txt` |
| §7.3.4 Обзор/etcd/Воркеры/Алерты, member list, N, алерты | OK: 4 API 200; 3 healthy инстанса; 3 members/1 leader/0 alarms; N=3; workers=3; каталог 9 алертов | `api-*.json`, `*-check.txt`, `alerts-catalog.txt` |
| §7.3.5 рестарт узла из панели | OK: 202; `RestartCount` 0→1; тот же контейнер `etcd-node-1`; 3 members/1 leader/all RUNNING; 3 healthy; остальные узлы не тронуты | `restart-code.txt`, `restart-before.txt`, `restart-after.txt`, `etcd-after-restart-check.txt`, `workers-after-restart-check.txt` |
| §7.3.6 ZIP: `settings.json` с паролем + 6 файлов `tls/`; импорт → повторный старт нового контура | OK: 7 записей; импорт 200; `tlsMode=Import`; новый контур `Completed` 12/12 за 46 с | `export-entries.txt`, `export-settings-check.json`, `import-code.txt`, `second-state-final.json`, `second-state-check.txt` |
| §7.3.7 повторный «Старт» — «уже запущено»; «Стоп» — только панель | OK: repeat start `Completed`, detail «уже запущен»; self-stop 200, контур жив | `repeat-check.txt`, `stop-code.txt`, `contour-after-stop.txt` |
| §7.3.8 ремонт: удалить `adminpanel` при живых узлах → повторный «Старт» | OK: `Completed`, detail «уже запущено»; новый ID панели, узлы не изменены | `state-repair-*.json`, `repair-state-check.txt`, `adminpanel-id-*.txt`, `node-ids-*-repair.txt` |
| §7.3.9 зачистка: нет контейнеров/томов/сети прогона | OK: `clean-assert.txt` и `second-clean-assert.txt` пусты; порты свободны | `clean-assert.txt`, `second-clean-assert.txt`, `ports-after.txt`, `final-docker-clean.txt` |

Дополнительно проверены:

- «Поддерживать N» 3→3: 200, `{"nodes":3}` (`api-config-put.json`).
- effective-config: `source=etcd`, `docker.mode=Plain`, `nodeBootSec=100`,
  `scanIntervalSec=5`, без секретов (`api-effective.json`).
- `/settings/mode=docker` читается из etcd (`settings-mode.txt`).
- панель старта поднимает `adminpanel`; в env панели три etcd-endpoint и нет
  секретов (`adminpanel-env.json`).

## 4. Факты контуров

### Первый контур

- Сеть: `datacluster-contour-69544143f6f046d6b3a3a73d2a9b4504`; 4 контейнера.
- `adminpanel`: running healthy, публикация `0.0.0.0:7080` (и `[::]:7080`);
  ID до ремонта `b619f8d4af4f8db6d7529e76aca352d0805d151be65371b0bd232ebdc80dd953`,
  после ремонта `901f62f204f22ab6001522e5a3de1168b44e7f50eda87e372abd207e2c40f6ee`.
- `etcd-node-1` `273dfd1452c8355bd86e69b1f0c26fce8c2578a549dea3fcc9556b99e5f3dc7e`,
  `etcd-node-2` `0484a2b788dae682812af50b1ab4a42207c90d1a4aab926c10b11c6fbef59eca`,
  `etcd-node-3` `073886ba904a45c075d1d002714473ebcdd611d2364dceb23c70b3666e72e485`;
  образ `datacluster/etcdnode:dev`, политика `unless-stopped`.
- Тома: `etcd-node-{1,2,3}-{data,snapshots}` (6), seed-томов нет.
- Серты: панель — самоподписанный `CN=docker-desktop`,
  `O=datacluster-contour-69544143f6f046d6b3a3a73d2a9b4504`, SAN
  `DNS:docker-desktop`; серверный серт агентов — SAN покрывает
  `etcd-node-1..7`, `etcd-seed`, `localhost`, `127.0.0.1`; срок действия
  до `2036`.
- Member list: 3, лидер `etcd-node-1`, alarms 0; узлы `RUNNING`; overview
  `3/3` endpoints, `declaredNodes=3`, `managedNodes=3`.
- Активные алерты (контур без S3-цели): `etcd-snapshot-export-failed`
  (critical), `etcd-snapshot-export-stale` (warning) — штатное состояние
  контура без S3; каталог правил — 9.

### Второй контур (из импортированного ZIP)

- Сеть: та же свободная `datacluster-contour-69544143f6f046d6b3a3a73d2a9b4504`;
  4 контейнера; `Completed` 12/12 `Ok` за 46 с; `/api/healthz` 200.
- `adminpanel` `94e763f840e1e3a36022251afa043ef812b6d3d63a6318c6029dd7be1888096a`
  running healthy, публикация `0.0.0.0:7080`.
- `etcd-node-1` `90737d6e40714c19f2ca10da2c652dd2d657b4dba001652eb5dfffddd91c950e`,
  `etcd-node-2` `a0129cae8374c0fa07b6485ead3d8024354fc186fd3c1076597d66cbcdbb798c`,
  `etcd-node-3` `3b2a3748b189be01772d2533535f21b80a72071faa40ce33c5df6384a2249eca`.
- Self-stop 200; контур после остановки панели жив (`adminpanel` running
  healthy, три узла running); own-only зачистка чистая.

## 5. Дефекты

Новых дефектов продукта на финальной приёмке не найдено; ранее найденный и
исправленный T19 — дефект продукта, правки N32–N42 входят в состояние
`121774c`.

Организационное замечание: первый запуск T10 прервался из-за специальной
zsh-переменной `path` (перезаписала `PATH`), а не из-за продукта. После
исправления исполняемого скрипта T10 продолжен с SPA-шага на том же живом
контуре; T8/T9 не перезапускались. Все проверки T10–T14 после продолжения
пройдены.

## 6. Чистота docker

```text
docker ps -a --format '{{.Names}}'            -> пусто
docker network ls | grep contour/startup      -> пусто
docker volume ls | grep '^(etcd-node-|etcd-seed)' -> пусто
lsof -nP -iTCP:5080 / -iTCP:7080              -> пусто
clean-assert.txt, second-clean-assert.txt     -> пусто
ports-after.txt                               -> пусто
final-docker-clean.txt                        -> пусто
```

## 7. Непроверенное и ограничения

- Доступ с другой машины не проверялся: HTTPS вызывался с docker-хоста по
  его non-loopback адресу (`192.168.0.29`), серт проверен `curl -k`/openssl.
- S3-цель в приёмочном контуре отсутствует; алерты экспорта слепков —
  ожидаемое состояние, не дефект панели.
- Браузерный UI визуально не проверялся; SPA-маршруты проверены HTTP 200.

## 8. Гейт объёма T18.2/T18.4

Финальный прогон идёт на закоммиченном состоянии `121774c`; в рабочем дереве
изменяется только настоящий отчёт. Результаты T18.2–T18.4:

| Файл гейта | Результат |
|---|---|
| `scope-code.txt` | пусто |
| `scope-canon.txt` | пусто |
| `scope-wwwroot.txt` | пусто |
| `scope-all.txt` | только `stage-5/report.md` |
| `docs-files.txt` | пусто: README/AGENTS/roadmap уже в HEAD |
| `docs-commit-check.txt` | `README.md`, `AGENTS.md`, `arch/roadmap/infrastructure.md` изменены в истории этапа |

T18.3 после правки §5 (`gates-report-fix.log`): все 7 юнит-логов и
2 интеграционных лога —
`Failed: 0`, `Skipped: 0`; `build.log` — `Build succeeded`;
`prepare.log` — `[PHASE] e2e-prepare: done in 49 s`; `frontend.log` — 4 test
files, 9/9 tests, без `FAIL`/`error TS`.

Финальный повторный гейт T18.2/T18.3 после финализации этого отчёта
выполнен; отчёт остаётся единственным изменением рабочего дерева.
