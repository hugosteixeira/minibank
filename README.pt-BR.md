# MiniBank

[![CI](https://github.com/hugosteixeira/minibank/actions/workflows/ci.yml/badge.svg)](https://github.com/hugosteixeira/minibank/actions/workflows/ci.yml)

[English](README.md) · **Português**

Um banco digital pequeno: uma API em ASP.NET Core 10 que movimenta dinheiro corretamente sob
concorrência, retentativas e queda do broker, e um app web em Next.js que pode ser instalado no
celular. Foi construído em público com agentes de IA, uma spec e um pull request revisado por vez.
O [registro de prompts](docs/prompts) e o [fluxo com IA](docs/ai-workflow.md) mostram o que cada
agente fez e o que foi corrigido.

## O problema

Os bugs que importam num banco são os que aparecem em entrevistas:

| Problema | O que dá errado | Como o MiniBank resolve |
|---|---|---|
| **Concorrência** | Dois saques leem o mesmo saldo e os dois passam | Concorrência otimista com o `xmin` do PostgreSQL e retentativa com backoff e jitter ([ADR 0002](docs/adr/0002-optimistic-concurrency.md)); uma check constraint impede saldo negativo |
| **Retentativas** | O cliente perde a resposta, repete e paga duas vezes | `Idempotency-Key` opcional em depósitos, saques e transferências. A resposta de sucesso é gravada **na mesma transação** que a movimentação; a mesma chave com o mesmo pedido repete o status e o corpo byte a byte, e falhas não gravam nada, então podem ser repetidas ([spec 02](docs/specs/02-transfers.md)) |
| **Eventos perdidos** | A transferência grava, mas o broker está fora e a notificação some | Outbox transacional, publisher confirms, entrega at-least-once e consumidor que deduplica pelo id da mensagem ([ADR 0003](docs/adr/0003-transactional-outbox.md)) |
| **Dinheiro em float** | `0.1 + 0.2` | Centavos inteiros: `long` na API; o app web converte a entrada em centavos inteiros com operações de texto, nunca float. Toda mudança de saldo tem lançamento no extrato, e `saldo == soma(extrato)` é testado ([ADR 0001](docs/adr/0001-money-as-cents-and-ledger.md)) |

## Arquitetura

```mermaid
flowchart LR
  B[Navegador / PWA instalado] -->|sessão em cookie| W[Next.js BFF :3000]
  W -->|JWT Bearer, Idempotency-Key| A[API ASP.NET Core :8080]
  A -->|uma transação: contas, extrato, transferência,<br/>registro de idempotência, outbox| P[(PostgreSQL)]
  O[Publicador do outbox] -->|lotes com SKIP LOCKED| P
  O -->|publisher confirms| R[[RabbitMQ<br/>minibank.events]]
  R --> C[Consumidor de notificações]
  C -->|deduplica por id, ack após o commit| P
```

- **API** (`backend/`): Minimal APIs, EF Core 10 + Npgsql, autenticação JWT, ProblemDetails com
  `code` de negócio, OpenAPI com Scalar em `/docs`, rate limit em `/auth` (login e cadastro).
- **Mensageria**: o publicador do outbox e o consumidor de notificações são `BackgroundService`s no
  processo da API. A API sobe e movimenta dinheiro com o RabbitMQ fora do ar.
- **Web** (`frontend/`): Next.js 16 App Router como backend for frontend. O JWT fica num cookie
  `httpOnly` e nunca chega ao JavaScript. O layout é mobile-first e o app é instalável como PWA.

## Stack

C# / .NET 10 · ASP.NET Core · EF Core · PostgreSQL 17 · RabbitMQ 4 · xUnit · Testcontainers ·
Next.js 16 · TypeScript · Tailwind v4 · Docker Compose · GitHub Actions

## Como rodar

Requisito: Docker.

```bash
docker compose up --build
```

- App web: http://localhost:3000. Cadastre dois usuários e abra uma conta para cada um. Deposite
  com o primeiro, transfira para o número da conta do segundo e entre como o segundo para ver a
  notificação.
- Documentação da API (Scalar): http://localhost:8080/docs
- Painel do RabbitMQ: http://localhost:15672 (guest / guest)

O compose usa uma chave de assinatura JWT chamada `local-development-only…`. Um deploy real precisa
definir `Jwt__SigningKey` (32+ caracteres); a API não sobe sem ela.

## Testes

Requisitos: .NET 10 SDK, Node.js 24 com npm, e Docker para os testes de integração.

```bash
dotnet test backend/MiniBank.slnx           # precisa de Docker: o Testcontainers sobe PostgreSQL e RabbitMQ
cd frontend && npm ci && npm test && npm run lint && npm run build
```

- 42 testes unitários e 108 de integração contra um container real de PostgreSQL (os testes de
  mensageria também sobem o RabbitMQ), mais 4 testes unitários do web em 2 arquivos.
- Os testes cobrem transferências concorrentes nos dois sentidos com o total de dinheiro
  conservado, 20 duplicatas paralelas com a mesma chave movendo dinheiro uma vez só, e a corrida na
  chave primária da idempotência forçada de forma determinística (verificada por mutação).
- Também cobrem o caminho completo transferência → outbox → RabbitMQ → consumidor →
  `GET /notifications`, e a API movimentando dinheiro com o broker inacessível.

O CI roda em todo pull request:

- Build Release com warnings como erro, mais checagem de migração pendente.
- Todos os testes.
- Lint, testes e build do web.
- Build das imagens Docker.

## Como foi construído

As features seguiram este ciclo padrão (a exceção foi o app web, #11: o Claude escreveu a spec e o
Codex escreveu o código e os testes). Ele está escrito em [CLAUDE.md](CLAUDE.md), [AGENTS.md](AGENTS.md)
e na skill `new-feature`:

1. **Issue → spec.** Um subagente `spec-writer` escreve `docs/specs/NN-*.md`; o Claude Code fecha as questões em aberto.
2. **Implementação e testes em paralelo.** O Claude Code escreve o caminho do dinheiro enquanto o Codex escreve os testes a partir da spec, ou o inverso (o Codex construiu o app web).
3. **`money-reviewer`.** Um subagente Claude procura formas de criar, perder ou mover dinheiro duas vezes.
4. **Revisão do Codex.** Uma revisão do Codex em modo somente leitura roda antes do merge. Os achados são postados no PR e corrigidos ou respondidos.
5. **CI verde** no último commit, depois squash merge.

As revisões acharam bugs reais:

- Uma requisição duplicada respondia 422 em vez de repetir a resposta (#9).
- Um timeout do cliente podia derrubar o host inteiro da API (#10).
- Um evento publicado antes de a fila existir era descartado em silêncio (#10).
- O formulário de login vazava a senha na URL antes da hidratação (#11).

A checagem no navegador pegou o CSS do Tailwind faltando, coisa que lint, testes e build deixaram
passar. Detalhes por PR: [docs/ai-workflow.md](docs/ai-workflow.md).

| Etapa | PR |
|---|---|
| Fundação: domínio, banco, compose, CI | [#7](https://github.com/hugosteixeira/minibank/pull/7) |
| Autenticação, contas, depósito, saque, extrato | [#8](https://github.com/hugosteixeira/minibank/pull/8) |
| Transferências e Idempotency-Key | [#9](https://github.com/hugosteixeira/minibank/pull/9) |
| Outbox transacional, RabbitMQ, notificações | [#10](https://github.com/hugosteixeira/minibank/pull/10) |
| App web Next.js PWA | [#11](https://github.com/hugosteixeira/minibank/pull/11) |

## Limites conhecidos

- O rate limit de `/auth` é por IP de conexão. Atrás do app web, todos os usuários dividem a
  mesma cota ([#12](https://github.com/hugosteixeira/minibank/issues/12)).
- Não há refresh token: a sessão dura 60 minutos.
- Não há rotina de limpeza do outbox nem das chaves de idempotência.
- Não há dead-letter exchange: uma mensagem que nunca é publicada segura as seguintes, e a API registra um erro no log.

## Licença

[MIT](LICENSE)
