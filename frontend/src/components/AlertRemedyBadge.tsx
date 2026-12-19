import { Badge } from '@mantine/core';

export function AlertRemedyBadge({ remedy }: { remedy: string | null }) {
  if (!remedy) return null;
  return <Badge variant="light">{remedy}</Badge>;
}
