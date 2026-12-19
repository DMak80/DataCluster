export interface PollingOption {
  label: string;
  ms: number;
}

export const pollingOptions: PollingOption[] = [
  { label: '2 с', ms: 2000 },
  { label: '5 с', ms: 5000 },
  { label: '15 с', ms: 15000 },
  { label: 'Выкл', ms: 0 },
];

export const defaultPollingMs = 5000;
