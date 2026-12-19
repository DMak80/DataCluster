import { useMemo, useState } from 'react';
import { Card, Group, Select, Stack, Table, Text, Title } from '@mantine/core';
import { useAlerts } from '../api/queries';
import { AlertRemedyBadge } from '../components/AlertRemedyBadge';
import { AlertSeverityBadge } from '../components/AlertSeverityBadge';
import { LoadState } from '../components/LoadState';
import { formatUnix } from '../utils/format';

export function AlertsPage() {
  const query = useAlerts();
  const [severity, setSeverity] = useState<string | null>(null);
  const [kind, setKind] = useState<string | null>(null);
  const all = query.data ?? [];
  const kinds = useMemo(
    () => Array.from(new Set(all.map((alert) => alert.kind))).sort(),
    [all],
  );
  const alerts = all
    .filter((alert) => !severity || alert.severity === severity)
    .filter((alert) => !kind || alert.kind === kind);

  return (
    <Stack>
      <Title order={3}>Алерты</Title>
      <Group>
        <Select
          w={220}
          placeholder="Все важности"
          data={['critical', 'warning', 'info']}
          value={severity}
          onChange={setSeverity}
          clearable
        />
        <Select
          w={280}
          placeholder="Все kind"
          data={kinds}
          value={kind}
          onChange={setKind}
          clearable
        />
      </Group>
      <LoadState loading={query.isLoading} error={query.error} />
      <Card withBorder>
        <Table>
          <Table.Thead><Table.Tr><Table.Th>Важность</Table.Th><Table.Th>Kind</Table.Th><Table.Th>Target</Table.Th><Table.Th>Сообщение</Table.Th><Table.Th>С</Table.Th><Table.Th>Действие</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>
            {alerts.map((alert) => (
              <Table.Tr key={alert.id}>
                <Table.Td><AlertSeverityBadge severity={alert.severity} /></Table.Td>
                <Table.Td>{alert.kind}</Table.Td>
                <Table.Td>{alert.target}</Table.Td>
                <Table.Td><Text size="sm">{alert.message}</Text><Text size="xs" c="dimmed">{alert.hint}</Text></Table.Td>
                <Table.Td>{formatUnix(alert.sinceUnix)}</Table.Td>
                <Table.Td><AlertRemedyBadge remedy={alert.remedy} /><Text size="xs">{alert.remedyText}</Text></Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      </Card>
    </Stack>
  );
}
