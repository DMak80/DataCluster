import { useState } from 'react';
import { Alert, Badge, Button, Card, Code, Group, Modal, Stack, Table, Text, Title } from '@mantine/core';
import { effectiveConfig, restartEtcdNode, useWorkers } from '../api/queries';
import { LoadState } from '../components/LoadState';
import { formatUnix, formatUptime } from '../utils/format';
import { applyStatus } from '../utils/workerApplyStatus';

export function WorkersPage() {
  const query = useWorkers();
  const [config, setConfig] = useState<string | null>(null);
  const [pendingRestart, setPendingRestart] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  async function loadConfig() {
    setError(null);
    try {
      setConfig(JSON.stringify(await effectiveConfig(), null, 2));
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Ошибка');
    }
  }

  async function restart(id: string) {
    setError(null);
    try {
      await restartEtcdNode(id);
      await query.refetch();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Ошибка');
    }
  }

  function mutationGate(worker: NonNullable<typeof query.data>['workers'][number]) {
    const ownCert = worker.certs.find((cert) => cert.isOwn);
    const enabled = Boolean(worker.targetCert) && ownCert?.valid === true;
    const reason = !worker.targetCert
      ? 'целевой серт агента отсутствует'
      : !ownCert
        ? 'клиентский серт панели не найден'
        : !ownCert.valid
          ? ownCert.reason ?? 'клиентский серт панели невалиден'
          : null;
    return { enabled, reason };
  }

  return (
    <Stack>
      <Title order={3}>Воркеры</Title>
      <LoadState loading={query.isLoading} error={query.error} />
      {error && <Alert color="red">{error}</Alert>}
      {query.data?.workers.map((worker) => {
        const gate = mutationGate(worker);
        return (
          <Card withBorder key={worker.worker}>
            <Title order={4}>{worker.worker}</Title>
            {gate.reason && <Alert color="yellow" mt="sm">{gate.reason} — мутации недоступны</Alert>}
            <Table mt="sm">
              <Table.Thead><Table.Tr><Table.Th>Инстанс</Table.Th><Table.Th>URL</Table.Th><Table.Th>Uptime</Table.Th><Table.Th>Health</Table.Th><Table.Th>Серт</Table.Th><Table.Th /></Table.Tr></Table.Thead>
              <Table.Tbody>
                {worker.instances.map((instance) => {
                  const status = applyStatus(worker.targetCert?.thumbprint ?? null, instance.certThumbprint);
                  return (
                    <Table.Tr key={instance.instance}>
                      <Table.Td>{instance.instance}</Table.Td>
                      <Table.Td>{instance.url}</Table.Td>
                      <Table.Td>{formatUptime(instance.sinceUnix)}</Table.Td>
                      <Table.Td><Badge color={instance.health === 'healthy' ? 'green' : 'red'}>{instance.health ?? '—'}</Badge></Table.Td>
                      <Table.Td>
                        <Badge color={status === 'applied' ? 'green' : status === 'pending-restart' ? 'yellow' : 'gray'}>
                          {status === 'pending-restart' ? 'требуется перезапуск' : status}
                        </Badge>
                      </Table.Td>
                      <Table.Td>
                        <Button size="xs" variant="light" disabled={!gate.enabled} onClick={() => setPendingRestart(instance.instance)}>
                          Рестарт
                        </Button>
                      </Table.Td>
                    </Table.Tr>
                  );
                })}
              </Table.Tbody>
            </Table>
            <Group mt="md">
              <Button variant="light" disabled={!gate.enabled} onClick={loadConfig}>Эффективный конфиг</Button>
            </Group>
            {config && <Code block mt="sm">{config}</Code>}
            <Title order={5} mt="md">Серты</Title>
            <Text size="xs" c="dimmed">Серты не выпускаются из панели.</Text>
            <Table mt="xs">
              <Table.Thead><Table.Tr><Table.Th>Имя</Table.Th><Table.Th>Тип</Table.Th><Table.Th>Статус</Table.Th><Table.Th>Причина</Table.Th></Table.Tr></Table.Thead>
              <Table.Tbody>
                {worker.certs.map((cert) => (
                  <Table.Tr key={cert.name}>
                    <Table.Td>{cert.name}</Table.Td>
                    <Table.Td>{cert.isServer ? 'server' : cert.isOwn ? 'own client' : 'client'}</Table.Td>
                    <Table.Td><Badge color={cert.valid ? 'green' : 'red'}>{cert.valid ? 'valid' : 'invalid'}</Badge></Table.Td>
                    <Table.Td>{cert.reason ?? '—'}</Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
            {worker.targetCert && (
              <Text size="xs" c="dimmed" mt="sm">
                Целевой серт: {worker.targetCert.subject}, до {formatUnix(worker.targetCert.notAfterUnix)}
              </Text>
            )}
          </Card>
        );
      })}

      <Modal opened={pendingRestart !== null} onClose={() => setPendingRestart(null)} title="Подтвердите рестарт">
        <Stack>
          <Text>Перезапустить агент {pendingRestart}? Контейнер EtcdNode будет остановлен и поднят docker-политикой.</Text>
          <Group justify="flex-end">
            <Button variant="default" onClick={() => setPendingRestart(null)}>Отмена</Button>
            <Button
              color="red"
              onClick={() => {
                const id = pendingRestart;
                setPendingRestart(null);
                if (id) void restart(id);
              }}
            >
              Рестарт
            </Button>
          </Group>
        </Stack>
      </Modal>
    </Stack>
  );
}
