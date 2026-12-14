# Ofertas Afiliado: arquitetura e modelo de dados (v1, implementado)

> Status: implementado no MVP. O DDL oficial fica em `src/Ofertas.Infrastructure/Persistence/Migrations/0001_initial.sql`;
> este documento explica o porquê.
> Itens marcados com **[VERIFICAR]** dependem de documentação oficial ou termos
> de programa que ainda precisam ser conferidos com acesso real à conta.

## 1. Visão geral

Monólito modular em .NET 10 (ASP.NET Core) + SQL Server 2022, com **dois processos**
que compartilham o mesmo código de domínio:

- **Api**: endpoints de administração (cadastro, aprovação, métricas) e o
  **redirecionador público** `/r/{code}`, que registra o clique e faz 302 para o
  link de afiliado.
- **Worker**: jobs periódicos com `BackgroundService` + `PeriodicTimer` (coleta de preço,
  rollup diário, detecção, rascunho por LLM, publicação no Telegram, snapshot de
  membros) e o long polling dos botões de aprovação. Quartz/Hangfire só se justificariam
  com cron complexo ou vários Workers.

Por que não microsserviços: um MVP com um único desenvolvedor não ganha nada
com deploy independente, e paga em rede, consistência e observabilidade. A
separação Api/Worker existe por um motivo concreto: o redirecionador precisa
continuar respondendo rápido mesmo quando um job de coleta está pesado.

```mermaid
flowchart LR
  subgraph Fontes
    SH[Shopee Affiliate Open API]
    AZ[Amazon PA-API / Creators API]
    MN[Cadastro manual]
  end

  subgraph Worker
    C[Coleta de preço] --> R[Rollup diário]
    R --> D[Detecção de oferta]
    D --> L[Rascunho via LLM]
    P[Publicador Telegram<br/>outbox + rate limit]
    S[Snapshot de membros]
  end

  subgraph Api
    ADM[Admin / Aprovação]
    RED["/r/{code} redirecionador"]
    MET[Métricas]
  end

  DB[(SQL Server)]

  SH & AZ & MN --> C
  C & R & D & L & P & S <--> DB
  ADM & RED & MET <--> DB
  L -->|post pendente| ADM
  ADM -->|aprovado → outbox| P
  P --> TG[Telegram Bot API]
  U[Usuário no grupo] -->|clica| RED -->|302| MK[Marketplace]
```

### Organização da solução

```
src/
  Ofertas.Domain/          # regras puras, sem I/O: DealDetector, PriceWindow, SubIdBuilder
  Ofertas.Application/     # casos de uso, interfaces (IPriceSource, ILlmClient, IPublisher)
  Ofertas.Infrastructure/  # EF Core, adaptadores Shopee/Amazon/Telegram/LLM
  Ofertas.Api/             # Minimal APIs, Swagger, redirecionador
  Ofertas.Worker/          # BackgroundService + PeriodicTimer
tests/
  Ofertas.UnitTests/           # domínio (testes de tabela da detecção) + adaptadores com HTTP stubado
  Ofertas.Integration.Tests/   # Testcontainers (SQL Server real) + WebApplicationFactory
docker-compose.yml             # sqlserver + api + worker
```

## 2. Fontes de preço

Interface única, um adaptador por fonte:

```csharp
public interface IPriceSource
{
    string Marketplace { get; }
    Task<IReadOnlyList<PriceQuote>> FetchAsync(IReadOnlyList<ProductRef> products, CancellationToken ct);
}
```

| Fonte | Situação | Observações |
|---|---|---|
| Shopee Affiliate Open API | Principal no MVP | GraphQL, exige conta de afiliado aprovada. Tem consulta de ofertas de produto e geração de short link com sub-IDs. Filtros exatos por item e limites de taxa: **[VERIFICAR]** na doc da conta. |
| Amazon | Opcional, atrás de feature flag | A PA-API 5 exige vendas qualificadas para liberar acesso e cassa o acesso sem vendas recentes. Há anúncio de migração para a "Creators API": **[VERIFICAR]** qual está valendo antes de escrever o adaptador. |
| Manual | Sempre disponível | Admin cadastra produto, URL de afiliado e preço observado. Serve de fallback e para testes. |
| Scraping | **Fora do MVP** | Se entrar, vai num projeto `Ofertas.Scraping` isolado, desligado por padrão, com o risco documentado em `docs/RISKS.md`. |

