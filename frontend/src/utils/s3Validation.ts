// Чистые функции валидации и состояния S3-раздела; зеркало arch/s3worker/07-api.md §3.
import type { CreateS3ClusterPanelRequest, S3ResourcesDto, S3UsageDto } from '../api/dto';

export type S3ClusterStateName = 'ACTIVE' | 'NOT_INITIALIZED' | 'TO_REMOVE';

const NAME_PATTERN = /^[a-z][a-z0-9_]{0,62}$/;
const CPU_PATTERN = /^\d+(\.\d+)?$/;

// Границы cpu/mem/disk по arch/s3worker/07-api.md §3; общая проверка для всех форм S3-раздела.
export function validateResources(
  resources: S3ResourcesDto | undefined,
  instanceName: string,
): string | null {
  if (!resources) return null;
  if (resources.cpu != null) {
    const cpu = resources.cpu.trim();
    if (!CPU_PATTERN.test(cpu)) {
      return `Некорректное значение cpu у инстанса «${instanceName}»`;
    }
    const value = Number(cpu);
    if (!Number.isFinite(value) || value < 0.01 || value > 64) {
      return `cpu инстанса «${instanceName}» должно быть в диапазоне 0.01..64`;
    }
  }
  for (const [label, value] of [['memGi', resources.memGi], ['diskGi', resources.diskGi]] as const) {
    if (value == null) continue;
    if (!Number.isInteger(value) || value < 1 || value > 65536) {
      return `${label} инстанса «${instanceName}» должно быть целым числом в диапазоне 1..65536 GiB`;
    }
  }
  return null;
}

// Отсутствие state в config означает Active (arch/s3-clusters/02-keys.md §1).
export function clusterState(state?: string | null): S3ClusterStateName {
  return state === 'NOT_INITIALIZED' || state === 'TO_REMOVE' ? state : 'ACTIVE';
}

export function validateCreateRequest(request: CreateS3ClusterPanelRequest): string | null {
  if (!NAME_PATTERN.test(request.name)) {
    return 'Имя кластера должно соответствовать шаблону ^[a-z][a-z0-9_]{0,62}$';
  }
  if (request.instances.length > 9) {
    return 'Кластер может содержать не более 9 инстансов';
  }
  const seen = new Set<string>();
  for (const instance of request.instances) {
    if (!NAME_PATTERN.test(instance.name)) {
      return `Имя инстанса «${instance.name}» не соответствует шаблону ^[a-z][a-z0-9_]{0,62}$`;
    }
    if (seen.has(instance.name)) {
      return `Дублирующееся имя инстанса «${instance.name}»`;
    }
    seen.add(instance.name);
    const placement = instance.placement;
    const labels = placement.swarmLabels ?? {};
    const hasPlacement = Boolean(
      placement.dockerHost?.trim() || placement.swarmNode?.trim() || Object.keys(labels).length > 0,
    );
    if (!hasPlacement) {
      return `У инстанса «${instance.name}» не задан placement`;
    }
    const resourceError = validateResources(instance.resources, instance.name);
    if (resourceError) return resourceError;
  }
  return null;
}

export function diskUsagePercent(usage: S3UsageDto): number | null {
  if (usage.totalBytes <= 0) return null;
  return (usage.usedBytes / usage.totalBytes) * 100;
}
