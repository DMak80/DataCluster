# Ревью кода этапа 2 — рабочее дерево (повторное)

Дата: 2026-12-19. Повторное ревью — только правки по пунктам N1–N5 первого
ревью ([REVIEW.md](../../../../../../REVIEW.md) §5.6: правки локальны, полного
перепрочтения диффа не требуется; правки N1 (средняя) сопровождены свежими
гейтами, приведёнными ниже). Ревьюется дифф этапа 2 в worktree
`DataCluster/.worktrees/feat-datacluster-adminpanel` (ветка
`feat-datacluster-adminpanel`, HEAD `64da1ef`, правки в рабочем дереве).

## Метод

- Прочитаны правки после первого ревью: `SeedBootstrapProcessTests.cs`
  (новый тест), `stage-2/plan.md` (§0.6, T9, §6), `ApiTlsLiveTests.cs`
  (SAN IP), `ServiceDecision.cs`, `LeaderTick.cs`,
  `EtcdNodeEnvRenderTests.cs`; `git diff --check`; свежие логи гейтов
  `/tmp/datacluster-stage2-*.log` (01:06–01:14).
- Сборка, тесты и docker-команды не запускались; логи только прочитаны.

## Проверка пунктов первого ревью

| Пункт | Статус | Доказательство |
|---|---|---|
| N1 (средняя) — нет юнита неперезаписи панельных ключей, счётчик 8≠9 | **Исправлено** | `SeedBootstrapProcessTests.cs:73-121` — `ExistingAdminPanelServiceAndApiCertKeys_NeverOverwritten`: до seed в `gateway.Store` записаны три ключа `/settings/adminpanel/**`, `/settings/services/adminpanel/image` (`manual/adminpanel:prod`) и `/workers/api_tls/etcdnode` с `client_ca_key_pem` (`updated_by:operator`); после `ExecuteAsync` ассерт `WrittenKeys == 1` и неизменность всех пяти значений, отсутствующий `DockerNetwork` записан. План дополнен §0.6, файл добавлен в T9 и §6 (`plan.md`, diff `plan.md:1383`), гейт T9 — «новых — 9 (5+2+1+1)». Юнит-серия: 321 (было 320) |
| N2 (низкая) — интеграционный SAN-ассерт без IP | **Исправлено** | `ApiTlsLiveTests.cs:22` `CanonicalIp = IPAddress.Parse("127.0.0.1")`; poll-условие `:134-141` требует `ips.Contains(CanonicalIp)`; финальный ассерт `:151-153` `EnumerateIPAddresses().Should().Contain(CanonicalIp)` |
| N3 (NIT) — мёртвый локал `actualPorts` | **Исправлено** | `ServiceDecision.cs:31-38` — локал вычисляется один раз и используется: `if (!actualPorts.SetEquals(expectedPorts))` |
| N4 (NIT) — мёртвый параметр/тернарник в `RunPhaseAsync` | **Исправлено** | `LeaderTick.cs:73-95` — первая перегрузка без `LeaderFacts`-параметра: `var result = await action(ct);`; вторая перегрузка `:97-117` принимает `LeaderFacts facts` явно |
| N5 (NIT) — `Options()` internal | **Исправлено** | `EtcdNodeEnvRenderTests.cs:10` — снова `private static EtcdNodeOptions Options()`; `RenderFullEnv` остался `internal` (`Options.cs:195`) — тестовая необходимость, принятая первым ревью |

Новых дефектов в правках не обнаружено; других изменений против диффа
первого ревью нет (`git status`: + `SeedBootstrapProcessTests.cs`,
+ правки `plan.md`, правки N2–N5 в уже числящихся файлах §6).

## Гейты (подтверждение по свежим логам, без запуска)

| Гейт | Лог | Результат |
|---|---|---|
| Release-сборка | `build.log` (01:06) | `Build succeeded`, 0 Warning(s), 0 Error(s) |
| Юниты EtcdNode | `units.log` (01:07) | Passed! Failed 0, Passed **321**, Skipped 0 |
| Юниты Shared.Docker | `shared-docker.log` (01:07) | Passed! Failed 0, Passed 75, Skipped 0 |
| E2ePrepare | `e2eprepare.log` (01:07) | `[PHASE] e2e-prepare: done`; образы etcdnode/panel/probe present |
| Интеграции EtcdNode | `integration.log` (01:13) | Passed! Failed 0, Passed 55, Skipped 0 (6 m 8 s) |
| Чистота docker | `integration-precheck.log`, `cleanup-before.log`, `cleanup.log` (01:13–01:14) | контейнеры/тома/сети — пусто до и после |

`git diff --check` — чист. Скипов/ретраев в правках нет; новый тест —
хранитель без ослаблений.

## Вердикт

**Принимается.** Открытых пунктов: 0. Критично 0, высокая 0, средняя 0,
низкая 0, NIT 0.

## Итог

Все пункты первого ревью N1–N5 закрыты (таблица выше); счётчики гейтов
подтверждены свежими логами; состав диффа — в границах §6 плана (включая
добавленный в план `SeedBootstrapProcessTests.cs`).
