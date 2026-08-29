import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      "/api": {
        target: "http://localhost:5080",
        changeOrigin: true,
        configure: (proxy) => {
          proxy.on("proxyRes", (proxyRes) => {
            const location = proxyRes.headers.location;
            if (location?.startsWith("/") && proxyRes.statusCode && proxyRes.statusCode >= 300 && proxyRes.statusCode < 400) {
              proxyRes.headers.location = `http://localhost:5080${location}`;
            }
          });
        }
      }
    }
  }
});
