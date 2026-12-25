import { defineConfig } from "vitest/config";
import path from "node:path";

export default defineConfig({
  resolve: {
    alias: {
      "@fixtures": path.resolve(import.meta.dirname, "../../fixtures"),
      "@": path.resolve(import.meta.dirname, "src"),
    },
  },
  test: { include: ["src/**/*.test.ts"] },
});
