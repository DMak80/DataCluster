import { SegmentedControl } from '@mantine/core';
import { pollingOptions } from '../polling/pollingOptions';
import { usePollingControls } from '../polling/PollingContext';

export function PollingToggle() {
  const { pollingMs, setPollingMs } = usePollingControls();
  return (
    <SegmentedControl
      value={String(pollingMs)}
      onChange={(value) => setPollingMs(Number(value))}
      data={pollingOptions.map((option) => ({ label: option.label, value: String(option.ms) }))}
    />
  );
}
