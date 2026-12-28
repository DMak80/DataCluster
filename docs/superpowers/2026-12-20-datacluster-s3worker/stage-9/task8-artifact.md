# Артефакт Task 8: Имя ветки как параметр компиляции для `ImageHarnessTests`

**Worktree:** `.worktrees/feat-s3worker-stage-9`, ветка `feat-s3worker-stage-9`, база `8e895f9`.
**Файлы в правке:** `src/tests/DataCluster.S3Worker.UnitTests/ImageHarnessTests.cs`, `src/tests/DataCluster.S3Worker.UnitTests/DataCluster.S3Worker.UnitTests.csproj`.
**Границы:** `src/tests/BranchImageTag.cs`, `arch/**`, `spec.md`, `plan.md` не трогаются; не коммитить, не мержить, не пушить.

## План работы

- [x] Шаг 1: красная фаза — правка `ImageHarnessTests.cs`, сборка с `-p:ExpectedBranch`, провал теста на отсутствующем атрибуте
- [x] Шаг 2: реализация — `AssemblyMetadata` + `RequireExpectedBranch` в `.csproj`
- [x] Шаг 3: зелёная фаза и негативные проверки (`без параметра`, `wrong-branch`), повторная сборка с корректной веткой и полная серия, статические проверки

## Результаты

### Шаг 1 — красная фаза

`ImageHarnessTests.cs` приведён к коду из `task2-branchparam-decision.md` §2: свойство `ExpectedBranch` читает `AssemblyMetadataAttribute("ExpectedBranch")` из `typeof(ImageHarnessTests).Assembly`, тест переименован в `BranchTag_ForCurrentWorktree_MatchesCompiledBranch`, добавлены ассерты `BranchFor`, `Current`, `Image("datacluster/s3worker")`; число `[Fact]` сохранено = 2. `.csproj` не трогался.

- `t8-red-build.log`: `EXIT=0`, `0 Warning(s), 0 Error(s)` (сборка с `-p:ExpectedBranch="$(git rev-parse --abbrev-ref HEAD)"`, `-p:NuGetAudit=false`).
- `t8-red-test.log`: `EXIT=1`, `Failed: 1, Passed: 39, Skipped: 0, Total: 40`; `System.InvalidOperationException : Sequence contains no matching element` в `get_ExpectedBranch()` — атрибут `ExpectedBranch` ещё не генерируется. Причина красная и не относится к `BranchImageTag`.

### Шаг 2 — реализация

В `DataCluster.S3Worker.UnitTests.csproj` добавлены (код из `task2-branchparam-decision.md` §2 с обязательным XML-экранированием `&lt;`/`&gt;` в атрибуте `Text`):

```xml
    <ItemGroup Condition="'$(ExpectedBranch)' != ''">
        <AssemblyMetadata Include="ExpectedBranch" Value="$(ExpectedBranch)" />
    </ItemGroup>

    <Target Name="RequireExpectedBranch" BeforeTargets="PrepareForBuild">
        <Error Condition="'$(ExpectedBranch)' == ''"
               Text="ExpectedBranch is required: pass -p:ExpectedBranch=&lt;branch-name&gt; to dotnet build." />
    </Target>
```

Литерал имени ветки в `.cs` и `.csproj` не вносился; значение передаётся извне в команде `dotnet build`.

### Шаг 3 — зелёная фаза и проверка строгости

Все команды — в фоне, сборка и тесты отдельными командами, полный вывод в `/tmp/datacluster-stage9-checks/t8-*.log`, `echo EXIT=$? >> <лог>`, ожидание ≤ 30 с. Значение параметра подставлялось из git: `"-p:ExpectedBranch=$(git rev-parse --abbrev-ref HEAD)"` = `feat-s3worker-stage-9`.

1. `t8-green-build.log`: `EXIT=0`, `0 Warning(s), 0 Error(s)`.
2. `t8-green-test.log`: `EXIT=0`, `Passed! - Failed: 0, Passed: 40, Skipped: 0, Total: 40`.
3. Негативная проверка «без параметра» (`t8-no-param.log`): `EXIT=1`, `DataCluster.S3Worker.UnitTests.csproj(36,9): error : ExpectedBranch is required: pass -p:ExpectedBranch=<branch-name> to dotnet build.`, `0 Warning(s), 1 Error(s)` — fail-fast до компиляции (XML-экранирование `&lt;`/`&gt;` в `Text` работает: `MSB4025` нет).
4. Негативная проверка «не тавтология»:
   - `t8-wrong-branch-build.log`: `-p:ExpectedBranch=wrong-branch` → `EXIT=0`, `0 Warning(s), 0 Error(s)` (инкрементальная перегенерация `AssemblyInfo.cs` сработала).
   - `t8-wrong-branch-test.log`: `EXIT=1`, `Failed: 1, Passed: 39, Skipped: 0, Total: 40`; `BranchTag_ForCurrentWorktree_MatchesCompiledBranch`: `Expected BranchImageTag.BranchFor(BranchImageTag.Root) to be the same string ... "feat-s3worker-stage-…" / "wrong-branch"` — проверка не сравнение значения с самим собой.
5. Обязательная повторная сборка с корректным именем ветки и повтор полной серии:
   - `t8-rebuild-build.log`: `EXIT=0`, `0 Warning(s), 0 Error(s)`.
   - `t8-rebuild-test.log`: `EXIT=0`, `Passed! - Failed: 0, Passed: 40, Skipped: 0, Total: 40`.
6. Статика (`t8-static-checks.log`, итог `EXIT=0`):
   - `grep -rn 'feat-s3worker-stage-8' src/tests/DataCluster.S3Worker.UnitTests/` → пусто, `EXIT=1`.
   - `grep -c 'AssemblyMetadata Include="ExpectedBranch"' .../DataCluster.S3Worker.UnitTests.csproj` → `1`.
   - `grep -c 'Name="RequireExpectedBranch"' .../DataCluster.S3Worker.UnitTests.csproj` → `1`.
   - `grep -c 'ExpectedBranch' .../ImageHarnessTests.cs` → `3`.
   - `git diff --check` → `EXIT=0`.
7. Контроль диффа (`t8-final-diff.log`): правки только в двух целевых файлах; `grep -rn 'feat-s3worker-stage-8' src/` → пусто (`EXIT=1`); `git rev-parse --abbrev-ref HEAD` → `feat-s3worker-stage-9`.

### Итог и «не проверено»

Task 8 выполнена целиком: имя ветки запекается в тестовую сборку через `-p:ExpectedBranch` → `[assembly: AssemblyMetadata("ExpectedBranch", …)]`, хардкод имени ветки из `src/` удалён, проверка остаётся строгой (три ассерта против независимого git-факта `BranchImageTag`). Итоговое состояние рабочего дерева: полная серия `40/40` (`Failed: 0, Skipped: 0`) после сборки с корректным `feat-s3worker-stage-9` (на этом артефакт сборки не перезаписывался другими задачами). `src/tests/BranchImageTag.cs`, `arch/**`, `spec.md`, `plan.md` не трогались; коммит/мерж/пуш не выполнялись.

Не проверено: detached HEAD и переключение ветки без пересборки (граничные сценарии из плана, требующие смены состояния git worktree); гейты §6 и сборки Tasks 3–7 выполняются лидом/соответствующими задачами.