**Cuidado com variações:** na Shopee um anúncio tem preço por variação (cor,
tamanho), e a API tende a devolver faixa mín./máx. O produto rastreado precisa
apontar para **uma variação** (ou registrar explicitamente que usa o mínimo),
senão a mediana mistura itens diferentes e a detecção perde o sentido.

## 3. Modelo de dados (SQL Server)

Valores monetários em centavos (`bigint`), nunca `float`. Datas em `timestamptz` (UTC).
O DDL completo está em `0001_initial.sql`; abaixo vão as tabelas e as decisões.

```mermaid
erDiagram
  niche ||--o{ product : classifica
  niche ||--o{ deal_rule : "regra própria (opcional)"
  product ||--o{ price_observation : coleta
  product ||--o{ price_daily : resume
  deal_rule ||--o{ deal_candidate : avaliou
  product ||--o{ deal_candidate : gera
  deal_candidate ||--o{ post : "1 por canal"
  channel ||--o{ post : recebe
  post ||--|| affiliate_link : usa
  affiliate_link ||--o{ click : registra
  channel ||--o{ channel_snapshot : mede
  post ||--o| outbox_message : agenda
```

| Tabela | Papel | Decisões |
|---|---|---|
| `product` | Catálogo | `marketplace` é texto com CHECK (`manual`, `shopee`, `amazon`): três valores fixos não pedem tabela. Unicidade em `(marketplace, external_id, coalesce(variant_id,''))`. Produto manual exige `manual_affiliate_url` (CHECK). |
| `price_observation` | Cada coleta | Particionada por mês (partition function `pf_month`, RANGE RIGHT; a procedure `ensure_price_partitions`, chamada pelo Worker, faz SPLIT dos meses à frente). PK `(product_id, observed_at)` + `NOT EXISTS` com `UPDLOCK, HOLDLOCK` tornam a ingestão idempotente. |
| `price_daily` | 1 ponto/produto/dia local | `close_price_cents` = última observação **em estoque** do dia em America/Sao_Paulo. É a base da mediana. |
| `deal_rule` | Parâmetros da detecção | Uma regra padrão (`niche_id null`) + uma opcional por nicho (índice único parcial). |
| `deal_candidate` | Cada avaliação | Grava aceitos **e rejeitados** com `rejection_reason` e `rule_snapshot` (JSON em `nvarchar(max)` com `CHECK (isjson(...)=1)`): responde "por que não postou?" mesmo depois de a regra mudar. Status: `accepted → drafted` ou `rejected`. |
| `channel` | Destino | `telegram` exige `external_chat_id`. `sub_id_code` vira o primeiro sub-ID. `max_posts_per_hour` é o limite editorial. |
| `post` | Um por (candidato, canal) | `hook_text` (parte livre) separado de `body_text` (texto final do template). Status: `draft → pending_approval → approved → published`, ou `rejected` / `failed` / `expired`. |
| `affiliate_link` | Link do post | `short_code` público (8 chars, sem 0/O/1/l/I) + `target_url` da rede + `sub_ids` (array JSON em `nvarchar`, coleção primitiva do EF Core). |
| `click` | Cada acesso a `/r/{code}` | `visitor_hash` com sal diário, sem IP cru. `is_probable_bot` marca previews de link. |
| `channel_snapshot` | Membros ao longo do tempo | O denominador possível para métricas, já que não há impressões. |
| `outbox_message` | Fila de publicação | `not_before`, `attempts`, `locked_until` (lease) e `done_at`. Índice parcial só nas pendentes. |

**Por que SQL explícito e não EF Migrations:** particionamento, índices filtrados, colunas
computadas (`variant_key`, `niche_key` para unicidade com NULL), CHECKs e a procedure ficam
legíveis num arquivo revisável. O EF Core só mapeia (com
`UseSnakeCaseNamingConvention`, e nomes explícitos onde a convenção erra, como `median30_cents`).
Um `MigrationRunner` cria o banco se faltar e aplica os `.sql` em ordem (lotes separados por `GO`), com `sp_getapplock` porque Api e Worker sobem juntos.

## 4. Detecção de oferta real

Função pura em `Ofertas.Domain`, testada por tabela. Entrada: série diária e
regra. Saída: aceita/rejeita com motivo.

1. **Histórico suficiente:** pelo menos `min_history_days` dias com dado dentro da
   janela de referência. Se não houver, `insufficient_history`. Produto novo **não**
   vira oferta automática, no máximo uma sugestão manual.
