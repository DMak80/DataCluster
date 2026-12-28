# Решение: передача имени ветки при компиляции тестового проекта этапа 9

Статус: разбор завершён. Канон, код, план и спека НЕ правятся.

## 1. Фактическое состояние

- `src/tests/BranchImageTag.cs:14-67`: `Current` = `BranchImageName.Sanitize(BranchFor(Root))`, `Image(repository)` = `$"{repository}:{Current}"`; `BranchFor(root)` (`:79-92`) читает `<gitdir>/HEAD` (в т.ч. через файл `.git` вида `gitdir: …`) и возвращает имя ветки из `ref: refs/heads/<ветка>`, при detached HEAD — `""` (что ведёт к fail-fast в `BranchImageName.Sanitize`, `:45-47`). Никакого compile-time параметра в файле нет, файл общий для 5 проектов (`DataCluster.E2ePrepare`, `EtcdNode.IntegrationTests`, `AdminPanel.IntegrationTests`, `S3Worker.IntegrationTests`, `S3Worker.UnitTests`) и зафиксирован в плане как «не трогать» (`stage-9/plan.md:102`).
- `src/tests/DataCluster.S3Worker.UnitTests/ImageHarnessTests.cs:13-15`: единственный в `src/` хардкод имени ветки (`grep -rn 'feat-s3worker-stage-8' src/` → 1 совпадение) — `[Fact] BranchTag_ForCurrentWorktree_IsFeatS3workerStage8`, проверяющий `BranchImageTag.Current.Should().Be("feat-s3worker-stage-8")`. Единственный другой `[Fact]` (`:8-11`) проверяет регистрацию `"s3worker"` в `InputsFingerprint`.
- `src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj:1-30`: `Microsoft.NET.Sdk`, `TargetFramework` и `TreatWarningsAsErrors=true` из `src/Directory.Build.props:1-9`; `<Compile Include="..\BranchImageTag.cs" Link="BranchImageTag.cs" />` (`:9`), `ProjectReference` на `DataCluster.Shared.Core` (`:27`) — значит доступен `DataCluster.Shared.Core.Docker.BranchImageName` (`src/DataCluster.Shared.Core/Docker/BranchImageName.cs:12-49`). Никаких `DefineConstants`, `AssemblyMetadata` или пользовательских целей MSBuild в проекте нет; `GenerateAssemblyInfo` по умолчанию `true`.
- `arch/etcdnode/processes/m-branch-image-tag.md:14-42`, `:58-69`: харнесс ДО сборки выводит тег из git-ветки worktree (`.git`-каталог или `gitdir:`), санитизирует по `[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}`, detached HEAD/`NO_BRANCH` → fail-fast без отката на `:dev`; `DataCluster.E2ePrepare` всегда берёт тег из ветки, а не из env; `DC_IMAGE_TAG` — только для контейнеров. Контракт расхождений с кодом не имеет.
- `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md:102`: «не трогать» включает `src/tests/BranchImageTag.cs`, `src/tests/DataCluster.E2ePrepare/Program.cs`, `spec.md`, `arch/etcdnode/**`; `ImageHarnessTests.cs` и `.csproj` тест-проекта не перечислены ни в «не трогать», ни в карте §3.1–§3.2. План §6:304–305 гейты сборки/тестов, §4:127,161,172,209,220,223,234,236,247,262 — команды сборки тест-проекта; `dotnet test` везде только `--no-build`.
- `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/task2-artifact.md:63-69`: зафиксирован отказ полной серии `Failed: 1, Passed: 39, Total: 40` только на этом тесте; правка вне скоупа Task 2 не вносилась.

## 2. Точное решение: передача имени ветки параметром компиляции

**Механизм:** MSBuild-свойство `ExpectedBranch`, передаваемое в команде `dotnet build` через `-p:ExpectedBranch=<имя ветки>`, запекается в компилируемую тестовую сборку как атрибут `[assembly: System.Reflection.AssemblyMetadata("ExpectedBranch", "<имя ветки>")]` и читается тестом из собственной сборки. Никакой хардкод в `.cs` и никакого чтения ожидаемого значения из env/времени выполнения теста.

