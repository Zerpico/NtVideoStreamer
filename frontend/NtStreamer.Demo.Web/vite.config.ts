import { defineConfig } from 'vite';

export default defineConfig({
  server: {
    port: 7256,
    strictPort: true,
    proxy: Object.fromEntries(['/api', '/hubs', '/mse'].map(path => [path, {
      target: 'http://localhost:8080', ws: true, changeOrigin: true,
    }])),
  },
});
