import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

// Сборка SPA: prod-бандл в wwwroot Api; dev-прокси /api на HTTPS-панель :7080.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': { target: 'https://localhost:7080', changeOrigin: true, secure: false },
    },
  },
  build: {
    outDir: '../src/DataCluster.AdminPanel.Api/wwwroot',
    emptyOutDir: true,
  },
});