**Почему `AssemblyMetadata`, а не `DefineConstants`:** имена веток содержат `-` (`feat-s3worker-stage-9`), что не является допустимым идентификатором C#-препроцессора, поэтому `-p:DefineConstants` не может перенести точное имя ветки в код. SDK 11.0.100 (`/usr/local/share/dotnet/sdk/11.0.100/Sdks/Microsoft.NET.Sdk/targets/Microsoft.NET.GenerateAssemblyInfo.targets:38,124-127,171-203`) штатно поддерживает `<AssemblyMetadata Include="…" Value="…" />`, экранирует строковый литерал через `WriteCodeFragment` и хеширует значения атрибутов в `AssemblyInfoInputs.cache`, поэтому смена `-p:ExpectedBranch` вызывает перегенерацию `AssemblyInfo.cs` и перекомпиляцию даже на инкрементальной сборке.

**Фрагмент для `src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj`:**

```xml
    <ItemGroup Condition="'$(ExpectedBranch)' != ''">
        <AssemblyMetadata Include="ExpectedBranch" Value="$(ExpectedBranch)" />
    </ItemGroup>

    <Target Name="RequireExpectedBranch" BeforeTargets="PrepareForBuild">
        <Error Condition="'$(ExpectedBranch)' == ''"
               Text="ExpectedBranch is required: pass -p:ExpectedBranch=<branch-name> to dotnet build." />
    </Target>
```

**Фрагмент для `src/tests/DataCluster.S3Worker.UnitTests/ImageHarnessTests.cs`:**

```csharp
using System.Reflection;
using DataCluster.Shared.Core.Docker;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class ImageHarnessTests
{
    private static string ExpectedBranch => typeof(ImageHarnessTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "ExpectedBranch")
        .Value!;

    [Fact]
    public void S3Worker_Fingerprint_IsRegistered()
        => ((Action)(() => BranchImageTag.InputsFingerprint(BranchImageTag.Root, "s3worker")))
           .Should().NotThrow();

    [Fact]
    public void BranchTag_ForCurrentWorktree_MatchesCompiledBranch()
    {
        var expectedBranch = ExpectedBranch;
        var expectedTag = BranchImageName.Sanitize(expectedBranch);
        BranchImageTag.BranchFor(BranchImageTag.Root).Should().Be(expectedBranch);
        BranchImageTag.Current.Should().Be(expectedTag);
        BranchImageTag.Image("datacluster/s3worker")
            .Should().Be($"datacluster/s3worker:{expectedTag}");
    }
}
```

**Строгость проверки (не сравнение значения с самим собой):**
- Левая часть всех трёх ассертов — независимый рантайм-факт из git: `BranchImageTag.BranchFor(Root)` читает `<gitdir>/HEAD` (`BranchImageTag.cs:79-92`), `Current` санитизирует его (`:64`), `Image(...)` формирует имя образа (`:67`). `BranchImageTag.cs` **не меняется**, при сборке параметр в него не попадает.
- Правая часть — строка, зашитая в DLL на этапе компиляции из внешнего `-p:ExpectedBranch` (через `AssemblyMetadataAttribute`). Даже при `dotnet test --no-build` тест читает именно скомпилированное значение, а не текущий env.
- Проверка охватывает всю цепочку канона M §1: точное имя git-ветки → санитизированный тег → имя образа `datacluster/s3worker:<тег>`. Передача неверного `-p:ExpectedBranch=some-other-branch` даёт `Failed: 1`; detached HEAD даёт fail-fast из `BranchImageName.Sanitize` (канон `NO_BRANCH`); подмена `BranchImageTag.Current` на константу параметра сделала бы тест тавтологией и запрещена.

**Что происходит при отсутствии параметра:** цель `RequireExpectedBranch` (`BeforeTargets="PrepareForBuild"`) падает с `<Error>` → `dotnet build` завершается `EXIT≠0` до компиляции, артефакт тестовой DLL не обновляется; тихого дефолта (`dev`, `feat-s3worker-stage-8`) нет. Цель выполняется и при инкрементальной сборке, когда `CoreCompile` считается up-to-date, поэтому забытый параметр не может незаметно пройти.

