import { describe, expect, it } from 'vitest';
import { defaultPollingMs, pollingOptions } from './pollingOptions';

describe('pollingOptions', () => {
  it('default polling is 5 seconds', () => {
    expect(defaultPollingMs).toBe(5000);
  });

  it('offers 2/5/15/off', () => {
    expect(pollingOptions.map((option) => option.ms)).toEqual([2000, 5000, 15000, 0]);
  });
});
