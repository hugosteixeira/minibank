import type { Metadata, Viewport } from "next";
import type { ReactNode } from "react";
import { ServiceWorker } from "./service-worker";
import "./globals.css";

export const metadata: Metadata = { title: "MiniBank", icons: { icon: "/icon.svg" } };
export const viewport: Viewport = { themeColor: "#002fa7" };

export default function RootLayout({ children }: { children: ReactNode }) {
  return <html lang="pt-BR"><body>{children}<ServiceWorker /></body></html>;
}
