# AGENTS.runtime.md — запуск и развёртывание

⚠️ **Компоненты — только в Docker, хост-процессов нет:** агент EtcdNode в
`etcdNode` (`datacluster/etcdnode:dev`), seed — `deploy/etcd`, managed-узлы
поднимает агент через docker API.

⚠️ **Панель старта — docker-only, `127.0.0.1:5080`, без логина.** Контракт и
ограничения — [arch/startup-panel/README.md](arch/startup-panel/README.md);
конфигурация контура из `/settings/**` —
[arch/etcdnode/00-etcd-contract.md](arch/etcdnode/00-etcd-contract.md).

**Админ-панель** (`adminpanel`) — управляемый сервис EtcdNode, docker-only;
отдельного compose нет. Детали — [arch/adminpanel/README.md](arch/adminpanel/README.md).

**Приёмка задач по панели/развёртыванию:** Release-сборка → юнит-серии
(вкл. панель) → `DataCluster.E2ePrepare` (etcdnode, startup-panel, adminpanel) →
интеграционные серии → приёмочный прогон панели (compose → старт → проверки →
повторный старт → export → stop → зачистка). `POST /api/check` проверяет docker
и образы `datacluster/etcdnode:dev`, `datacluster/adminpanel:dev`; артефакты —
`/tmp/datacluster-<run>-<guid>/commands.log`.
