import { useState } from 'react';
import {
  Alert,
  Badge,
  Button,
  Checkbox,
  Group,
  Modal,
  NumberInput,
  Stack,
  Table,
  Text,
  TextInput,
  Title,
} from '@mantine/core';
import { useQueryClient } from '@tanstack/react-query';
import { Link } from 'react-router';
import { ApiError } from '../api/client';
import type {
  CreateS3ClusterPanelRequest,
  CreateS3InstancePanelRequest,
  S3ClusterSummaryDto,
} from '../api/dto';
import { createS3Cluster, deleteS3Cluster, invalidateS3Queries, useS3Clusters } from '../api/queries';
import { LoadState } from '../components/LoadState';
import { clusterState, validateCreateRequest } from '../utils/s3Validation';

interface InstanceForm {
  name: string;
  dockerHost: string;
  cpu: string;
  memGi: number | '';
  diskGi: number | '';
}

export function s3ErrorMessage(e: unknown): string {
  if (e instanceof ApiError) {
    const detail = e.detail ?? e.title;
    return detail ? `HTTP ${e.status}: ${detail}` : `HTTP ${e.status}`;
  }
  return e instanceof Error ? e.message : 'Ошибка';
}

export function stateBadge(state: string) {
  const value = clusterState(state);
  const color = value === 'ACTIVE' ? 'green' : value === 'NOT_INITIALIZED' ? 'yellow' : 'red';
  return <Badge color={color}>{value}</Badge>;
}

export function endpointsText(cluster: S3ClusterSummaryDto | null): string {
  return cluster?.endpoints ?? '—';
}

function emptyInstance(): InstanceForm {
  return { name: '', dockerHost: '', cpu: '', memGi: '', diskGi: '' };
}

function buildInstances(forms: InstanceForm[]): CreateS3InstancePanelRequest[] {
  return forms.map((form) => {
    const resources: CreateS3InstancePanelRequest['resources'] = {};
    if (form.cpu.trim()) resources.cpu = form.cpu.trim();
    if (form.memGi !== '') resources.memGi = Number(form.memGi);
    if (form.diskGi !== '') resources.diskGi = Number(form.diskGi);
    return {
      name: form.name.trim(),
      placement: { dockerHost: form.dockerHost.trim() },
      ...(Object.keys(resources).length > 0 ? { resources } : {}),
    };
  });
}

