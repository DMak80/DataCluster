import { useQuery, type QueryClient } from '@tanstack/react-query';
import { apiFetch } from './client';
import type {
  ActiveWorkerAddressesResponseDto,
  AddS3NodePanelRequest,
  AlertDto,
  CreateS3ClusterPanelRequest,
  EtcdDto,
  OverviewDto,
  PutS3LinksPanelRequest,
  S3ClusterDto,
  S3ClusterSummaryDto,
  UpdateS3ResourcesPanelRequest,
  WorkerAddressesResponseDto,
  WorkerCountResponseDto,
  WorkerServerCertResponseDto,
  WorkerType,
  WorkersViewDto,
} from './dto';
import { usePollingMs } from '../polling/PollingContext';

export function useOverview() {
  const interval = usePollingMs();
  return useQuery({
    queryKey: ['overview', interval],
    queryFn: () => apiFetch<OverviewDto>('/api/overview'),
    refetchInterval: interval > 0 ? interval : false,
  });
}

export function useEtcd() {
  const interval = usePollingMs();
  return useQuery({
    queryKey: ['etcd', interval],
    queryFn: () => apiFetch<EtcdDto>('/api/etcd'),
    refetchInterval: interval > 0 ? interval : false,
  });
}

export function useWorkers() {
  const interval = usePollingMs();
  return useQuery({
    queryKey: ['workers', interval],
    queryFn: () => apiFetch<WorkersViewDto>('/api/workers'),
    refetchInterval: interval > 0 ? interval : false,
  });
}

export function useAlerts() {
  const interval = usePollingMs();
  return useQuery({
    queryKey: ['alerts', interval],
    queryFn: () => apiFetch<AlertDto[]>('/api/alerts'),
    refetchInterval: interval > 0 ? interval : false,
  });
}

export async function login(password: string): Promise<void> {
  await apiFetch<void>('/api/auth/login', { method: 'POST', body: { password } });
}

export async function logout(): Promise<void> {
  await apiFetch<void>('/api/auth/logout', { method: 'POST' });
}

export async function me(): Promise<void> {
  await apiFetch('/api/auth/me');
}

export async function putEtcdConfig(nodes: number): Promise<{ nodes: number }> {
  return apiFetch<{ nodes: number }>('/api/etcd/config', { method: 'PUT', body: { nodes } });
}

export async function effectiveConfig(): Promise<unknown> {
  return apiFetch<unknown>('/api/workers/etcdnode/effective-config');
}

export async function putWorkerCount(type: WorkerType, count: number): Promise<WorkerCountResponseDto> {
  return apiFetch<WorkerCountResponseDto>(`/api/workers/${encodeURIComponent(type)}/count`, {
    method: 'PUT',
    body: { count },
  });
}

export async function getWorkerAddresses(type: WorkerType): Promise<WorkerAddressesResponseDto> {
  return apiFetch<WorkerAddressesResponseDto>(`/api/workers/${encodeURIComponent(type)}`);
}

export async function getActiveWorkerAddresses(
  type: WorkerType,
): Promise<ActiveWorkerAddressesResponseDto> {
  return apiFetch<ActiveWorkerAddressesResponseDto>(
    `/api/workers/${encodeURIComponent(type)}/active-addresses`,
  );
}

export async function getWorkerServerCert(type: WorkerType): Promise<WorkerServerCertResponseDto> {
  return apiFetch<WorkerServerCertResponseDto>(`/api/workers/${encodeURIComponent(type)}/server-cert`);
}

export async function postWorkerServerCert(type: WorkerType): Promise<WorkerServerCertResponseDto> {
  return apiFetch<WorkerServerCertResponseDto>(`/api/workers/${encodeURIComponent(type)}/server-cert`, {
    method: 'POST',
  });
}

// S3-раздел: чтение проекции и 10 мутаций канала 2 (arch/adminpanel/03-panels.md §1, §5).
export function useS3Clusters() {
  const interval = usePollingMs();
  return useQuery({
    queryKey: ['s3-clusters', interval],
    queryFn: () => apiFetch<S3ClusterSummaryDto[]>('/api/s3/clusters'),
    refetchInterval: interval > 0 ? interval : false,
  });
}

export function useS3Cluster(name: string) {
  const interval = usePollingMs();
  return useQuery({
    queryKey: ['s3-cluster', name, interval],
    queryFn: () => apiFetch<S3ClusterDto>(`/api/s3/clusters/${encodeURIComponent(name)}`),
    enabled: Boolean(name),
    refetchInterval: interval > 0 ? interval : false,
  });
}

export async function invalidateS3Queries(queryClient: QueryClient): Promise<void> {
  await Promise.all([
    queryClient.invalidateQueries({ queryKey: ['s3-clusters'] }),
    queryClient.invalidateQueries({ queryKey: ['s3-cluster'] }),
    queryClient.invalidateQueries({ queryKey: ['overview'] }),
    queryClient.invalidateQueries({ queryKey: ['alerts'] }),
  ]);
}

function clusterPath(cluster: string): string {
  return `/api/s3/clusters/${encodeURIComponent(cluster)}`;
}

function nodePath(cluster: string, node: string): string {
  return `${clusterPath(cluster)}/nodes/${encodeURIComponent(node)}`;
}

export async function createS3Cluster(request: CreateS3ClusterPanelRequest): Promise<void> {
  await apiFetch<void>('/api/s3/clusters', { method: 'POST', body: request });
}

export async function deleteS3Cluster(cluster: string): Promise<void> {
  await apiFetch<void>(clusterPath(cluster), { method: 'DELETE' });
}

export async function addS3Node(cluster: string, request: AddS3NodePanelRequest): Promise<void> {
  await apiFetch<void>(`${clusterPath(cluster)}/nodes`, { method: 'POST', body: request });
}

export async function removeS3Node(cluster: string, node: string): Promise<void> {
  await apiFetch<void>(nodePath(cluster, node), { method: 'DELETE' });
}

export async function updateS3Resources(
  cluster: string,
  node: string,
  request: UpdateS3ResourcesPanelRequest,
): Promise<void> {
  await apiFetch<void>(`${nodePath(cluster, node)}/resources`, { method: 'PUT', body: request });
}

export async function putS3Links(cluster: string, request: PutS3LinksPanelRequest): Promise<void> {
  await apiFetch<void>(`${clusterPath(cluster)}/links`, { method: 'PUT', body: request });
}

export async function denyS3Node(cluster: string, node: string): Promise<void> {
  await apiFetch<void>(`${nodePath(cluster, node)}/deny`, { method: 'POST' });
}

export async function allowS3Node(cluster: string, node: string): Promise<void> {
  await apiFetch<void>(`${nodePath(cluster, node)}/allow`, { method: 'POST' });
}

export async function requestS3Rotations(cluster: string): Promise<void> {
  await apiFetch<void>(`${clusterPath(cluster)}/rotations`, { method: 'POST' });
}

export async function requestS3SyncProbe(cluster: string): Promise<void> {
  await apiFetch<void>(`${clusterPath(cluster)}/sync-probe`, { method: 'POST' });
}
