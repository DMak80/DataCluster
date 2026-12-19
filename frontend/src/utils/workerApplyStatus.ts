export type ApplyStatus = 'applied' | 'pending-restart' | 'unknown';

export function applyStatus(targetThumbprint: string | null, instanceThumbprint: string | null): ApplyStatus {
  if (!targetThumbprint || !instanceThumbprint) return 'unknown';
  return targetThumbprint === instanceThumbprint ? 'applied' : 'pending-restart';
}
