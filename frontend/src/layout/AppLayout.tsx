import { useEffect, useState } from 'react';
import { AppShell, Button, Group, NavLink, Title } from '@mantine/core';
import { Link, Outlet, useLocation, useNavigate } from 'react-router';
import { logout, me } from '../api/queries';
import { ApiError } from '../api/client';
import { PollingToggle } from './PollingToggle';

const navItems = [
  { to: '/', label: 'Обзор' },
  { to: '/etcd', label: 'etcd' },
  { to: '/workers', label: 'Воркеры' },
  { to: '/s3', label: 'S3' },
  { to: '/alerts', label: 'Алерты' },
];

export function AppLayout() {
  const [ready, setReady] = useState(false);
  const location = useLocation();
  const navigate = useNavigate();

  useEffect(() => {
    let cancelled = false;
    me()
      .then(() => { if (!cancelled) setReady(true); })
      .catch((e) => {
        if (e instanceof ApiError && e.status === 401) navigate('/login');
      });
    return () => { cancelled = true; };
  }, [navigate]);

  async function onLogout() {
    await logout();
    navigate('/login');
  }

  if (!ready) return null;

  return (
    <AppShell header={{ height: 56 }} navbar={{ width: 180, breakpoint: 'sm' }} padding="md">
      <AppShell.Header>
        <Group h="100%" px="md" justify="space-between">
          <Title order={4}>DataCluster AdminPanel</Title>
          <Group>
            <PollingToggle />
            <Button variant="light" onClick={onLogout}>Выйти</Button>
          </Group>
        </Group>
      </AppShell.Header>
      <AppShell.Navbar p="xs">
        {navItems.map((item) => (
          <NavLink
            key={item.to}
            label={item.label}
            component={Link}
            to={item.to}
            active={item.to === '/' ? location.pathname === '/' : location.pathname.startsWith(item.to)}
          />
        ))}
      </AppShell.Navbar>
      <AppShell.Main><Outlet /></AppShell.Main>
    </AppShell>
  );
}
