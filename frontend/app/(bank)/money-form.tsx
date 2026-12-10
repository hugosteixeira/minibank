"use client";

import { useState, type FormEvent } from "react";
import { ApiError, bank, errorMessage, post } from "@/lib/bank";
import { parseAmount } from "@/lib/money";
import { useActionKey } from "@/lib/use-action-key";

const labels = { deposits: "Depositar", withdrawals: "Sacar", transfers: "Transferir" };
type Operation = keyof typeof labels;

export function MoneyForm({ onSuccess }: { onSuccess: () => Promise<void> }) {
  const [operation, setOperation] = useState<Operation | null>(null);
  const [error, setError] = useState("");
  const [success, setSuccess] = useState(false);
  const { busy, rotate, submit } = useActionKey();

  function open(next: Operation) {
    rotate("open");
    setError("");
    setSuccess(false);
    setOperation(next);
  }

  function send(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!operation) return;
    const data = new FormData(event.currentTarget);
    const amountCents = parseAmount(String(data.get("amount")));
    if (amountCents === null) {
      setError(errorMessage(new ApiError(422, { code: "invalid_amount" })));
      return;
    }
    const body = operation === "transfers"
      ? { amountCents, toAccountNumber: String(data.get("destination")).trim(), description: String(data.get("description")) }
      : { amountCents };
    void submit(async key => {
      setError("");
      try {
        await bank(`accounts/me/${operation}`, post(body, key));
      } catch (error) {
        setError(errorMessage(error));
        return;
      }
      rotate("success");
      setOperation(null);
      setSuccess(true);
      await onSuccess();
    });
  }

  return <>
    <div className="flex flex-wrap gap-2" aria-label="Operações">
      {(Object.keys(labels) as Operation[]).map(action =>
        <button className={operation === action ? "primary" : "secondary"} key={action} disabled={busy || operation === action}
          onClick={() => open(action)}>{labels[action]}</button>)}
    </div>
    {success && <p role="status">Operação concluída.</p>}
    {operation && <form className="panel grid gap-4" key={operation} onSubmit={send} onChange={() => rotate("change")}>
      <h2>{labels[operation]}</h2>
      <fieldset disabled={busy} className="grid gap-4">
        <label>Valor (R$)<input name="amount" inputMode="decimal" placeholder="0,00" required /></label>
        {operation === "transfers" && <>
          <label>Conta de destino<input name="destination" inputMode="numeric" pattern="[0-9]{8}" maxLength={8} required /></label>
          <label>Descrição (opcional)<input name="description" maxLength={100} /></label>
        </>}
      </fieldset>
      {error && <p className="error" role="alert">{error}</p>}
      <div className="flex flex-wrap gap-2">
        <button className="primary" disabled={busy}>{labels[operation]}</button>
        <button type="button" className="secondary" disabled={busy} onClick={() => setOperation(null)}>Cancelar</button>
      </div>
    </form>}
  </>;
}
