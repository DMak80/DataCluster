import { useQuery } from '@tanstack/react-query';
import { apiFetch } from './client';
import type { AlertDto, EtcdDto, OverviewDto, WorkersViewDto } from './dto';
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

export async function restartEtcdNode(id: string): Promise<void> {
  await apiFetch<void>(`/api/workers/etcdnode/${encodeURIComponent(id)}/restart`, { method: 'POST' });
}

export async function effectiveConfig(): Promise<unknown> {
  return apiFetch<unknown>('/api/workers/etcdnode/effective-config');
}
