export default function Offline() {
  return <main style={{ maxWidth: "32rem", padding: "2rem 1rem", margin: "8vh auto", fontFamily: "Arial, sans-serif" }}>
    <p style={{ color: "#002fa7", fontWeight: 700 }}>MiniBank</p>
    <h1>Você está sem conexão</h1>
    <p>Conecte-se à internet para acessar sua conta.</p>
    <form action="/" method="get" style={{ marginTop: "1rem" }}><button style={{ color: "#002fa7", textDecoration: "underline" }}>Tentar novamente</button></form>
  </main>;
}
