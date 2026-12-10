"use client";

import Link from "next/link";
import { useRouter } from "next/navigation";
import { useRef, useState, type FormEvent } from "react";
import { ApiError, errorMessage, post, request } from "@/lib/bank";

const fields = {
  name: ["Nome", "text", "name", "Informe um nome de atÃ© 100 caracteres."],
  email: ["E-mail", "email", "email", "Informe um e-mail vÃ¡lido de atÃ© 254 caracteres."],
  password: ["Senha", "password", "current-password", "A senha deve ter pelo menos 8 caracteres."],
} as const;

export function AuthForm({ signup = false }: { signup?: boolean }) {
  const router = useRouter();
  const locked = useRef(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({});
  const visibleFields = signup ? ["name", "email", "password"] as const : ["email", "password"] as const;

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (locked.current) return;
    locked.current = true;
    setBusy(true);
    setError("");
    setFieldErrors({});
    try {
      const data = Object.fromEntries(new FormData(event.currentTarget));
      await request(signup ? "/api/register" : "/api/session", post(data));
      router.replace(signup ? "/login?cadastro=1" : "/");
    } catch (error) {
      if (error instanceof ApiError && error.problem.errors) {
        setFieldErrors(Object.fromEntries(visibleFields.filter(field => error.problem.errors?.[field]).map(field => [field, fields[field][3]])));
      } else if (error instanceof ApiError && error.problem.code === "email_taken") {
        setFieldErrors({ email: "Este e-mail jÃ¡ estÃ¡ cadastrado." });
      } else {
        setError(error instanceof ApiError && error.status === 401 ? "E-mail ou senha invÃ¡lidos." : errorMessage(error));
      }
    } finally {
      locked.current = false;
      setBusy(false);
    }
  }

  return <form className="grid gap-5" method="post" onSubmit={submit}>{/* post: before hydration a GET would put the password in the URL */}
    {visibleFields.map(field => {
      const [label, type, autocomplete] = fields[field];
      return <label key={field}>{label}
        <input name={field} type={type} autoComplete={signup && field === "password" ? "new-password" : autocomplete}
          disabled={busy} aria-invalid={Boolean(fieldErrors[field])} aria-describedby={fieldErrors[field] ? `${field}-error` : undefined} />
        {fieldErrors[field] && <span id={`${field}-error`} className="error text-sm" role="alert">{fieldErrors[field]}</span>}
      </label>;
    })}
    {error && <p className="error" role="alert">{error}</p>}
    <button className="primary" disabled={busy}>{signup ? "Criar cadastro" : "Entrar"}</button>
    <Link href={signup ? "/login" : "/signup"}>{signup ? "JÃ¡ tenho cadastro" : "Criar cadastro"}</Link>
  </form>;
}
