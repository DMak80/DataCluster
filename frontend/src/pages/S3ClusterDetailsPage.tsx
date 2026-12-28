import { useState } from 'react';
import {
  Alert,
  Badge,
  Button,
  Card,
  Group,
  Modal,
  NumberInput,
  Stack,
  Table,
  Tabs,
  Text,
  Textarea,
  TextInput,
  Title,
} from '@mantine/core';
import { useQueryClient } from '@tanstack/react-query';
import { Link, useParams } from 'react-router';
import type { AddS3NodePanelRequest, PutS3LinksPanelRequest, S3NodeDto, UpdateS3ResourcesPanelRequest } from '../api/dto';
import {
  addS3Node,
  allowS3Node,
  deleteS3Cluster,
  denyS3Node,
  invalidateS3Queries,
  putS3Links,
  removeS3Node,
  requestS3Rotations,
  requestS3SyncProbe,
  updateS3Resources,
  useS3Cluster,
} from '../api/queries';
import { LoadState } from '../components/LoadState';
import { formatBytes, formatUnix } from '../utils/format';
import { clusterState, diskUsagePercent, validateResources } from '../utils/s3Validation';
import { s3ErrorMessage, stateBadge } from './S3ClustersPage';

function placementSummary(node: S3NodeDto): string {
  const placement = node.placement;
  if (!placement) return '—';
  const parts: string[] = [];
  if (placement.dockerHost) parts.push(`docker_host=${placement.dockerHost}`);
  if (placement.swarmNode) parts.push(`swarm_node=${placement.swarmNode}`);
  if (placement.swarmLabels) {
    for (const [key, value] of Object.entries(placement.swarmLabels)) {
      parts.push(`${key}=${value}`);
    }
  }
  return parts.join(', ') || '—';
}

function resourcesSummary(node: S3NodeDto): string {
  const resources = node.resources;
  if (!resources) return '—';
  return [resources.cpu, resources.memGi !== null && resources.memGi !== undefined ? `${resources.memGi}Gi` : null,
    resources.diskGi !== null && resources.diskGi !== undefined ? `${resources.diskGi}Gi` : null]
    .filter((item): item is string => Boolean(item)).join(' / ') || '—';
}

function usagePercent(node: S3NodeDto): string {
  if (!node.usage) return '—';
  const percent = diskUsagePercent(node.usage);
  return percent === null ? '—' : `${percent.toFixed(1)}%`;
}

