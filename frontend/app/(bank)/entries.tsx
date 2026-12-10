import { date, type Entry, type Page } from "@/lib/bank";
import { formatMoney } from "@/lib/money";

const labels: Record<string, string> = {
  deposit: "Depósito", withdrawal: "Saque", transferin: "Transferência recebida", transferout: "Transferência enviada",
};
const defaults = new Set(["Deposit", "Withdrawal", "Transfer in", "Transfer out", "Transfer received", "Transfer sent", "Transfer"]);

export function Entries({ items }: { items: Entry[] }) {
  if (!items.length) return <p>Nenhuma movimentação.</p>;
  return <ul className="divide-y divide-[#dcdce1]">
    {items.map(entry => <li className="grid gap-2 py-4 sm:grid-cols-2" key={entry.id}>
      <div className="min-w-0">
        <p className="font-bold">{labels[entry.type.toLowerCase()] ?? "Movimentação"}</p>
        {!!entry.description && !defaults.has(entry.description) && <p className="wrap-break-word">{entry.description}</p>}
        <time dateTime={entry.createdAt} className="text-sm text-[#55555e]">{date.format(new Date(entry.createdAt))}</time>
      </div>
      <div className="number sm:text-right">
        <p className="font-bold">{entry.amountCents > 0n ? "+" : ""}{formatMoney(entry.amountCents)}</p>
        <p className="text-sm text-[#55555e]">Saldo após operação {formatMoney(entry.balanceAfterCents)}</p>
      </div>
    </li>)}
  </ul>;
}

export function Pagination({ data, onPage }: { data: Page<unknown>; onPage: (page: number) => void }) {
  return <nav aria-label="Paginação" className="mt-4 flex flex-wrap items-center gap-3">
    <button className="secondary" disabled={data.page <= 1} onClick={() => onPage(data.page - 1)}>Anterior</button>
    <span>Página {data.page}</span>
    <button className="secondary" disabled={data.page * data.pageSize >= data.totalCount} onClick={() => onPage(data.page + 1)}>Próxima</button>
  </nav>;
}
