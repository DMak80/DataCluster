import { useState } from 'react';
import { Alert, Badge, Button, Card, Code, Group, Stack, Table, Text, TextInput, Title } from '@mantine/core';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError } from '../api/client';
import type { WorkerServerCertResponseDto, WorkerType } from '../api/dto';
import {
  effectiveConfig,
  getActiveWorkerAddresses,
  getWorkerAddresses,
  getWorkerServerCert,
  postWorkerServerCert,
  putWorkerCount,
  useWorkers,
} from '../api/queries';
import { LoadState } from '../components/LoadState';
import { formatUnix, formatUptime } from '../utils/format';
import { applyStatus } from '../utils/workerApplyStatus';
import { certErrorAlertMessage, certErrorInstances } from '../utils/workerCertAlert';
import { certSummary, hasServerCertUi, parseCountInput } from '../utils/workerManagement';

const WORKER_TYPES: WorkerType[] = ['etcdnode', 's3worker'];

function errorMessage(e: unknown): string {
  if (e instanceof ApiError) {
    const detail = e.detail ?? e.title;
    return detail ? `HTTP ${e.status}: ${detail}` : `HTTP ${e.status}`;
  }
  return e instanceof Error ? e.message : 'Ошибка';
}

function WorkerManagementSection({ type }: { type: WorkerType }) {
  const queryClient = useQueryClient();
  const [count, setCount] = useState('');
  const [cert, setCert] = useState<{ response: WorkerServerCertResponseDto; mode: 'get' | 'post' } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const addresses = useQuery({
    queryKey: ['worker-addresses', type],
    queryFn: () => getWorkerAddresses(type),
  });
  const activeAddresses = useQuery({
    queryKey: ['worker-active-addresses', type],
    queryFn: () => getActiveWorkerAddresses(type),
  });

  async function submitCount() {
    const parsed = parseCountInput(count);
    if (parsed === null) {
      setError('Количество должно быть неотрицательным целым числом');
      return;
    }
    setError(null);
    try {
      await putWorkerCount(type, parsed);
      setCount('');
      await queryClient.invalidateQueries({ queryKey: ['worker-addresses', type] });
      await queryClient.invalidateQueries({ queryKey: ['worker-active-addresses', type] });
    } catch (e) {
      setError(errorMessage(e));
    }
  }

  async function checkCerts() {
    setError(null);
    try {
      setCert({ response: await getWorkerServerCert(type), mode: 'get' });
    } catch (e) {
      setError(errorMessage(e));
    }
  }

  async function generateCerts() {
    setError(null);
    try {
      setCert({ response: await postWorkerServerCert(type), mode: 'post' });
    } catch (e) {
      setError(errorMessage(e));
    }
  }

  return (
    <Card withBorder>
      <Title order={4}>Управление воркерами: {type}</Title>
      <Group mt="sm" align="flex-end">
        <TextInput
          label="Количество"
          value={count}
          onChange={(event) => setCount(event.currentTarget.value)}
          placeholder="0"
        />
        <Button onClick={() => void submitCount()}>Задать количество</Button>
      </Group>
      {error && <Alert color="red" mt="sm">{error}</Alert>}
      <LoadState loading={addresses.isLoading} error={addresses.error} />
      <Table mt="sm">
        <Table.Thead>
          <Table.Tr>
            <Table.Th>Инстанс</Table.Th>
            <Table.Th>Адрес</Table.Th>
            <Table.Th>Статус</Table.Th>
            <Table.Th>Лидер</Table.Th>
            <Table.Th>Последняя отметка</Table.Th>
          </Table.Tr>
        </Table.Thead>
        <Table.Tbody>
          {(addresses.data?.items ?? []).map((item) => (
            <Table.Tr key={item.instance}>
              <Table.Td>{item.instance}</Table.Td>
              <Table.Td>{item.address}</Table.Td>
              <Table.Td>
                <Badge color={item.status === 'ACTIVE' ? 'green' : item.status === 'STALE' ? 'yellow' : 'red'}>
                  {item.status}
                </Badge>
              </Table.Td>
              <Table.Td>{item.leader ? 'да' : 'нет'}</Table.Td>
              <Table.Td>{formatUnix(item.last_seen_unix)}</Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
      <Text size="xs" fw={600} mt="md">Активные адреса для канала 2</Text>
      <LoadState loading={activeAddresses.isLoading} error={activeAddresses.error} />
      <Table mt="xs">
        <Table.Thead>
          <Table.Tr>
            <Table.Th>Инстанс</Table.Th>
            <Table.Th>Адрес</Table.Th>
          </Table.Tr>
        </Table.Thead>
        <Table.Tbody>
          {(activeAddresses.data?.items ?? []).map((item) => (
            <Table.Tr key={item.instance}>
              <Table.Td>{item.instance}</Table.Td>
              <Table.Td>{item.address}</Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
      {hasServerCertUi(type) && (
        <>
          <Group mt="md">
            <Button variant="light" onClick={() => void checkCerts()}>Проверить серты</Button>
            <Button variant="light" onClick={() => void generateCerts()}>Сгенерировать серты</Button>
          </Group>
          <Text size="xs" c="dimmed" mt="sm">Закрытый ключ и главный CA не отдаются.</Text>
          {cert && (
            <>
              <Text size="xs" mt="xs">{certSummary(cert.response, cert.mode)}</Text>
              <Table mt="xs">
                <Table.Thead>
                  <Table.Tr>
                    <Table.Th>Инстанс</Table.Th>
                    <Table.Th>Серт</Table.Th>
                    <Table.Th>Обновлён</Table.Th>
                  </Table.Tr>
                </Table.Thead>
                <Table.Tbody>
                  {cert.response.items.map((item) => (
                    <Table.Tr key={item.instance}>
                      <Table.Td>{item.instance}</Table.Td>
                      <Table.Td>
                        <Badge
                          color={cert.mode === 'get'
                            ? item.generated ? 'green' : 'red'
                            : item.generated ? 'green' : 'gray'}
                        >
                          {cert.mode === 'get'
                            ? item.generated ? 'обеспечен' : 'отсутствует'
                            : item.generated ? 'выпущен' : 'без выпуска'}
                        </Badge>
                      </Table.Td>
                      <Table.Td>{formatUnix(item.updated_unix ?? null)}</Table.Td>
                    </Table.Tr>
                  ))}
                </Table.Tbody>
              </Table>
            </>
          )}
        </>
      )}
    </Card>
  );
}

export function WorkersPage() {
  const query = useWorkers();
  const [config, setConfig] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  // Баннер живёт всё время расхождения отпечатков, без состояния закрытия.
  const certAlert = certErrorAlertMessage(query.data ? certErrorInstances(query.data) : []);

  async function loadConfig() {
    setError(null);
    try {
      setConfig(JSON.stringify(await effectiveConfig(), null, 2));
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
      {certAlert && <Alert color="red" mt="sm">{certAlert}</Alert>}
      {error && <Alert color="red">{error}</Alert>}
      <Title order={4}>Управление воркерами</Title>
      {WORKER_TYPES.map((type) => <WorkerManagementSection key={type} type={type} />)}
      {query.data?.workers.map((worker) => {
        const gate = mutationGate(worker);
        return (
          <Card withBorder key={worker.worker}>
            <Title order={4}>{worker.worker}</Title>
            {gate.reason && <Alert color="yellow" mt="sm">{gate.reason} — мутации недоступны</Alert>}
            <Table mt="sm">
              <Table.Thead><Table.Tr><Table.Th>Инстанс</Table.Th><Table.Th>URL</Table.Th><Table.Th>Uptime</Table.Th><Table.Th>Health</Table.Th><Table.Th>Серт</Table.Th></Table.Tr></Table.Thead>
              <Table.Tbody>
                {worker.instances.map((instance) => {
                  const status = applyStatus(instance.targetCertThumbprint, instance.certThumbprint);
                  return (
                    <Table.Tr key={instance.instance}>
                      <Table.Td>{instance.instance}</Table.Td>
                      <Table.Td>{instance.url}</Table.Td>
                      <Table.Td>{formatUptime(instance.sinceUnix)}</Table.Td>
                      <Table.Td><Badge color={instance.health === 'healthy' ? 'green' : 'red'}>{instance.health ?? '—'}</Badge></Table.Td>
                      <Table.Td>
                        <Badge color={status === 'applied' ? 'green' : status === 'cert-error' ? 'red' : 'gray'}>
                          {status === 'applied' ? 'применён' : status === 'cert-error' ? 'ошибка серта' : '—'}
                        </Badge>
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
    </Stack>
  );
}
