// Алерт о расхождении серта инстансов на всё время расхождения (arch/adminpanel/03-panels.md §3).
import type { WorkersViewDto } from '../api/dto';
import { applyStatus } from './workerApplyStatus';

export function certErrorInstances(data: WorkersViewDto): string[] {
  return data.workers.flatMap(worker => worker.instances
    .filter(instance => applyStatus(instance.targetCertThumbprint, instance.certThumbprint) === 'cert-error')
    .map(instance => instance.instance));
}

export function certErrorAlertMessage(instances: string[]): string | null {
  if (instances.length === 0) return null;
  return `Ошибка серта: ${instances.join(', ')}. Выполняется/ожидается автоматическая замена узла.`;
}
