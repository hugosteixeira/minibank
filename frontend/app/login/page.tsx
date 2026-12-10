import { AuthForm } from "../auth-form";

export default async function Login({ searchParams }: { searchParams: Promise<{ cadastro?: string }> }) {
  const { cadastro } = await searchParams;
  return <main className="mx-auto grid min-h-dvh max-w-md content-center gap-5 px-4 py-10">
    <p className="font-bold text-[#002fa7]">MiniBank</p>
    <section className="panel grid gap-6">
      <h1>Entrar</h1>
      {cadastro === "1" && <p role="status">Cadastro concluído. Entre para abrir sua conta.</p>}
      <AuthForm />
    </section>
  </main>;
}