**Передача значения:** `-p:ExpectedBranch=<имя ветки>` задаётся при каждой сборке, включающей тест-проект (значение приходит извне — из команды/CI/лида, в `.cs` и `.csproj` литерала ветки нет). Для этого worktree значение `feat-s3worker-stage-9`; чтобы не держать литерал даже в командах плана, допустима подстановка из git в момент вызова: `-p:ExpectedBranch="$(git rev-parse --abbrev-ref HEAD)"`. В обоих случаях `dotnet test ... --no-build` параметр НЕ принимает и НЕ пересобирает: проверка идёт по уже скомпилированному атрибуту (по требованию «сборка и тесты — отдельные команды, тесты только с `--no-build`», `plan.md:21`). Глобальное MSBuild-свойство, переданное в `dotnet build src/DataCluster.slnx`, безвредно для остальных проектов: `<AssemblyMetadata>` и `<Error>` объявлены только в `DataCluster.S3Worker.UnitTests.csproj`.

## 3. Полный перечень файлов и команд гейтов §6

### 3.1. Файлы, требующие правки

| № | Файл | Правка |
|---|---|---|
| 1 | `src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj` | Добавить `<AssemblyMetadata Include="ExpectedBranch" Value="$(ExpectedBranch)" />` (под Condition) и target `RequireExpectedBranch` с `<Error>` при пустом `ExpectedBranch` (код из §2) |
| 2 | `src/tests/DataCluster.S3Worker.UnitTests/ImageHarnessTests.cs` | Заменить хардкод `:15` на чтение `AssemblyMetadataAttribute("ExpectedBranch")` из собственной сборки; переименовать тест; три ассерта (`BranchFor`, `Current`, `Image`) с сохранением числа `[Fact]` = 2 |
| 3 | `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md` | §2: добавить строку нового пункта (счётчики не меняются: 2 факта → 2 факта, `S3Worker` = 86); §3.2: добавить строку про 2 файла тест-проекта; §3.3:102 уточнить границу «не трогать» — `src/tests/BranchImageTag.cs` остаётся в «не трогать», а `ImageHarnessTests.cs` и `DataCluster.S3Worker.UnitTests.csproj` выводятся из неё и передаются новому пункту; §4: добавить отдельный пункт (текст §5); §4:127,161,172,209,220,223,234,236,247,262 и §6:304 — передавать `-p:ExpectedBranch=<имя ветки>` во всех сборках, включающих тест-проект; §6:305 — пометка, что для `S3Worker` тесты `--no-build` используют DLL из гейта 1; §6:308 — добавить статические проверки отсутствия хардкода ветки и наличия `ExpectedBranch` в `.csproj`; §6:302 — добавить определение `ExpectedBranch` в перечень параметров сборки |

**Не трогать (сохранение границ):** `src/tests/BranchImageTag.cs`, `src/tests/DataCluster.E2ePrepare/Program.cs`, `arch/**`, `spec.md`, `src/Directory.Build.props`, `src/Directory.Packages.props`, `src/DataCluster.slnx`, остальные 7 тест-проектов и их `.csproj`.

### 3.2. Все команды, где требуется передача параметра

Параметр нужен **только в командах `dotnet build`**, которые компилируют `DataCluster.S3Worker.UnitTests.csproj` (прямо или через solution). Обозначение: `-p:ExpectedBranch=<имя ветки>` (в этом worktree `feat-s3worker-stage-9`, либо подстановка `"$(git rev-parse --abbrev-ref HEAD)"`).

