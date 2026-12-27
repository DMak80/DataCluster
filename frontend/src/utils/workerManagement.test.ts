import { describe, expect, it } from 'vitest';
import type { WorkerServerCertResponseDto } from '../api/dto';
import { certSummary, hasServerCertUi, parseCountInput } from './workerManagement';

describe('workerManagement', () => {
  it('parseCountInput принимает неотрицательные целые и отклоняет невалидные значения', () => {
    expect(parseCountInput('0')).toBe(0);
    expect(parseCountInput('3')).toBe(3);
    expect(parseCountInput('')).toBeNull();
    expect(parseCountInput('-1')).toBeNull();
    expect(parseCountInput('1.5')).toBeNull();
    expect(parseCountInput('abc')).toBeNull();
    expect(parseCountInput('9007199254740992')).toBeNull();
  });

  it('certSummary в режиме get с пустым items и generated=true показывает обеспеченность', () => {
    const response: WorkerServerCertResponseDto = {
      type: 's3worker',
      generated: true,
      items: [],
    };
    expect(certSummary(response, 'get')).toBe('все контейнеры обеспечены сертами');
  });

  it('certSummary различает семантики get и post', () => {
    const check: WorkerServerCertResponseDto = {
      type: 's3worker',
      generated: false,
      items: [{ instance: 's3worker-a', generated: false }],
    };
    const post: WorkerServerCertResponseDto = {
      type: 's3worker',
      generated: true,
      items: [{ instance: 's3worker-a', generated: true, updated_unix: 1759330000 }],
    };
    expect(certSummary(check, 'get')).toBe('требуется генерация');
    expect(certSummary(post, 'post')).toBe('выпущено >=1 серта');
    expect(certSummary({ type: 's3worker', generated: false, items: [{ instance: 's3worker-a', generated: false }] }, 'post')).toBe('выпуск не требовался');
  });

  it('parseCountInput нормализует пробелы', () => {
    expect(parseCountInput(' 2 ')).toBe(2);
  });

  it('hasServerCertUi скрывает кнопки процесса K для etcdnode', () => {
    expect(hasServerCertUi('etcdnode')).toBe(false);
  });

  it('hasServerCertUi показывает кнопки процесса K для s3worker', () => {
    expect(hasServerCertUi('s3worker')).toBe(true);
  });
});
