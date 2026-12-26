// Чистые функции UI управления воркерами и фактами серверных сертов
// (arch/adminpanel/processes/n-worker-server-cert-ui.md §3).
import type { WorkerServerCertResponseDto } from '../api/dto';

export function parseCountInput(raw: string): number | null {
  const trimmed = raw.trim();
  if (!/^\d+$/.test(trimmed)) return null;
  const value = Number(trimmed);
  return Number.isSafeInteger(value) && value >= 0 ? value : null;
}

export function certSummary(response: WorkerServerCertResponseDto, mode: 'get' | 'post'): string {
  if (mode === 'get') {
    return response.generated ? 'все контейнеры обеспечены сертами' : 'требуется генерация';
  }
  return response.generated ? 'выпущено >=1 серта' : 'выпуск не требовался';
}
