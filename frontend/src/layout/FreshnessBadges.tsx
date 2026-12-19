import { Badge, Group } from '@mantine/core';

export function FreshnessBadges({ stale, ageMs }: { stale: boolean; ageMs: number }) {
  return (
    <Group gap="xs">
      <Badge color={stale ? 'red' : 'green'}>{stale ? 'данные устарели' : 'данные свежие'}</Badge>
      <Badge variant="light">{Math.round(ageMs / 1000)} с</Badge>
    </Group>
  );
}
