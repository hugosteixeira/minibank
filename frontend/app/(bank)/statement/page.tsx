"use client";

import { type Entry } from "@/lib/bank";
import { Entries, Pagination } from "../entries";
import { usePage } from "../use-page";

export default function Statement() {
  const { data, error, setPage, reload } = usePage<Entry>("accounts/me/statement");
  return <>
    <h1>Extrato</h1>
    <section className="panel">
      {error && <><p className="error mb-3" role="alert">{error}</p><button className="secondary" onClick={reload}>Atualizar</button></>}
      {!data && !error && <p role="status">Carregando extrato…</p>}
      {data && <><Entries items={data.items} /><Pagination data={data} onPage={setPage} /></>}
    </section>
  </>;
}
