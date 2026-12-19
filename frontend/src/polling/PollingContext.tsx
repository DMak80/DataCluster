import { createContext, useContext, useMemo, useState, type ReactNode } from 'react';
import { defaultPollingMs } from './pollingOptions';

interface PollingContextValue {
  pollingMs: number;
  setPollingMs: (ms: number) => void;
}

const PollingContext = createContext<PollingContextValue>({
  pollingMs: defaultPollingMs,
  setPollingMs: () => undefined,
});

export function PollingProvider({ children }: { children: ReactNode }) {
  const [pollingMs, setPollingMs] = useState(defaultPollingMs);
  const value = useMemo(() => ({ pollingMs, setPollingMs }), [pollingMs]);
  return <PollingContext.Provider value={value}>{children}</PollingContext.Provider>;
}

export function usePollingMs(): number {
  return useContext(PollingContext).pollingMs;
}

export function usePollingControls(): PollingContextValue {
  return useContext(PollingContext);
}
