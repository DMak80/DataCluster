import { Alert, Loader } from '@mantine/core';

export function LoadState({ loading, error }: { loading: boolean; error: Error | null }) {
  if (loading) return <Loader />;
  if (error) return <Alert color="red">{error.message}</Alert>;
  return null;
}