2. **Preço de referência:** mediana do `close_price` em
   `[hoje - reference_window_days, hoje - exclude_recent_days)`.
   Excluir os últimos dias é a defesa principal contra o "metade do dobro": se o
   vendedor subiu o preço na semana anterior para depois "dar desconto", essa
   alta fica fora da referência.
3. **Inflação recente:** se o máximo dos dias excluídos estiver acima de
   `referência × (1 + inflation_threshold_pct)`, marca `inflation_detected`.
   Política padrão `flag_only`: aceita se o desconto **real** passar do mínimo
   (subiu para 200 e caiu para 80 contra uma referência de 100 é oferta real).
   Com `reject`, descarta qualquer produto inflado.
4. **Desconto real:** `1 − atual / referência ≥ min_discount_pct`.
5. **Selo opcional:** "menor preço em 90 dias" se `atual ≤ min_90`.
6. O post sempre mostra o **desconto real calculado**, nunca o "de/por" do marketplace.

A mediana é calculada no domínio (`PriceStats.Median`, mesma semântica de `PERCENTILE_CONT(0.5)`)
sobre a série diária lida do banco. Assim a regra é testável sem banco e não depende do dialeto SQL.

**Limitação conhecida:** histórico próprio só protege a partir do momento em que a
coleta começa. Se o vendedor manteve o preço inflado por mais tempo que a janela,
ou se o rastreamento começou durante a inflação, a mediana já nasce contaminada.
Mitigação parcial: janela de 90 dias e `min_90` como sinal adicional. Não há
solução completa sem uma fonte externa de histórico.

## 5. Links de afiliado e rastreamento

São duas camadas, porque medem coisas diferentes:

- **Sub-ID da rede** (`canal` + `post`): mede **conversão e comissão** no relatório
  da própria rede. A Shopee aceita sub-IDs na geração do short link.
  A Amazon não tem sub-ID por clique. O equivalente é o *tracking ID*, com
  quantidade limitada por conta. Então "sub-ID por post" na Amazon não é viável;
  fica por canal.
- **Redirecionador próprio** `/r/{code}`: mede **cliques** de forma uniforme entre
  redes e funciona também para links postados manualmente no WhatsApp.

Riscos:
- Se o redirecionador cair, **todo link já postado quebra**. Ele precisa de
  domínio próprio estável e uptime alto, ou seja, é o componente mais crítico do
  sistema, não um detalhe.
- Alguns programas restringem redirecionamento ou encurtamento de link que esconda
  o destino. **[VERIFICAR]** nos termos da Shopee e da Amazon Associados antes de
  usar `/r/` para links da Amazon. Se for proibido, usar o link da rede direto e
  medir cliques só pelo relatório dela.
- **[VERIFICAR]** se os termos de cada programa permitem divulgação em grupos de
  mensagem. Isso varia por programa e país.

## 6. Texto por LLM com aprovação humana

- O LLM escreve **só a parte textual** (gancho, 1 ou 2 linhas sobre o produto).
  Preço, desconto, link e aviso de afiliado entram por **template**, preenchidos
  pelo código. Assim o modelo não tem como inventar um preço.
- Validação pós-geração: rejeitar o rascunho se ele contiver número com "R$" ou
  "%" que não venha dos dados de entrada.
- O aviso de link de afiliado é fixo no template e não pode ser removido na
  edição (alinhado ao guia do CONAR para publicidade de influenciadores).
- `ILlmClient` como interface; implementação com o SDK oficial da Anthropic para C#.
  Modelo configurável (`Llm:Model`, padrão `claude-opus-5-5` com esforço `low`;
  `claude-haiku-5-5` é a opção mais barata para frases curtas, uma decisão de custo).
  Fallback do lado do servidor habilitado para recusas de classificador.
  `llm_model` e `prompt_version` gravados no post.
- O LLM **não recebe** preço nem desconto, só o título e o nicho. Se o gancho falhar
  na validação, há uma nova tentativa com os erros no prompt. Se falhar de novo, o post
  sai sem gancho.
- **Revalidação na aprovação:** se o preço atual mudou mais que X% desde a
  detecção, o post volta a `pending_approval` com aviso. Na publicação, se a
  oferta tiver mais de N horas, revalida de novo ou expira. Preço desatualizado
  num post é o erro mais caro para a reputação do grupo.