export function S3ClustersPage() {
  const query = useS3Clusters();
  const queryClient = useQueryClient();
  const [opened, setOpened] = useState(false);
  const [name, setName] = useState('');
  const [etcdBackup, setEtcdBackup] = useState(false);
  const [instances, setInstances] = useState<InstanceForm[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  function updateInstance(index: number, patch: Partial<InstanceForm>) {
    setInstances((current) => current.map((item, i) => (i === index ? { ...item, ...patch } : item)));
  }

  function closeModal() {
    setOpened(false);
    setError(null);
  }

  async function submitCreate() {
    const request: CreateS3ClusterPanelRequest = {
      name: name.trim(),
      etcdBackup,
      instances: buildInstances(instances),
    };
    const validationError = validateCreateRequest(request);
    if (validationError) {
      setError(validationError);
      return;
    }
    setError(null);
    setNotice(null);
    try {
      await createS3Cluster(request);
      setName('');
      setEtcdBackup(false);
      setInstances([]);
      closeModal();
      setNotice(`Заявка на создание кластера «${request.name}» отправлена`);
      await invalidateS3Queries(queryClient);
    } catch (e) {
      setError(s3ErrorMessage(e));
    }
  }

  async function onDelete(cluster: S3ClusterSummaryDto) {
    if (!window.confirm(`Удалить кластер «${cluster.name}»? Данные кластера будут потеряны.`)) return;
    setError(null);
    setNotice(null);
    try {
      await deleteS3Cluster(cluster.name);
      setNotice(`Заявка на удаление кластера «${cluster.name}» отправлена`);
      await invalidateS3Queries(queryClient);
    } catch (e) {
      setError(s3ErrorMessage(e));
    }
  }

  return (
    <Stack>
      <Group justify="space-between">
        <Title order={3}>S3-кластеры</Title>
        <Button onClick={() => { setError(null); setOpened(true); }}>Создать кластер</Button>
      </Group>
      <LoadState loading={query.isLoading} error={query.error} />
      {notice && <Alert color="green">{notice}</Alert>}
      {error && <Alert color="red">{error}</Alert>}
      <Table>
        <Table.Thead>
          <Table.Tr>
            <Table.Th>Имя</Table.Th>
            <Table.Th>Состояние</Table.Th>
            <Table.Th>Ноды</Table.Th>
            <Table.Th>Endpoints</Table.Th>
            <Table.Th>Связность</Table.Th>
            <Table.Th>Синхронность</Table.Th>
            <Table.Th>etcd-backup</Table.Th>
            <Table.Th>Действия</Table.Th>
          </Table.Tr>
        </Table.Thead>
        <Table.Tbody>
          {(query.data ?? []).map((cluster) => (
            <Table.Tr key={cluster.name}>
              <Table.Td>
                <Link to={`/s3/${encodeURIComponent(cluster.name)}`}>{cluster.name}</Link>
              </Table.Td>
              <Table.Td>{stateBadge(cluster.state)}</Table.Td>
              <Table.Td>{cluster.nodesRunning}/{cluster.nodesTotal}</Table.Td>
              <Table.Td>{endpointsText(cluster)}</Table.Td>
              <Table.Td>{cluster.connectivityState ?? '—'}</Table.Td>
              <Table.Td>{cluster.syncState ?? '—'}</Table.Td>
              <Table.Td>{cluster.etcdBackup ? 'да' : 'нет'}</Table.Td>
              <Table.Td>
                <Button size="xs" variant="light" color="red" disabled={clusterState(cluster.state) !== 'ACTIVE'}
                  onClick={() => void onDelete(cluster)}>
                  Удалить
                </Button>
              </Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>

      <Modal opened={opened} onClose={closeModal} title="Создать S3-кластер" size="lg">
        <Stack>
          <TextInput
            label="Имя кластера"
            description="Шаблон: ^[a-z][a-z0-9_]{0,62}$"
            value={name}
            onChange={(event) => setName(event.currentTarget.value)}
          />
          <Checkbox
            label="Ручной заказ etcd-backup кластера"
            description="Требует спец-пары ключей воркера и единственности в установке (422/409)"
            checked={etcdBackup}
            onChange={(event) => setEtcdBackup(event.currentTarget.checked)}
          />
          <Group justify="space-between">
            <Text fw={600}>Инстансы (0..9)</Text>
            <Button
              size="xs"
              variant="light"
              disabled={instances.length >= 9}
              onClick={() => setInstances((current) => [...current, emptyInstance()])}
            >
              Добавить инстанс
            </Button>
          </Group>
          {instances.map((instance, index) => (
            <Stack key={index} gap="xs">
              <Group justify="space-between">
                <Text size="sm" fw={600}>Инстанс {index + 1}</Text>
                <Button size="xs" variant="subtle" color="red"
                  onClick={() => setInstances((current) => current.filter((_, i) => i !== index))}>
                  Убрать
                </Button>
              </Group>
              <Group align="flex-end">
                <TextInput label="Имя" value={instance.name}
                  onChange={(event) => updateInstance(index, { name: event.currentTarget.value })} />
                <TextInput label="docker_host" value={instance.dockerHost}
                  onChange={(event) => updateInstance(index, { dockerHost: event.currentTarget.value })} />
                <TextInput label="cpu" value={instance.cpu} placeholder="2"
                  onChange={(event) => updateInstance(index, { cpu: event.currentTarget.value })} />
                <NumberInput label="memGi" min={1} max={65536} allowDecimal={false} value={instance.memGi}
                  onChange={(value) => updateInstance(index, {
                    memGi: typeof value === 'number' && Number.isFinite(value) ? value : '',
                  })} />
                <NumberInput label="diskGi" min={1} max={65536} allowDecimal={false} value={instance.diskGi}
                  onChange={(value) => updateInstance(index, {
                    diskGi: typeof value === 'number' && Number.isFinite(value) ? value : '',
                  })} />
              </Group>
            </Stack>
          ))}
          {error && <Alert color="red">{error}</Alert>}
          <Group justify="flex-end">
            <Button variant="light" onClick={closeModal}>Отмена</Button>
            <Button onClick={() => void submitCreate()}>Отправить заявку</Button>
          </Group>
        </Stack>
      </Modal>
    </Stack>
  );
}
