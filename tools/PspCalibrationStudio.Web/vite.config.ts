import { defineConfig } from "vite";
import { viteSingleFile } from "vite-plugin-singlefile";

export default defineConfig({
  plugins: [viteSingleFile()],
  build: {
    outDir: "../PspCalibrationStudio/wwwroot",
    emptyOutDir: true,
    modulePreload: false,
    target: "es2022",
    rollupOptions: {
      onwarn(warning, warn) {
        // This offline client has no server-component boundary.
        if (warning.code === "MODULE_LEVEL_DIRECTIVE" && /\/(lucide-react|framer-motion)\//.test(warning.id ?? "")) return;
        warn(warning);
      },
    },
  },
});
