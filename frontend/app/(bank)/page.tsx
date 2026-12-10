"use client";

import Link from "next/link";
import { useCallback, useEffect, useRef, useState } from "react";
import { ApiError, bank, errorMessage, post, type Account, type Entry, type Page } from "@/lib/bank";
import { formatMoney } from "@/lib/money";
import { Entries } from "./entries";
import { MoneyForm } from "./money-form";

export default function Home() {
  const [account, setAccount] = useState<Account | null>();
  const [statement, setStatement] = useState<Page<Entry>>();
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const opening = useRef(false);

  const refresh = useCallback(async (signal?: AbortSignal) => {
    try {
      const current = await bank<Account>("accounts/me", { signal });
      if (signal?.aborted) return;
      setError("");
      setAccount(current);
      setStatement(undefined);
      const latest = await bank<Page<Entry>>("accounts/me/statement?page=1&pageSize=20", { signal });
      if (!signal?.aborted) setStatement(latest);
    } catch (error) {
      if (signal?.aborted) return;
      if (error instanceof ApiError && error.status === 404 && error.problem.code === "account_not_found") {
        setError("");
        setAccount(null);
        setStatement(undefined);
      } else {
        setError(errorMessage(error));
      }
    }
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    void Promise.resolve().then(() => {
      if (!controller.signal.aborted) return refresh(controller.signal);
    });
    return () => controller.abort();
  }, [refresh]);

  async function openAccount() {
    if (opening.current) return;
    opening.current = true;
    setBusy(true);
    try {
      await bank("accounts", post());
      await refresh();
    } catch (error) {
      if (error instanceof ApiError && error.problem.code === "account_exists") await refresh();
      else setError(errorMessage(error));
    } finally {
      opening.current = false;
      setBusy(false);
    }
  }

  return <>
    <h1>Minha conta</h1>
    {error && <div className="flex flex-wrap items-center gap-3"><p className="error" role="alert">{error}</p>
      <button className="secondary" onClick={() => void refresh()}>Atualizar</button></div>}
    {account === undefined && !error && <p role="status">Carregando conta…</p>}
    {account === null && <section className="panel grid justify-items-start gap-4">
      <p>Abra sua conta para começar a movimentar dinheiro.</p>
      <button className="primary" onClick={openAccount} disabled={busy}>Abrir minha conta</button>
    </section>}
    {account && <>
      <section className="panel border-t-4 border-t-[#002fa7]">
        <p className="text-sm font-bold text-[#55555e]">Saldo disponível</p>
        <p className="number mt-2 text-4xl font-bold tracking-tight sm:text-5xl">{formatMoney(account.balanceCents)}</p>
        <dl className="mt-6 flex flex-wrap gap-x-10 gap-y-3 border-t border-[#dcdce1] pt-4">
          <div><dt className="text-sm text-[#55555e]">Titular</dt><dd className="wrap-break-word font-bold">{account.ownerName}</dd></div>
          <div><dt className="text-sm text-[#55555e]">Número da conta</dt><dd className="number font-bold">{account.number}</dd></div>
        </dl>
      </section>
      <MoneyForm onSuccess={refresh} />
      {statement && <section className="panel">
        <div className="mb-2 flex flex-wrap items-center justify-between gap-2"><h2>Movimentações recentes</h2><Link href="/statement">Ver extrato</Link></div>
        <Entries items={statement.items.slice(0, 3)} />
      </section>}
    </>}
  </>;
}