| Место в плане | Команда / место | Что добавить |
|---|---|---|
| `plan.md:304`, гейт §6.1 | `dotnet build src/DataCluster.slnx -c Release --nologo` | `-p:ExpectedBranch=<имя ветки>` (свойство доходит до тест-проекта через solution) |
| `plan.md:305`, гейт §6.2 | `dotnet test src/tests/DataCluster.<P>.UnitTests -c Release --no-build --nologo` | **без параметра** (для `S3Worker` обязательно после гейта 1, собранного с параметром; `dotnet test --no-build` не перекомпилирует и `-p:` на нём не подействует) |
| `plan.md:306`, гейт §6.3 | `dotnet run --project src/tests/DataCluster.E2ePrepare -c Release` | без параметра (проект не компилирует `DataCluster.S3Worker.UnitTests`) |
| `plan.md:307`, гейт §6.4 | 3 интеграционные серии `--no-build` | без параметра (интеграционные проекты включают `BranchImageTag.cs` напрямую, но не UnitTests) |
| `plan.md:308`, гейт §6.5 | статические гейты | добавить: `grep -rn 'feat-s3worker-stage-8' src/tests/DataCluster.S3Worker.UnitTests/` → пусто (`EXIT=1`); `grep -c 'AssemblyMetadata Include="ExpectedBranch"' src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj` → `1`; `grep -c 'Name="RequireExpectedBranch"' src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj` → `1` |
| `plan.md:127`, Task 2 Шаг 1 | `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo` | `-p:ExpectedBranch=<имя ветки>` (иначе красная фаза упадёт не на `CS0246`, а на `RequireExpectedBranch`) |
| `plan.md:161`, Task 2 Шаг 3 | «Сборка и тесты ОТДЕЛЬНЫМИ командами (`--no-build`)» | `-p:ExpectedBranch=<имя ветки>` на команде `dotnet build`; `dotnet test --no-build` без параметра |
| `plan.md:172,209`, Task 3 Шаги 1/3 | «Сборка тест-проекта → FAIL», «Отдельные сборка и тесты» | `-p:ExpectedBranch=<имя ветки>` на `dotnet build` |
| `plan.md:220,223`, Task 4 Шаги 1/3 | то же | `-p:ExpectedBranch=<имя ветки>` на `dotnet build` |
| `plan.md:234,236`, Task 5 Шаги 1/3 | то же | `-p:ExpectedBranch=<имя ветки>` на `dotnet build` |
| `plan.md:247,262`, Task 6 Шаги 1/3 | то же | `-p:ExpectedBranch=<имя ветки>` на `dotnet build` |
| Новый пункт §4 | красная/зелёная сборка и негативные проверки | `-p:ExpectedBranch=<имя ветки>`; отдельно сборка с неверным именем и сборка без параметра (ожидаемо `EXIT≠0`) |

### 3.3. Ограничение на обход инфраструктуры

Все команды — в фоне, `job id` фиксируется, полный вывод в `/tmp/datacluster-stage9-checks/<name>.log`, env-префикс при самой команде (`NUGET_*_CACHE_PATH`, `-p:NuGetAudit=false` и т.п. по `plan.md:302`, `AGENTS.build.md`), без правок репозитория; `DOTNET_CLI_UI_LANGUAGE=en`.

## 4. Канон `arch/` и спека: нужны ли правки

- **Канон `arch/` — правок НЕ требует.** `arch/etcdnode/processes/m-branch-image-tag.md:14-42,58-69` описывает контракт хост-вывода тега из git-ветки и передачи `DC_IMAGE_TAG` в контейнеры; решение не меняет ни способ вычисления тега (`BranchImageTag.cs` не трогается), ни поведение `E2ePrepare`, ни контракт `DC_IMAGE_TAG`. Compile-time `ExpectedBranch` — внутренний параметр сборки одного юнит-тест-проекта (ожидаемое значение в ассерте), а не элемент контракта образов; в каноне его описывать не требуется. Граница «не трогать: `arch/etcdnode/**`» (`plan.md:102`) сохраняется.
- **Принятая спека `docs/superpowers/2026-12-20-datacluster-s3worker/spec.md` — правки НЕ требует.** Спека регламентирует гейты и образы (§7:381-394), но не определяет способ передачи ожидаемого имени ветки в юнит-тест; изменение касается только тестового харнесса и команд сборки этапа 9. Замечание вне скоупа (для сведения лида, не открытый вопрос): `spec.md:386-387` по-прежнему упоминает `:dev` для локально собираемых образов, тогда как канон M §1 и этап 8 уже используют тег ветки; это расхождение существовало до текущей задачи и данным решением не вводится.
- **Открытых вопросов для лида по канону/спеке нет.**

## 5. Готовый текст отдельного пункта плана этапа 9

