"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useEffect, useState } from "react";
import { bank, request, errorMessage, type Notice, type Page } from "@/lib/bank";

export const unreadChanged = "minibank:unread";

export function BankHeader() {
  const path = usePathname();
  const [unread, setUnread] = useState(0);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let pending: AbortController | undefined;
    function refresh() {
      if (document.visibilityState !== "visible") return;
      pending?.abort();
      const controller = new AbortController();
      pending = controller;
      void bank<Page<Notice>>("notifications?unreadOnly=true&pageSize=1", { signal: controller.signal })
        .then(page => { if (!controller.signal.aborted) setUnread(page.totalCount); })
        .catch(() => {});
    }
    refresh();
    const timer = window.setInterval(refresh, 15_000);
    document.addEventListener("visibilitychange", refresh);
    window.addEventListener(unreadChanged, refresh);
    return () => {
      pending?.abort();
      window.clearInterval(timer);
      document.removeEventListener("visibilitychange", refresh);
      window.removeEventListener(unreadChanged, refresh);
    };
  }, []);

  async function signOut() {
    setBusy(true);
    setError("");
    try {
      await request("/api/session", { method: "DELETE" });
      window.location.replace("/login");
    } catch (error) {
      setError(errorMessage(error));
      setBusy(false);
    }
  }

  return <header className="border-b border-[#dcdce1] bg-white">
    <div className="mx-auto flex max-w-4xl flex-wrap items-center justify-between gap-x-5 px-4 py-2 sm:px-8">
      <Link className="text-xl font-bold tracking-tight" href="/">MiniBank</Link>
      <button className="text-sm font-bold text-[#002fa7] sm:order-last" onClick={signOut} disabled={busy}>Sair</button>
      <nav aria-label="Navegação principal" className="flex w-full flex-wrap items-center gap-4 py-2 text-sm sm:w-auto">
        <Link href="/" aria-current={path === "/" ? "page" : undefined}>Conta</Link>
        <Link href="/statement" aria-current={path === "/statement" ? "page" : undefined}>Extrato</Link>
        <Link href="/notifications" aria-current={path === "/notifications" ? "page" : undefined}>
          Notificações{unread > 0 && <span className="ml-1 bg-[#002fa7] px-1.5 py-0.5 text-xs font-bold text-white" aria-label={`${unread} não lidas`}>{unread}</span>}
        </Link>
      </nav>
      {error && <p className="error w-full" role="alert">{error}</p>}
    </div>
  </header>;
}
