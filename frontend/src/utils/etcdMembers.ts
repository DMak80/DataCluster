import type { EtcdMemberDto } from '../api/dto';

export function leaderMember(members: EtcdMemberDto[]): EtcdMemberDto | null {
  return members.find((member) => member.isLeader) ?? null;
}

export function leaderLabel(members: EtcdMemberDto[]): string {
  const leader = leaderMember(members);
  return leader?.name ?? leader?.id ?? '—';
}
