import { describe, expect, it } from 'vitest';
import { applyStatus } from './workerApplyStatus';

describe('applyStatus', () => {
  it('mismatched thumbprint is cert-error', () => {
    expect(applyStatus('aa', 'bb')).toBe('cert-error');
  });

  it('matching thumbprint is applied', () => {
    expect(applyStatus('aa', 'aa')).toBe('applied');
  });

  it('missing thumbprint is unknown', () => {
    expect(applyStatus('aa', null)).toBe('unknown');
  });

  it('missing target with instance thumbprint is cert-error', () => {
    expect(applyStatus(null, 'bb')).toBe('cert-error');
  });

  it('missing instance thumbprint is unknown', () => {
    expect(applyStatus(null, null)).toBe('unknown');
  });
});
