import { describe, expect, it } from 'vitest';
import type { WorkersViewDto } from '../api/dto';
import { certErrorAlertMessage, certErrorInstances } from './workerCertAlert';

// Смешанный ответ GET /api/workers для проверки алерта (arch/adminpanel/03-panels.md §3).
function workersView(): WorkersViewDto {
  return {
    workers: [
      {
        worker: 'etcdnode',
        instances: [
          {
            instance: 'node-1',
            url: 'https://node-1:8080',
            sinceUnix: 1,
            health: 'healthy',
            certThumbprint: 'aa',
            applyStatus: 'applied',
            targetCertThumbprint: 'aa',
          },
          {
            instance: 'node-2',
            url: 'https://node-2:8080',
            sinceUnix: 1,
            health: 'healthy',
            certThumbprint: 'bb',
            applyStatus: 'cert-error',
            targetCertThumbprint: 'cc',
          },
          {
            instance: 'node-3',
            url: 'https://node-3:8080',
            sinceUnix: 1,
            health: 'unreachable',
            certThumbprint: null,
            applyStatus: 'unknown',
            targetCertThumbprint: null,
          },
          {
            instance: 'node-4',
            url: 'https://node-4:8080',
            sinceUnix: 1,
            health: 'healthy',
            certThumbprint: 'dd',
            applyStatus: 'cert-error',
            targetCertThumbprint: null,
          },
        ],
        targetCert: null,
        certs: [],
        apiClientServices: [],
      },
    ],
  };
}

describe('workerCertAlert', () => {
  it('returns only cert-error instances', () => {
    expect(certErrorInstances(workersView())).toEqual(['node-2', 'node-4']);
  });

  it('alert message is null when no cert-error', () => {
    const view = workersView();
    view.workers[0].instances = view.workers[0].instances.filter(i => i.applyStatus !== 'cert-error');
    expect(certErrorInstances(view)).toEqual([]);
    expect(certErrorAlertMessage(certErrorInstances(view))).toBeNull();
  });
});
