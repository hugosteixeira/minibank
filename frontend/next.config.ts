import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  output: "standalone",
  // Tailwind v4 runs as a Turbopack loader; without this rule utility classes are not generated.
  turbopack: { rules: { "*.css": { loaders: ["@tailwindcss/turbopack"] } } },
  devIndicators: false,
  async headers() {
    return [{ source: "/sw.js", headers: [{ key: "Cache-Control", value: "no-cache" }] }];
  },
};

export default nextConfig;
