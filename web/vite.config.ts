import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig(({ mode }) => {
  const apiTarget = loadEnv(mode, process.cwd(), "NIMBI_").NIMBI_API_URL || "http://localhost:5080";
  return {
    plugins: [react()],
    server: {
      port: 5173,
      proxy: {
        "/api": {
          target: apiTarget,
          changeOrigin: true,
          configure: (proxy) => {
            proxy.on("proxyRes", (proxyRes) => {
              const location = proxyRes.headers.location;
              if (location?.startsWith("/") && proxyRes.statusCode && proxyRes.statusCode >= 300 && proxyRes.statusCode < 400) {
                proxyRes.headers.location = `${apiTarget}${location}`;
              }
            });
          }
        }
      },
    },
  };
});
