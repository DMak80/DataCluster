export type ApplyStatus = 'applied' | 'cert-error' | 'unknown';

// Статусы применения серта инстанса (arch/adminpanel/03-panels.md §3).
export function applyStatus(targetThumbprint: string | null, instanceThumbprint: string | null): ApplyStatus {
  if (instanceThumbprint === null) return 'unknown';
  return targetThumbprint === instanceThumbprint ? 'applied' : 'cert-error';
}
