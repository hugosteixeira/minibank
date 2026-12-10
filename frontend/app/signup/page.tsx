import { AuthForm } from "../auth-form";

export default function Signup() {
  return <main className="mx-auto grid min-h-dvh max-w-md content-center gap-5 px-4 py-10">
    <p className="font-bold text-[#002fa7]">MiniBank</p>
    <section className="panel grid gap-6"><h1>Cadastro</h1><AuthForm signup /></section>
  </main>;
}
