import { describe, expect, it } from 'vitest';
import type { CreateS3ClusterPanelRequest, CreateS3InstancePanelRequest, S3UsageDto } from '../api/dto';
import { clusterState, diskUsagePercent, validateCreateRequest, validateResources } from './s3Validation';

describe('s3Validation', () => {
  it('clusterState: отсутствие state означает ACTIVE, заявки сохраняют своё состояние', () => {
    expect(clusterState(undefined)).toBe('ACTIVE');
    expect(clusterState(null)).toBe('ACTIVE');
    expect(clusterState('ACTIVE')).toBe('ACTIVE');
    expect(clusterState('NOT_INITIALIZED')).toBe('NOT_INITIALIZED');
    expect(clusterState('TO_REMOVE')).toBe('TO_REMOVE');
  });

  it('validateCreateRequest принимает 0 инстансов и валидные имена и селекторы', () => {
    const empty: CreateS3ClusterPanelRequest = { name: 'backups', instances: [] };
    expect(validateCreateRequest(empty)).toBeNull();

    const full: CreateS3ClusterPanelRequest = {
      name: 'a_1',
      etcdBackup: true,
      instances: [
        { name: 'east1', placement: { dockerHost: 'h1' }, resources: { cpu: '2', memGi: 4, diskGi: 200 } },
        { name: 'east2', placement: { swarmNode: 'n1' } },
        { name: 'west1', placement: { swarmLabels: { geo: 'dc1' } } },
      ],
    };
    expect(validateCreateRequest(full)).toBeNull();
  });

  it('validateCreateRequest отклоняет невалидные имена и ресурсы вне границ канона', () => {
    for (const name of ['', 'A', '1backups', 'a-b', 'a'.repeat(64)]) {
      expect(validateCreateRequest({ name, instances: [] })).not.toBeNull();
    }

    const instance = (resources: CreateS3InstancePanelRequest['resources']) => ({
      name: 'east1',
      placement: { dockerHost: 'h1' },
      resources,
    });
    expect(validateCreateRequest({ name: 'backups', instances: [instance({ cpu: '0.01', memGi: 1, diskGi: 65536 })] })).toBeNull();
    expect(validateCreateRequest({ name: 'backups', instances: [instance({ cpu: '64' })] })).toBeNull();

    for (const resources of [
      { cpu: '0.009' },
      { cpu: '64.01' },
      { cpu: 'abc' },
      { cpu: '' },
      { memGi: 0 },
      { memGi: 65537 },
      { memGi: 4.5 },
      { diskGi: 0 },
      { diskGi: 65537 },
      { diskGi: 2.5 },
    ]) {
      expect(validateCreateRequest({ name: 'backups', instances: [instance(resources)] })).not.toBeNull();
      expect(validateResources(resources, 'east1')).not.toBeNull();
    }
    expect(validateResources({ cpu: '0.01', memGi: 1, diskGi: 65536 }, 'east1')).toBeNull();
    expect(validateResources(undefined, 'east1')).toBeNull();
  });

  it('validateCreateRequest отклоняет больше 9 инстансов', () => {
    const instances = Array.from({ length: 10 }, (_, i) => ({
      name: `node${i}`,
      placement: { dockerHost: 'h1' },
    }));
    expect(validateCreateRequest({ name: 'backups', instances })).not.toBeNull();
  });

  it('validateCreateRequest отклоняет дубли имён инстансов и пустой placement', () => {
    const duplicate: CreateS3ClusterPanelRequest = {
      name: 'backups',
      instances: [
        { name: 'east1', placement: { dockerHost: 'h1' } },
        { name: 'east1', placement: { dockerHost: 'h2' } },
      ],
    };
    expect(validateCreateRequest(duplicate)).not.toBeNull();

    const emptyPlacement: CreateS3ClusterPanelRequest = {
      name: 'backups',
      instances: [{ name: 'east1', placement: {} }],
    };
    expect(validateCreateRequest(emptyPlacement)).not.toBeNull();

    const emptyLabels: CreateS3ClusterPanelRequest = {
      name: 'backups',
      instances: [{ name: 'east1', placement: { swarmLabels: {} } }],
    };
    expect(validateCreateRequest(emptyLabels)).not.toBeNull();
  });

  it('diskUsagePercent считает процент по usedBytes/totalBytes и возвращает null при totalBytes<=0', () => {
    const usage: S3UsageDto = { usedBytes: 25, totalBytes: 100, updatedUnix: 1760156860 };
    expect(diskUsagePercent(usage)).toBeCloseTo(25);
    expect(diskUsagePercent({ usedBytes: 0, totalBytes: 0, updatedUnix: 1 })).toBeNull();
    expect(diskUsagePercent({ usedBytes: 10, totalBytes: -1, updatedUnix: 1 })).toBeNull();
  });
});
