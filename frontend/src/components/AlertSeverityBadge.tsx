import { Badge } from '@mantine/core';
import type { AlertSeverityName } from '../api/dto';

const colors: Record<AlertSeverityName, string> = {
  critical: 'red',
  warning: 'yellow',
  info: 'blue',
};

export function AlertSeverityBadge({ severity }: { severity: AlertSeverityName }) {
  return <Badge color={colors[severity]}>{severity}</Badge>;
}
