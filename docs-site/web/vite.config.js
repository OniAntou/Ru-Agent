import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// One entry (src/main.jsx) with fixed file names so the site template can link them. base "./"
// keeps any chunk URL relative to cover.js, wherever the site is served from.
export default defineConfig({
  base: "./",
  plugins: [react()],
  server: { fs: { allow: ["../.."] } },
  build: {
    outDir: "dist",
    emptyOutDir: true,
    cssCodeSplit: false,
    rollupOptions: {
      input: "src/main.jsx",
      output: {
        entryFileNames: "cover.js",
        chunkFileNames: "chunks/[name]-[hash].js",
        assetFileNames: "cover[extname]"
      }
    }
  }
});
