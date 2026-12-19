export function formatUnix(unix: number | null): string {
  if (unix === null || unix <= 0) return '—';
  return new Date(unix * 1000).toLocaleString();
}

export function formatBytes(bytes: number | null): string {
  if (bytes === null) return '—';
  if (bytes < 1024) return `${bytes} B`;
  const units = ['KiB', 'MiB', 'GiB', 'TiB'];
  let value = bytes;
  let unit = -1;
  do {
    value /= 1024;
    unit += 1;
  } while (value >= 1024 && unit < units.length - 1);
  return `${value.toFixed(1)} ${units[unit]}`;
}

export function formatUptime(sinceUnix: number): string {
  if (!sinceUnix) return '—';
  const seconds = Math.max(0, Math.floor(Date.now() / 1000 - sinceUnix));
  const hours = Math.floor(seconds / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  return `${hours} ч ${minutes} мин`;
}
