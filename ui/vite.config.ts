import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig({
  plugins: [react()],
  build: { outDir: "dist" },
  server: {
    // The inner dev loop only. In the container the API serves this bundle itself, so requests are
    // same-origin and no proxy exists - which is also why the API has no CORS policy and needs none.
    proxy: { "/api": "http://localhost:8080" },
  },
});
