export type Problem = { code?: string; errors?: Record<string, string[]> };
export type Account = { number: string; ownerName: string; balanceCents: bigint };
export type Entry = { id: string; type: string; amountCents: bigint; balanceAfterCents: bigint; description: string; createdAt: string };
export type Notice = { id: string; title: string; body: string; createdAt: string; readAt: string | null };
export type Page<T> = { items: T[]; page: number; pageSize: number; totalCount: number };

export class ApiError extends Error {
  constructor(public status: number, public problem: Problem) {
    super("Falha na solicitação.");
  }
}

const messages: Record<string, string> = {
  account_not_found: "Abra sua conta para continuar.",
  insufficient_funds: "Saldo insuficiente.",
  destination_not_found: "Nenhuma conta encontrada com esse número.",
  same_account: "Escolha uma conta de destino diferente da sua.",
  invalid_amount: "Informe um valor entre R$ 0,01 e R$ 1.000.000,00, com até duas casas decimais.",
  concurrency_conflict: "Outra operação alterou a conta. Tente novamente.",
  service_unavailable: "Serviço indisponível. Tente novamente.",
};

export function errorMessage(error: unknown) {
  if (error instanceof ApiError) {
    if (error.status === 429) return "Muitas tentativas. Aguarde e tente novamente.";
    return messages[error.problem.code ?? ""] ?? "Não foi possível concluir a solicitação. Tente novamente.";
  }
  return "Falha na conexão. Verifique sua internet e tente novamente.";
}

export async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, { ...init, cache: "no-store" });
  if (response.status === 401 && path.startsWith("/api/bank/")) window.location.replace("/login");
  if (!response.ok) throw new ApiError(response.status, await response.json().catch(() => ({})));
  if (response.status === 204) return undefined as T;
  // Read Int64 cents from the original JSON token, before JS number rounding.
  return JSON.parse(await response.text(), (key, value, context?: { source?: string }) => {
    if (key.endsWith("Cents") && typeof value === "number") {
      if (context?.source) return BigInt(context.source);
      if (Number.isSafeInteger(value)) return BigInt(value);
      throw new Error("Valor fora da faixa suportada pelo navegador.");
    }
    return value;
  }) as T;
}

export function bank<T>(path: string, init?: RequestInit) {
  return request<T>(`/api/bank/${path}`, init);
}

export function post(data?: object, key?: string): RequestInit {
  const headers = new Headers();
  if (data) headers.set("Content-Type", "application/json");
  if (key) headers.set("Idempotency-Key", key);
  return { method: "POST", headers, body: data ? JSON.stringify(data) : undefined };
}

export const date = new Intl.DateTimeFormat("pt-BR", { dateStyle: "short", timeStyle: "short" });
