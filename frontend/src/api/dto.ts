// DTO REST API панели (arch/adminpanel/03-panels.md §2).

export type AlertSeverityName = 'critical' | 'warning' | 'info';

export interface SessionDto {
  authenticated: boolean;
}

export interface EtcdSnapshotExportDto {
  state: string | null;
  lastUploadedUnix: number | null;
  lastObject: string | null;
  lastSha256: string | null;
  sizeBytes: number | null;
  intervalMin: number | null;
  error: string | null;
}

export interface OverviewDto {
  alertsCritical: number;
  alertsWarning: number;
  etcd: { reachable: boolean; endpointsOk: number; endpointsTotal: number; quorumSuspected: boolean };
  declaredNodes: number | null;
  managedNodes: number;
  leader: string | null;
  snapshots: EtcdSnapshotExportDto | null;
  workers: OverviewWorkerDto[];
  s3: OverviewS3Dto;
  snapshotAgeMs: number;
  stale: boolean;
  intervalSeconds: number;
}

export interface OverviewWorkerDto {
  instance: string;
  url: string;
  health: string;
}

export interface EtcdDto {
  endpoints: EtcdEndpointDto[];
  members: EtcdMemberDto[];
  alarms: EtcdAlarmDto[];
  quorumSuspected: boolean;
  lastRefreshUtc: string;
  declaredNodes: number | null;
  createdUnix: number | null;
  nodes: EtcdManagedNodeDto[];
  snapshots: EtcdSnapshotExportDto | null;
}

export interface EtcdEndpointDto {
  url: string;
  reachable: boolean;
  latencyMs: number | null;
  version: string | null;
  dbSizeBytes: number | null;
  leaderMemberId: string | null;
  raftTerm: number | null;
  errors: string[];
  active: boolean;
}

export interface EtcdMemberDto {
  id: string;
  name: string | null;
  peerUrls: string[];
  clientUrls: string[];
  isLeader: boolean;
}

export interface EtcdAlarmDto {
  memberId: string;
  type: string;
}

export interface EtcdManagedNodeDto {
  k: number;
  state: string | null;
  placedOn: string | null;
}

export interface WorkersViewDto {
  workers: WorkerViewDto[];
}

export interface WorkerViewDto {
  worker: string;
  instances: WorkerInstanceDto[];
  targetCert: WorkerCertDto | null;
  certs: CertCheckDto[];
  apiClientServices: string[];
}

export interface WorkerInstanceDto {
  instance: string;
  url: string;
  sinceUnix: number;
  health: string | null;
  certThumbprint: string | null;
  applyStatus: string;
  targetCertThumbprint: string | null;
}

export interface WorkerCertDto {
  thumbprint: string;
  subject: string;
  issuer: string;
  san: string[];
  notBeforeUnix: number;
  notAfterUnix: number;
  updatedUnix: number;
  updatedBy: string | null;
}

export interface CertCheckDto {
  name: string;
  valid: boolean;
  reason: string | null;
  isServer: boolean;
  isOwn: boolean;
}

export interface AlertDto {
  id: string;
  severity: AlertSeverityName;
  kind: string;
  target: string;
  message: string;
  details: Record<string, string> | null;
  sinceUnix: number | null;
  hint: string | null;
  remedy: string | null;
  remedyText: string | null;
}

// Управление воркерами и факты серверных сертов (arch/adminpanel/03-panels.md §2).
export type WorkerType = 'etcdnode' | 's3worker';

export interface WorkerCountResponseDto {
  type: WorkerType;
  count: number;
}

export interface WorkerAddressStatusItemDto {
  instance: string;
  address: string;
  status: 'ACTIVE' | 'STALE' | 'UNREACHABLE';
  leader: boolean;
  last_seen_unix: number;
}

export interface WorkerAddressesResponseDto {
  items: WorkerAddressStatusItemDto[];
}

export interface WorkerServerCertItemDto {
  instance: string;
  generated: boolean;
  updated_unix?: number;
}

export interface WorkerServerCertResponseDto {
  type: WorkerType;
  generated: boolean;
  items: WorkerServerCertItemDto[];
}

export interface ActiveWorkerAddressItemDto {
  instance: string;
  address: string;
}

export interface ActiveWorkerAddressesResponseDto {
  items: ActiveWorkerAddressItemDto[];
}

// S3-раздел: проекция домена и REST /api/s3/* (arch/adminpanel/03-panels.md §2).
export interface S3PlacementDto {
  dockerHost?: string | null;
  swarmNode?: string | null;
  swarmLabels?: Record<string, string> | null;
}

export interface S3ResourcesDto {
  cpu?: string | null;
  memGi?: number | null;
  diskGi?: number | null;
}

export interface S3UsageDto {
  usedBytes: number;
  totalBytes: number;
  updatedUnix: number;
}

export interface S3NodeDto {
  name: string;
  state: string;
  placedOn: string | null;
  placement?: S3PlacementDto | null;
  resources?: S3ResourcesDto | null;
  usage?: S3UsageDto | null;
  denied: boolean;
}

export interface S3AccessKeyMetaDto {
  name: string;
  policy: string;
}

export interface S3ReplicationLinkDto {
  a: string;
  b: string;
}

export interface S3ConnectivityDto {
  state: string;
  checkedUnix: number;
  links: Record<string, Record<string, string>>;
  probeError?: string | null;
}

export interface S3SyncPairDto {
  from: string;
  to: string;
  missing: number;
  extra: number;
  lagBytes?: number | null;
  lagObjects?: number | null;
}

export interface S3SyncDto {
  state: string;
  checkedUnix: number;
  pairs: S3SyncPairDto[];
  lastError?: string | null;
}

export interface S3ClusterSummaryDto {
  name: string;
  state: string;
  nodesTotal: number;
  nodesRunning: number;
  endpoints: string | null;
  connectivityState: string | null;
  syncState: string | null;
  etcdBackup: boolean;
}

export interface S3ClusterDto {
  name: string;
  state: string;
  platform: string;
  nodesDeclared: number;
  etcdBackup: boolean;
  rootUser?: string | null;
  accessKeys?: S3AccessKeyMetaDto[] | null;
  createdUnix: number;
  endpoints: string | null;
  nodes: S3NodeDto[];
  links: S3ReplicationLinkDto[];
  denylist: string[];
  connectivity?: S3ConnectivityDto | null;
  sync?: S3SyncDto | null;
}

export interface OverviewS3Dto {
  clustersTotal: number;
  nodesRunning: number;
  nodesTotal: number;
  alertsCritical: number;
  alertsWarning: number;
}

export interface CreateS3InstancePanelRequest {
  name: string;
  placement: S3PlacementDto;
  resources?: S3ResourcesDto;
}

export interface CreateS3ClusterPanelRequest {
  name: string;
  etcdBackup?: boolean;
  instances: CreateS3InstancePanelRequest[];
}

export interface AddS3NodePanelRequest {
  name: string;
  placement: S3PlacementDto;
  resources: S3ResourcesDto;
}

export interface UpdateS3ResourcesPanelRequest {
  cpu?: string;
  memGi?: number;
  diskGi?: number;
}

export interface PutS3LinksPanelRequest {
  links: S3ReplicationLinkDto[];
}