Fluxo de aprovação: painel web (`/painel`, Razor Pages com login por cookie), endpoints REST (Swagger) e mensagem privada do bot para o
admin com botões inline *Aprovar/Rejeitar*. Os três caminhos chamam o mesmo
`ApprovalService`. O bot só aceita callbacks do `Telegram:AdminUserId`. A edição do
gancho é feita pela API (`PUT /api/posts/{id}/hook`).

## 7. Publicação no Telegram

- Somente Bot API oficial. WhatsApp: o sistema gera o texto e o link `/r/`
  com sub-ID do canal WhatsApp, e uma pessoa cola manualmente.
- **Outbox transacional:** aprovar o post e inserir em `outbox_message` acontecem
  na mesma transação. O publicador consome com `UPDLOCK, READPAST, ROWLOCK` (o "SKIP LOCKED" do SQL Server).
  Isso evita post duplicado e post perdido se o processo cair.
- **Rate limit** (limites documentados pelo Telegram, sujeitos a mudança):
  cerca de 1 msg/s por chat, cerca de 20 msgs/min por grupo, cerca de 30 msgs/s
  no total. Token bucket por chat + global. Em `429`, respeitar `retry_after`
  da resposta.
- Mesmo dentro do limite técnico, o limite **editorial** importa mais. Um teto
  configurável de posts por canal/hora evita que o grupo vire spam e perca membros.

## 8. Métricas

- Cliques por post, por canal, por nicho, por hora/dia da semana do post.
- **Correção de premissa sobre CTR:** a Bot API **não** informa visualizações
  de mensagem, e o WhatsApp também não. Sem visualizações não existe CTR
  verdadeiro (cliques ÷ impressões). O MVP mede
  **cliques por 1.000 membros** usando `channel_snapshot` (via `getChatMemberCount`)
  e chama isso de "taxa de clique por alcance potencial", não de CTR.
- Filtro de bots: cliques de pré-visualização de link (crawlers do Telegram e do
  WhatsApp geram requisições) marcados por user-agent e excluídos por padrão.
- Conversões (fase 2): importar relatório de conversão da Shopee por sub-ID.
  É a métrica que de fato importa: clique sem venda não paga nada.

## 9. Testes

- **Domínio:** testes de tabela para `DealDetector` (histórico curto, inflação
  pré-desconto, desconto real abaixo/acima do limite, série com buracos).
- **Integração:** Testcontainers com SQL Server real (particionamento, `READPAST`,
  `OPENJSON` e `MERGE` não existem em SQLite/in-memory) + `WebApplicationFactory`
  percorrendo o fluxo pela API, com relógio controlável e publicador falso.
- **Adaptadores:** `HttpMessageHandler` stubado para Telegram (200, 429, 403, 502 não-JSON)
  e fixtures JSON para a Shopee. Quando houver conta, trocar as fixtures por respostas reais gravadas.

## 10. Por que SQL Server (e o que isso custa)

Escolha do dono do projeto. Equivalências usadas em relação ao desenho original em Postgres:

| Necessidade | SQL Server |
|---|---|
| Fila sem disputa (`SKIP LOCKED`) | `WITH (UPDLOCK, READPAST, ROWLOCK)` + `OUTPUT inserted.id` |
| Última linha por grupo (`DISTINCT ON`) | `ROW_NUMBER() OVER (PARTITION BY ...)` |
| Inserção em lote (`unnest`) | Um parâmetro JSON lido com `OPENJSON ... WITH (...)` |
| Upsert (`ON CONFLICT`) | `MERGE ... WITH (HOLDLOCK)` |
| `jsonb` / `text[]` | `nvarchar` + `CHECK (ISJSON(...) = 1)` |
| Índice parcial com expressão | Coluna computada persistida + índice filtrado |
| Partição por mês | Partition function/scheme + `SPLIT RANGE` |
| Lock de migration | `sp_getapplock` |

Custos a considerar: licença em produção (Developer só para dev; Express limitado a 10 GB;
ou Azure SQL), imagem Docker só amd64 e com cerca de 2 GB de RAM, e o `AT TIME ZONE` com nomes de
fuso do Windows. Por isso a hora local das métricas é calculada em C# com o fuso IANA da aplicação.

## 11. Fora do MVP

Scraping, automação de WhatsApp, multiusuário/multi-tenant, painel web completo,
alertas de preço para usuário final.
