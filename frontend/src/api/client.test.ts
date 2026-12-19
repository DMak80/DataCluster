import { describe, expect, it } from 'vitest';
import { assertSameOriginRelativePath } from './client';

describe('api client', () => {
  it('accepts same-origin relative paths', () => {
    expect(() => assertSameOriginRelativePath('/api/overview')).not.toThrow();
  });

  it('rejects absolute and protocol-relative paths', () => {
    expect(() => assertSameOriginRelativePath('https://example.com')).toThrow();
    expect(() => assertSameOriginRelativePath('//example.com')).toThrow();
    expect(() => assertSameOriginRelativePath('/\\example.com')).toThrow();
  });
});