Ниже — самодостаточный текст для вставки в `plan.md` §4 (нумерация Tasks 1–7 не меняется; выполняется сразу после Task 2, до первой сборки тест-проекта в Tasks 3–6; в §2 и §3.2 добавить 2 файла, в §3.3 уточнить границу «не трогать», в §6.1–§6.2 и в команды Tasks 2–6 добавить `-p:ExpectedBranch=<имя ветки>` на `dotnet build`).

---

### Task 8: Имя ветки как параметр компиляции для `ImageHarnessTests`

**Files:** modify `src/tests/DataCluster.S3Worker.UnitTests/ImageHarnessTests.cs`, `src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj`, `docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md` (§2, §3.2, §3.3, §4 команды Tasks 2–6, §6).

**Interfaces:** Consumes: `BranchImageTag.BranchFor(string root)`, `BranchImageTag.Current`, `BranchImageTag.Image(string repository)`, `BranchImageName.Sanitize(string branch)` (`src/DataCluster.Shared.Core/Docker/BranchImageName.cs:35`); MSBuild-свойство `ExpectedBranch` и `[assembly: System.Reflection.AssemblyMetadata("ExpectedBranch", …)]`. Produces: скомпилированная тестовая сборка с запечённым ожидаемым именем ветки; `src/tests/BranchImageTag.cs` и канон `arch/etcdnode/processes/m-branch-image-tag.md` НЕ меняются.

- [ ] **Шаг 1 (красная фаза).** В `ImageHarnessTests.cs` заменить хардкод `:15` на чтение `AssemblyMetadataAttribute("ExpectedBranch")` из `typeof(ImageHarnessTests).Assembly` (код из `task2-branchparam-decision.md` §2), переименовать тест в `BranchTag_ForCurrentWorktree_MatchesCompiledBranch` и добавить проверки `BranchFor`, `Current` и `Image("datacluster/s3worker")`; `.csproj` пока не трогать. Сборка в фоне с полным выводом в `/tmp/datacluster-stage9-checks/t8-red-build.log`:
  `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=<имя ветки> -p:NuGetAudit=false > /tmp/datacluster-stage9-checks/t8-red-build.log 2>&1; echo EXIT=$? >> /tmp/datacluster-stage9-checks/t8-red-build.log` → `EXIT=0`, `0 Warning(s), 0 Error(s)`; затем отдельно тесты `--no-build` в `/tmp/datacluster-stage9-checks/t8-red-test.log` → **FAIL** `EXIT≠0`, `Failed: 1`: `InvalidOperationException: Sequence contains no matching element` (атрибут `ExpectedBranch` ещё не генерируется). Причина красная и не относится к `BranchImageTag`.
- [ ] **Шаг 2 (реализация).** В `DataCluster.S3Worker.UnitTests.csproj` добавить `<AssemblyMetadata Include="ExpectedBranch" Value="$(ExpectedBranch)" />` под условием `'$(ExpectedBranch)' != ''` и target `RequireExpectedBranch` (`BeforeTargets="PrepareForBuild"`) с `<Error Condition="'$(ExpectedBranch)' == ''" Text="ExpectedBranch is required: pass -p:ExpectedBranch=<branch-name> to dotnet build." />` (точный код из `task2-branchparam-decision.md` §2). Литерал имени ветки в `.cs` и `.csproj` не вносить; значение передаётся извне в команде `dotnet build` (`<имя ветки>` = имя текущего worktree, для `feat-s3worker-stage-9` — `feat-s3worker-stage-9`, либо подстановка `"$(git rev-parse --abbrev-ref HEAD)"`).
- [ ] **Шаг 3 (зелёная фаза и проверка строгости).** Отдельные сборка и тесты, полный вывод в файлы:
  1. `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:ExpectedBranch=<имя ветки> -p:NuGetAudit=false > /tmp/datacluster-stage9-checks/t8-green-build.log 2>&1; echo EXIT=$? >> .../t8-green-build.log` → `EXIT=0`, `0 Warning(s), 0 Error(s)`.
  2. `dotnet test src/tests/DataCluster.S3Worker.UnitTests -c Release --no-build --nologo > /tmp/datacluster-stage9-checks/t8-green-test.log 2>&1; echo EXIT=$? >> .../t8-green-test.log` → `EXIT=0`, `Passed! - Failed: 0, Passed: N, Skipped: 0, Total: N` (N = текущее число фактов после Task 2/соответствующей задачи; число `[Fact]` в `ImageHarnessTests.cs` сохранено = 2, итоговый счётчик §6.2 = 86).
  3. **Негативная проверка «без параметра»:** `dotnet build src/tests/DataCluster.S3Worker.UnitTests -c Release --nologo -p:NuGetAudit=false > .../t8-no-param.log 2>&1; echo EXIT=$? >> .../t8-no-param.log` → `EXIT≠0`, сообщение `ExpectedBranch is required`.
  4. **Негативная проверка «не тавтология»:** `dotnet build ... -p:ExpectedBranch=wrong-branch` → `EXIT=0`, затем `dotnet test ... --no-build` → `Failed: 1` на `BranchTag_ForCurrentWorktree_MatchesCompiledBranch` (ожидаемое `wrong-branch`, фактическое имя ветки из git); после проверки обязательно пересобрать с корректным `<имя ветки>` и повторить полную серию → `Failed: 0`.
  5. Статика: `grep -rn 'feat-s3worker-stage-8' src/tests/DataCluster.S3Worker.UnitTests/` → пусто (`EXIT=1`); `grep -c 'AssemblyMetadata Include="ExpectedBranch"' src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj` → `1`; `grep -c 'Name="RequireExpectedBranch"' src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj` → `1`; `grep -c 'ExpectedBranch' src/tests/DataCluster.S3Worker.UnitTests/ImageHarnessTests.cs` → `3`; `git diff --check` → `EXIT=0`.

