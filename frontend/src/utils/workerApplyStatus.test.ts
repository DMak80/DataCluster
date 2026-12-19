import { describe, expect, it } from 'vitest';
import { applyStatus } from './workerApplyStatus';

describe('applyStatus', () => {
  it('mismatched thumbprint is pending-restart', () => {
    expect(applyStatus('aa', 'bb')).toBe('pending-restart');
  });

  it('matching thumbprint is applied', () => {
    expect(applyStatus('aa', 'aa')).toBe('applied');
  });

  it('missing thumbprint is unknown', () => {
    expect(applyStatus('aa', null)).toBe('unknown');
  });
});
