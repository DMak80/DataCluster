import { Badge, Card, Group, SimpleGrid, Stack, Table, Text, Title } from '@mantine/core';
import { useOverview } from '../api/queries';
import { LoadState } from '../components/LoadState';
import { FreshnessBadges } from '../layout/FreshnessBadges';
import { formatUnix } from '../utils/format';

export function OverviewPage() {
  const query = useOverview();
  const data = query.data;

  return (
    <Stack>
      <Title order={3}>Обзор</Title>
      <LoadState loading={query.isLoading} error={query.error} />
      {data && (
        <>
          <Group>
            <FreshnessBadges stale={data.stale} ageMs={data.snapshotAgeMs} />
            <Badge color={data.etcd.reachable ? 'green' : 'red'}>
              etcd {data.etcd.reachable ? 'доступен' : 'недоступен'}
            </Badge>
          </Group>
          <SimpleGrid cols={{ base: 1, md: 4 }}>
            <Card withBorder><Text size="xs" c="dimmed">Endpoints</Text><Text>{data.etcd.endpointsOk}/{data.etcd.endpointsTotal}</Text></Card>
            <Card withBorder><Text size="xs" c="dimmed">N узлов</Text><Text>{data.declaredNodes ?? '—'}</Text></Card>
            <Card withBorder><Text size="xs" c="dimmed">Managed</Text><Text>{data.managedNodes}</Text></Card>
            <Card withBorder><Text size="xs" c="dimmed">Лидер</Text><Text>{data.leader ?? '—'}</Text></Card>
            <Card withBorder><Text size="xs" c="dimmed">Алерты</Text><Text>{data.alertsCritical} critical / {data.alertsWarning} warning</Text></Card>
            <Card withBorder><Text size="xs" c="dimmed">S3</Text><Text>{data.s3.clustersTotal} кластеров, {data.s3.nodesRunning}/{data.s3.nodesTotal} нод</Text><Text size="xs" c="dimmed">{data.s3.alertsCritical} critical / {data.s3.alertsWarning} warning</Text></Card>
            <Card withBorder><Text size="xs" c="dimmed">DR-выгрузка</Text><Text>{data.snapshots?.state ?? '—'}</Text><Text size="xs" c="dimmed">{formatUnix(data.snapshots?.lastUploadedUnix ?? null)}</Text></Card>
          </SimpleGrid>
          <Title order={5}>Агенты etcdnode</Title>
          <Table>
            <Table.Thead><Table.Tr><Table.Th>Инстанс</Table.Th><Table.Th>URL</Table.Th><Table.Th>Health</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>
              {data.workers.map((worker) => (
                <Table.Tr key={worker.instance}>
                  <Table.Td>{worker.instance}</Table.Td>
                  <Table.Td>{worker.url}</Table.Td>
                  <Table.Td><Badge color={worker.health === 'healthy' ? 'green' : 'red'}>{worker.health}</Badge></Table.Td>
                </Table.Tr>
              ))}
            </Table.Tbody>
          </Table>
        </>
      )}
    </Stack>
  );
}
