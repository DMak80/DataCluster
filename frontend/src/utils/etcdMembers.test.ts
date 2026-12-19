import { describe, expect, it } from 'vitest';
import { leaderLabel, leaderMember } from './etcdMembers';
import type { EtcdMemberDto } from '../api/dto';

const members: EtcdMemberDto[] = [
  { id: '1', name: 'etcd1', peerUrls: [], clientUrls: [], isLeader: false },
  { id: '2', name: 'etcd2', peerUrls: [], clientUrls: [], isLeader: true },
];

describe('etcdMembers', () => {
  it('finds leader', () => {
    expect(leaderMember(members)?.id).toBe('2');
    expect(leaderLabel(members)).toBe('etcd2');
  });

  it('missing leader is dash', () => {
    expect(leaderLabel([])).toBe('—');
  });
});