export function S3ClusterDetailsPage() {
  const { cluster: clusterName = '' } = useParams();
  const query = useS3Cluster(clusterName);
  const queryClient = useQueryClient();
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const [addOpened, setAddOpened] = useState(false);
  const [newName, setNewName] = useState('');
  const [newDockerHost, setNewDockerHost] = useState('');
  const [newCpu, setNewCpu] = useState('');
  const [newMemGi, setNewMemGi] = useState<number | ''>('');
  const [newDiskGi, setNewDiskGi] = useState<number | ''>('');

  const [resourceNode, setResourceNode] = useState<string | null>(null);
  const [resCpu, setResCpu] = useState('');
  const [resMemGi, setResMemGi] = useState<number | ''>('');
  const [resDiskGi, setResDiskGi] = useState<number | ''>('');

  const [linksOpened, setLinksOpened] = useState(false);
  const [linksText, setLinksText] = useState('');

  const cluster = query.data;
  const canMutate = cluster ? clusterState(cluster.state) === 'ACTIVE' : false;

  async function runMutation(action: () => Promise<void>, success: string) {
    setError(null);
    setNotice(null);
    try {
      await action();
      setNotice(success);
      await invalidateS3Queries(queryClient);
    } catch (e) {
      setError(s3ErrorMessage(e));
    }
  }

  function openAddNode() {
    setNewName('');
    setNewDockerHost('');
    setNewCpu('');
    setNewMemGi('');
    setNewDiskGi('');
    setAddOpened(true);
  }

  async function submitAddNode() {
    const request: AddS3NodePanelRequest = {
      name: newName.trim(),
      placement: { dockerHost: newDockerHost.trim() },
      resources: {
        ...(newCpu.trim() ? { cpu: newCpu.trim() } : {}),
        ...(newMemGi !== '' ? { memGi: Number(newMemGi) } : {}),
        ...(newDiskGi !== '' ? { diskGi: Number(newDiskGi) } : {}),
      },
    };
    const resourceError = validateResources(request.resources, request.name);
    if (resourceError) {
      setError(resourceError);
      return;
    }
    await runMutation(async () => {
      await addS3Node(clusterName, request);
      setAddOpened(false);
    }, `Заявка на добавление инстанса «${request.name}» отправлена`);
  }

  function openResources(node: S3NodeDto) {
    setResourceNode(node.name);
    setResCpu(node.resources?.cpu ?? '');
    setResMemGi(node.resources?.memGi ?? '');
    setResDiskGi(node.resources?.diskGi ?? '');
  }

  async function submitResources() {
    const node = resourceNode;
    if (!node) return;
    const request: UpdateS3ResourcesPanelRequest = {
      ...(resCpu.trim() ? { cpu: resCpu.trim() } : {}),
      ...(resMemGi !== '' ? { memGi: Number(resMemGi) } : {}),
      ...(resDiskGi !== '' ? { diskGi: Number(resDiskGi) } : {}),
    };
    const resourceError = validateResources(request, node);
    if (resourceError) {
      setError(resourceError);
      return;
    }
    await runMutation(async () => {
      await updateS3Resources(clusterName, node, request);
      setResourceNode(null);
    }, `Ресурсы инстанса «${node}» обновлены`);
  }

  function openLinks() {
    setLinksText((cluster?.links ?? []).map((link) => `${link.a},${link.b}`).join('\n'));
    setLinksOpened(true);
  }

  async function submitLinks() {
    const lines = linksText
      .split('\n')
      .map((line) => line.trim())
      .filter((line) => line.length > 0);
    const partsByLine = lines.map((line) => line.split(',').map((part) => part.trim()));
    if (partsByLine.some((parts) => parts.length !== 2 || !parts[0] || !parts[1])) {
      setError('Каждая строка должна иметь вид «a,b»');
      return;
    }
    const links = partsByLine.map(([a, b]) => ({ a, b }));
    const request: PutS3LinksPanelRequest = { links };
    await runMutation(async () => {
      await putS3Links(clusterName, request);
      setLinksOpened(false);
    }, 'Граф репликации обновлён');
  }

  async function onDeny(node: string) {
    if (!window.confirm(`Отозвать ключ инстанса «${node}»? Связи с ним будут снесены.`)) return;
    await runMutation(() => denyS3Node(clusterName, node), `Ключ инстанса «${node}» отозван`);
  }

  async function onRemoveNode(node: string) {
    if (!window.confirm(`Убрать инстанс «${node}»? Демонтаж необратим.`)) return;
    await runMutation(() => removeS3Node(clusterName, node), `Заявка на демонтаж «${node}» отправлена`);
  }

  async function onDeleteCluster() {
    if (!window.confirm(`Удалить кластер «${clusterName}»? Данные кластера будут потеряны.`)) return;
    await runMutation(() => deleteS3Cluster(clusterName), `Заявка на удаление кластера «${clusterName}» отправлена`);
  }

  async function onRotate() {
    if (!window.confirm('Запросить ротацию клиентских кредов кластера?')) return;
    await runMutation(() => requestS3Rotations(clusterName), 'Заявка на ротацию отправлена');
  }

  async function onSyncProbe() {
    await runMutation(() => requestS3SyncProbe(clusterName), 'Внеплановый зонд запрошен');
  }

  const connectivity = cluster?.connectivity ?? null;
  const sync = cluster?.sync ?? null;
  const matrixNodes = connectivity
    ? Array.from(new Set([...Object.keys(connectivity.links), ...Object.values(connectivity.links).flatMap((row) => Object.keys(row))])).sort()
    : [];

  return (
    <Stack>
      <Group justify="space-between">
        <Title order={3}>S3-кластер: {clusterName}</Title>
        <Button variant="light" component={Link} to="/s3">Назад к списку</Button>
      </Group>
      <LoadState loading={query.isLoading} error={query.error} />
      {notice && <Alert color="green">{notice}</Alert>}
      {error && <Alert color="red">{error}</Alert>}
      {cluster && (
        <>
          <Card withBorder>
            <Group>
              {stateBadge(cluster.state)}
              <Text>Платформа: {cluster.platform}</Text>
              <Text>Декларировано нод: {cluster.nodesDeclared}</Text>
              <Text>etcd-backup: {cluster.etcdBackup ? 'да' : 'нет'}</Text>
              <Text>Создан: {formatUnix(cluster.createdUnix)}</Text>
            </Group>
            <Text mt="xs">Endpoints: {cluster.endpoints ?? '—'}</Text>
            <Text size="xs" c="dimmed" mt="xs">Заявки: {cluster.state === 'ACTIVE' ? 'активен' : cluster.state}</Text>
            <Group mt="md">
              <Button variant="light" disabled={!canMutate} onClick={() => void onSyncProbe()}>Проверить сейчас</Button>
              <Button variant="light" disabled={!canMutate} onClick={() => void onRotate()}>Ротация секретов</Button>
              <Button color="red" disabled={!canMutate} onClick={() => void onDeleteCluster()}>Удалить кластер</Button>
            </Group>
            {!canMutate && <Alert color="yellow" mt="sm">Кластер не активен — мутации недоступны</Alert>}
          </Card>

          <Card withBorder>
            <Title order={5}>Креды клиентской грани</Title>
            <Text size="sm" mt="xs">rootUser: {cluster.rootUser ?? '—'}</Text>
            <Text size="xs" c="dimmed" mt="xs">значения секретов не отдаются</Text>
            <Table mt="sm">
              <Table.Thead><Table.Tr><Table.Th>Имя ключа</Table.Th><Table.Th>Политика</Table.Th></Table.Tr></Table.Thead>
              <Table.Tbody>
                {(cluster.accessKeys ?? []).map((key) => (
                  <Table.Tr key={key.name}>
                    <Table.Td>{key.name}</Table.Td>
                    <Table.Td>{key.policy}</Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Card>

          <Tabs defaultValue="nodes">
            <Tabs.List>
              <Tabs.Tab value="nodes">Ноды</Tabs.Tab>
              <Tabs.Tab value="replication">Репликация</Tabs.Tab>
              <Tabs.Tab value="observation">Связность и синхронность</Tabs.Tab>
            </Tabs.List>

            <Tabs.Panel value="nodes" pt="sm">
              <Group mb="sm">
                <Button disabled={!canMutate || cluster.nodes.length >= 9} onClick={openAddNode}>Добавить ноду</Button>
              </Group>
              <Table>
                <Table.Thead>
                  <Table.Tr>
                    <Table.Th>Имя</Table.Th>
                    <Table.Th>State</Table.Th>
                    <Table.Th>Placed on</Table.Th>
                    <Table.Th>Placement</Table.Th>
                    <Table.Th>Ресурсы</Table.Th>
                    <Table.Th>Занятость</Table.Th>
                    <Table.Th>Действия</Table.Th>
                  </Table.Tr>
                </Table.Thead>
                <Table.Tbody>
                  {cluster.nodes.map((node) => (
                    <Table.Tr key={node.name}>
                      <Table.Td>{node.name} {node.denied && <Badge color="red" size="xs">denied</Badge>}</Table.Td>
                      <Table.Td><Badge color={node.state === 'RUNNING' ? 'green' : 'yellow'}>{node.state}</Badge></Table.Td>
                      <Table.Td>{node.placedOn ?? '—'}</Table.Td>
                      <Table.Td>{placementSummary(node)}</Table.Td>
                      <Table.Td>{resourcesSummary(node)}</Table.Td>
                      <Table.Td>{usagePercent(node)}</Table.Td>
                      <Table.Td>
                        <Group gap="xs">
                          <Button size="xs" variant="light" disabled={!canMutate}
                            onClick={() => openResources(node)}>Изменить ресурсы</Button>
                          {node.denied
                            ? <Button size="xs" variant="light" color="green" disabled={!canMutate}
                                onClick={() => void runMutation(() => allowS3Node(clusterName, node.name), `Ключ «${node.name}» восстановлен`)}>
                                Allow
                              </Button>
                            : <Button size="xs" variant="light" color="orange" disabled={!canMutate}
                                onClick={() => void onDeny(node.name)}>Deny</Button>}
                          <Button size="xs" variant="light" color="red" disabled={!canMutate}
                            onClick={() => void onRemoveNode(node.name)}>Убрать ноду</Button>
                        </Group>
                      </Table.Td>
                    </Table.Tr>
                  ))}
                </Table.Tbody>
              </Table>
            </Tabs.Panel>

            <Tabs.Panel value="replication" pt="sm">
              <Group mb="sm">
                <Button variant="light" disabled={!canMutate} onClick={openLinks}>Изменить граф репликации</Button>
              </Group>
              <Table>
                <Table.Thead><Table.Tr><Table.Th>A</Table.Th><Table.Th>B</Table.Th></Table.Tr></Table.Thead>
                <Table.Tbody>
                  {cluster.links.map((link, index) => (
                    <Table.Tr key={`${link.a}-${link.b}-${index}`}>
                      <Table.Td>{link.a}</Table.Td>
                      <Table.Td>{link.b}</Table.Td>
                    </Table.Tr>
                  ))}
                </Table.Tbody>
              </Table>
              <Text size="sm" mt="sm">Denylist: {cluster.denylist.join(', ') || '—'}</Text>
            </Tabs.Panel>

            <Tabs.Panel value="observation" pt="sm">
              <Title order={5}>Связность</Title>
              <Text size="sm">Состояние: {connectivity?.state ?? '—'}, проверено: {formatUnix(connectivity?.checkedUnix ?? null)}</Text>
              {connectivity?.probeError && <Alert color="red" mt="xs">{connectivity.probeError}</Alert>}
              <Table mt="sm">
                <Table.Thead>
                  <Table.Tr>
                    <Table.Th>От / К</Table.Th>
                    {matrixNodes.map((node) => <Table.Th key={node}>{node}</Table.Th>)}
                  </Table.Tr>
                </Table.Thead>
                <Table.Tbody>
                  {matrixNodes.map((from) => (
                    <Table.Tr key={from}>
                      <Table.Td>{from}</Table.Td>
                      {matrixNodes.map((to) => (
                        <Table.Td key={to}>{connectivity?.links[from]?.[to] ?? '—'}</Table.Td>
                      ))}
                    </Table.Tr>
                  ))}
                </Table.Tbody>
              </Table>

              <Title order={5} mt="lg">Синхронность</Title>
              <Text size="sm">Состояние: {sync?.state ?? '—'}, проверено: {formatUnix(sync?.checkedUnix ?? null)}</Text>
              {sync?.lastError && <Alert color="red" mt="xs">{sync.lastError}</Alert>}
              <Table mt="sm">
                <Table.Thead>
                  <Table.Tr>
                    <Table.Th>От</Table.Th><Table.Th>К</Table.Th><Table.Th>Missing</Table.Th><Table.Th>Extra</Table.Th>
                    <Table.Th>Lag bytes</Table.Th><Table.Th>Lag objects</Table.Th>
                  </Table.Tr>
                </Table.Thead>
                <Table.Tbody>
                  {(sync?.pairs ?? []).map((pair, index) => (
                    <Table.Tr key={`${pair.from}-${pair.to}-${index}`}>
                      <Table.Td>{pair.from}</Table.Td>
                      <Table.Td>{pair.to}</Table.Td>
                      <Table.Td>{pair.missing}</Table.Td>
                      <Table.Td>{pair.extra}</Table.Td>
                      <Table.Td>{formatBytes(pair.lagBytes ?? null)}</Table.Td>
                      <Table.Td>{pair.lagObjects ?? '—'}</Table.Td>
                    </Table.Tr>
                  ))}
                </Table.Tbody>
              </Table>
            </Tabs.Panel>
          </Tabs>

          <Modal opened={addOpened} onClose={() => setAddOpened(false)} title="Добавить инстанс">
            <Stack>
              <TextInput label="Имя инстанса" value={newName}
                onChange={(event) => setNewName(event.currentTarget.value)} />
              <TextInput label="docker_host" value={newDockerHost}
                onChange={(event) => setNewDockerHost(event.currentTarget.value)} />
              <TextInput label="cpu" value={newCpu} placeholder="2"
                onChange={(event) => setNewCpu(event.currentTarget.value)} />
              <NumberInput label="memGi" min={1} max={65536} allowDecimal={false} value={newMemGi}
                onChange={(value) => setNewMemGi(typeof value === 'number' && Number.isFinite(value) ? value : '')} />
              <NumberInput label="diskGi" min={1} max={65536} allowDecimal={false} value={newDiskGi}
                onChange={(value) => setNewDiskGi(typeof value === 'number' && Number.isFinite(value) ? value : '')} />
              <Group justify="flex-end">
                <Button variant="light" onClick={() => setAddOpened(false)}>Отмена</Button>
                <Button onClick={() => void submitAddNode()}>Добавить</Button>
              </Group>
            </Stack>
          </Modal>

          <Modal opened={resourceNode !== null} onClose={() => setResourceNode(null)} title={`Ресурсы: ${resourceNode ?? ''}`}>
            <Stack>
              <TextInput label="cpu" value={resCpu}
                onChange={(event) => setResCpu(event.currentTarget.value)} />
              <NumberInput label="memGi" min={1} max={65536} allowDecimal={false} value={resMemGi}
                onChange={(value) => setResMemGi(typeof value === 'number' && Number.isFinite(value) ? value : '')} />
              <NumberInput label="diskGi" min={1} max={65536} allowDecimal={false} value={resDiskGi}
                onChange={(value) => setResDiskGi(typeof value === 'number' && Number.isFinite(value) ? value : '')} />
              <Group justify="flex-end">
                <Button variant="light" onClick={() => setResourceNode(null)}>Отмена</Button>
                <Button onClick={() => void submitResources()}>Применить</Button>
              </Group>
            </Stack>
          </Modal>

          <Modal opened={linksOpened} onClose={() => setLinksOpened(false)} title="Граф репликации">
            <Stack>
              <Text size="sm" c="dimmed">По одной паре на строку в формате «a,b»; замена графа целиком.</Text>
              <Textarea value={linksText} onChange={(event) => setLinksText(event.currentTarget.value)} rows={6} />
              <Group justify="flex-end">
                <Button variant="light" onClick={() => setLinksOpened(false)}>Отмена</Button>
                <Button onClick={() => void submitLinks()}>Применить</Button>
              </Group>
            </Stack>
          </Modal>
        </>
      )}
    </Stack>
  );
}
