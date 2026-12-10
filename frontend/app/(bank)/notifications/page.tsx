"use client";

import { useRef, useState } from "react";
import { bank, date, errorMessage, post, type Notice } from "@/lib/bank";
import { unreadChanged } from "../bank-header";
import { Pagination } from "../entries";
import { usePage } from "../use-page";

function content(item: Notice) {
  const transfer = /^You received (R\$ [\d.,]+) from account (\d+)([\s\S]*)$/.exec(item.body);
  return transfer ? `Você recebeu ${transfer[1]} da conta ${transfer[2]}${transfer[3]}.` : item.body;
}

export default function Notifications() {
  const { data, error, setPage, reload } = usePage<Notice>("notifications");
  const locked = useRef(false);
  const [busy, setBusy] = useState(false);
  const [actionError, setActionError] = useState("");

  async function markRead(id: string) {
    if (locked.current) return;
    locked.current = true;
    setBusy(true);
    setActionError("");
    try {
      await bank(`notifications/${id}/read`, post());
      window.dispatchEvent(new Event(unreadChanged));
      reload();
    } catch (error) {
      setActionError(errorMessage(error));
    } finally {
      locked.current = false;
      setBusy(false);
    }
  }

  return <>
    <h1>Notificações</h1>
    <section className="panel">
      {actionError && <p className="error" role="alert">{actionError}</p>}
      {error && <><p className="error mb-3" role="alert">{error}</p><button className="secondary" onClick={reload}>Atualizar</button></>}
      {!data && !error && <p role="status">Carregando notificações…</p>}
      {data?.items.length === 0 && <p>Nenhuma notificação.</p>}
      {data && <>
        <ul className="divide-y divide-[#dcdce1]">
          {data.items.map(item => <li className="grid gap-2 py-4" key={item.id}>
            <div className={item.readAt ? "" : "font-bold"}>
              <p>{item.title === "Money received" ? "Transferência recebida" : item.title}{!item.readAt && <span className="ml-2 text-sm text-[#002fa7]">Não lida</span>}</p>
              <p className="wrap-break-word">{content(item)}</p>
            </div>
            <time dateTime={item.createdAt} className="text-sm text-[#55555e]">{date.format(new Date(item.createdAt))}</time>
            {!item.readAt && <button className="secondary justify-self-start" disabled={busy} onClick={() => void markRead(item.id)}>Marcar como lida</button>}
          </li>)}
        </ul>
        <Pagination data={data} onPage={setPage} />
      </>}
    </section>
  </>;
}
