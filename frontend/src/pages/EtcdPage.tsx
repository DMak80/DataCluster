import { useState } from 'react';
import { Alert, Badge, Button, Card, Group, NumberInput, Stack, Table, Text, Title } from '@mantine/core';
import { putEtcdConfig, useEtcd, useWorkers } from '../api/queries';
import { LoadState } from '../components/LoadState';
import { formatBytes, formatUnix } from '../utils/format';
import { leaderLabel } from '../utils/etcdMembers';

export function EtcdPage() {
  const query = useEtcd();
  const workersQuery = useWorkers();
  const [nodes, setNodes] = useState<number>(3);
  const [message, setMessage] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const data = query.data;

  const worker = workersQuery.data?.workers[0];
  const ownCert = worker?.certs.find((cert) => cert.isOwn);
  const mutationsEnabled = Boolean(worker?.targetCert) && ownCert?.valid === true;
  const mutationReason = !worker?.targetCert
    ? 'целевой серт агента отсутствует'
    : !ownCert
      ? 'клиентский серт панели не найден'
      : !ownCert.valid
        ? ownCert.reason ?? 'клиентский серт панели невалиден'
        : null;

  async function submit() {
    setMessage(null);
    setError(null);
    try {
      await putEtcdConfig(nodes);
      setMessage('Декларация отправлена агенту');
      await query.refetch();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Ошибка');
    }
  }

  return (
    <Stack>
      <Title order={3}>etcd</Title>
      <LoadState loading={query.isLoading || workersQuery.isLoading} error={query.error ?? workersQuery.error} />
      {data && (
        <>
          <Card withBorder>
            <Group>
              <Text>Лидер: {leaderLabel(data.members)}</Text>
              <Text>N: {data.declaredNodes ?? '—'}</Text>
              <Badge color={data.quorumSuspected ? 'red' : 'green'}>
                {data.quorumSuspected ? 'кворум под вопросом' : 'кворум есть'}
              </Badge>
              <Text size="xs" c="dimmed">Обновлено: {formatUnix(Math.floor(new Date(data.lastRefreshUtc).getTime() / 1000))}</Text>
            </Group>
          </Card>

          <Title order={5}>Member list</Title>
          <Table>
            <Table.Thead>
              <Table.Tr>
                <Table.Th>ID</Table.Th>
                <Table.Th>Имя</Table.Th>
                <Table.Th>Peer URLs</Table.Th>
                <Table.Th>Client URLs</Table.Th>
                <Table.Th>Лидер</Table.Th>
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {data.members.map((member) => (
                <Table.Tr key={member.id}>
                  <Table.Td>{member.id}</Table.Td>
                  <Table.Td>{member.name ?? '—'}</Table.Td>
                  <Table.Td>{member.peerUrls.join(', ') || '—'}</Table.Td>
                  <Table.Td>{member.clientUrls.join(', ') || '—'}</Table.Td>
                  <Table.Td>{member.isLeader ? <Badge color="green">leader</Badge> : '—'}</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>

          <Title order={5}>Endpoints</Title>
          <Table>
            <Table.Thead><Table.Tr><Table.Th>URL</Table.Th><Table.Th>Доступен</Table.Th><Table.Th>Лидер</Table.Th><Table.Th>DB</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>
              {data.endpoints.map((endpoint) => (
                <Table.Tr key={endpoint.url}>
                  <Table.Td>{endpoint.url}{endpoint.active ? ' (активный)' : ''}</Table.Td>
                  <Table.Td><Badge color={endpoint.reachable ? 'green' : 'red'}>{String(endpoint.reachable)}</Badge></Table.Td>
                  <Table.Td>{endpoint.leaderMemberId ?? '—'}</Table.Td>
                  <Table.Td>{formatBytes(endpoint.dbSizeBytes)}</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>

          <Title order={5}>Alarms</Title>
          <Table>
            <Table.Thead><Table.Tr><Table.Th>Member ID</Table.Th><Table.Th>Тип</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>
              {data.alarms.length === 0
                ? <Table.Tr><Table.Td colSpan={2}>Активных alarms нет</Table.Td></Table.Tr>
                : data.alarms.map((alarm) => (
                  <Table.Tr key={`${alarm.memberId}:${alarm.type}`}>
                    <Table.Td>{alarm.memberId}</Table.Td>
                    <Table.Td><Badge color="red">{alarm.type}</Badge></Table.Td>
                  </Table.Tr>
                ))}
            </Table.Tbody>
          </Table>

          <Title order={5}>Managed-узлы</Title>
          <Table>
            <Table.Thead><Table.Tr><Table.Th>K</Table.Th><Table.Th>State</Table.Th><Table.Th>Placed on</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>
              {data.nodes.map((node) => (
                <Table.Tr key={node.k}>
                  <Table.Td>{node.k}</Table.Td>
                  <Table.Td>{node.state ?? '—'}</Table.Td>
                  <Table.Td>{node.placedOn ?? '—'}</Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>

          <Title order={5}>DR-снапшоты</Title>
          <Card withBorder>
            {data.snapshots ? (
              <Group>
                <Badge color={data.snapshots.state === 'OK' ? 'green' : 'red'}>{data.snapshots.state ?? '—'}</Badge>
                <Text>Последняя выгрузка: {formatUnix(data.snapshots.lastUploadedUnix)}</Text>
                <Text>Объект: {data.snapshots.lastObject ?? '—'}</Text>
                <Text>Размер: {formatBytes(data.snapshots.sizeBytes)}</Text>
                <Text>Интервал: {data.snapshots.intervalMin ?? '—'} мин</Text>
                {data.snapshots.error && <Text c="red">{data.snapshots.error}</Text>}
              </Group>
            ) : <Text c="dimmed">Статус DR-выгрузки отсутствует</Text>}
          </Card>

          <Card withBorder>
            {mutationReason && <Alert color="yellow" mb="sm">{mutationReason} — мутации недоступны</Alert>}
            <Group align="end">
              <NumberInput
                value={nodes}
                onChange={(value) => setNodes(Number(value))}
                min={0}
                max={7}
                label="Поддерживать N узлов"
                disabled={!mutationsEnabled}
              />
              <Button onClick={submit} disabled={!mutationsEnabled}>Применить</Button>
            </Group>
            {message && <Alert color="green" mt="sm">{message}</Alert>}
            {error && <Alert color="red" mt="sm">{error}</Alert>}
          </Card>
        </>
      )}
    </Stack>
  );
}