**Критерии готовности:** сборка тест-проекта с `-p:ExpectedBranch=<имя ветки>` без предупреждений; полная серия `DataCluster.S3Worker.UnitTests` без отказов и скипов; сборка без параметра падает до компиляции; сборка с неверным именем ветки проходит, а тест падает; хардкод имени ветки в `src/` отсутствует; все команды Tasks 2–6 и гейт §6.1 передают `-p:ExpectedBranch=<имя ветки>` на `dotnet build`, а `dotnet test ... --no-build` работает с уже запечённым значением.

**Негативные/граничные:** отсутствие `-p:ExpectedBranch` → fail-fast сборки; неверное имя ветки → fail теста; detached HEAD → fail-fast в `BranchImageName.Sanitize` (канон `NO_BRANCH`); переключение ветки без пересборки → `--no-build`-тест падает на расхождении скомпилированного атрибута и git-факта; инкрементальная сборка при смене параметра → `AssemblyInfoInputs.cache` пересчитывается SDK, атрибут обновляется.

**Риски и откат:** риск — подмена `BranchImageTag.Current` значением параметра превратила бы проверку в сравнение значения с самим собой; снят тем, что `BranchImageTag.cs` не трогается, а ассерт не позволяет менять харнесс. Риск — забытый параметр в одной из команд сборки этапа 9; снят `RequireExpectedBranch` (fail-fast) и статической проверкой команд. Откат: `git checkout -- src/tests/DataCluster.S3Worker.UnitTests/ImageHarnessTests.cs src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj docs/superpowers/2026-12-20-datacluster-s3worker/stage-9/plan.md` (до коммита в feature-ветке правки обратимы).

---

## 6. Открытые вопросы лиду

Открытых вопросов нет: канон `arch/` и принятая спека правок не требуют (§4). Рекомендация лиду по порядку внесения пункта в план: выполнять Task 8 сразу после Task 2 **до** сборок Tasks 3–6 и до гейтов §6, чтобы ни одна команда сборки тест-проекта не осталась без `-p:ExpectedBranch`.

## 7. Не проверено

Настоящий разбор не запускал сборок и тестов (по заданию «БЕЗ тяжёлых прогонов»); `<AssemblyMetadata>` и target `RequireExpectedBranch` проверены по исходникам SDK 11.0.100 (`Microsoft.NET.GenerateAssemblyInfo.targets:38,57-60,124-127,171-203`), но компиляция и прогон предложенного кода **не проверены**. Фактические счётчики полной серии на момент выполнения Task 8 и прохождение гейтов §6 этапа 9 проверяются исполнителем пункта.
