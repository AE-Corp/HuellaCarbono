import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// El proxy evita configurar CORS en la API: el navegador habla con :5173 y Vite reenvía a :5080.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      "/api": "http://localhost:5080",
      "/salud": "http://localhost:5080",
      "/entrada": "http://localhost:5080",
    },
  },
});
