import { createBrowserRouter, Navigate } from 'react-router';
import { LoginPage } from './auth/LoginPage';
import { AppLayout } from './layout/AppLayout';
import { AlertsPage } from './pages/AlertsPage';
import { EtcdPage } from './pages/EtcdPage';
import { OverviewPage } from './pages/OverviewPage';
import { S3ClusterDetailsPage } from './pages/S3ClusterDetailsPage';
import { S3ClustersPage } from './pages/S3ClustersPage';
import { WorkersPage } from './pages/WorkersPage';

export const router = createBrowserRouter([
  { path: '/login', element: <LoginPage /> },
  {
    path: '/',
    element: <AppLayout />,
    children: [
      { index: true, element: <OverviewPage /> },
      { path: 'etcd', element: <EtcdPage /> },
      { path: 'workers', element: <WorkersPage /> },
      { path: 's3', element: <S3ClustersPage /> },
      { path: 's3/:cluster', element: <S3ClusterDetailsPage /> },
      { path: 'alerts', element: <AlertsPage /> },
      { path: '*', element: <Navigate to="/" replace /> },
    ],
  },
]);
