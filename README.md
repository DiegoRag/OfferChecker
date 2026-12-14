# Ofertas Afiliado

Backend que encontra **ofertas reais** para grupos de afiliado no Telegram e no WhatsApp. Ele mantém um histórico de preço próprio, descarta o "metade do dobro" (preço inflado antes do desconto), gera o texto do post com LLM, exige aprovação humana e mede cliques por canal e por post.

> Projeto de portfólio. O foco é mostrar decisões de backend: modelagem, consistência, limites externos e testes. Não é um produto pronto para escala.

**Stack:** .NET 10 (LTS) · ASP.NET Core Minimal APIs · EF Core · SQL Server 2022 · xUnit + Testcontainers · Docker Compose · GitHub Actions

---

## O que ele faz

```
Fonte oficial ──► histórico ──► detecção ──► rascunho (LLM) ──► aprovação humana ──► Telegram (outbox)
(Shopee API /    (bruto +       (mediana      + template com       (REST ou botões        WhatsApp: manual
 cadastro manual) diário)       sem dias       preço, link e        do bot)
                                recentes)      aviso de afiliado)
                                                                       usuário clica ──► /r/{code} ──► loja
                                                                                         (registra o clique)
```

1. **Coleta** pelas fontes oficiais: Shopee Affiliate Open API (adaptador pronto, testado contra fixtures) e cadastro manual. Não há scraping (veja [docs/RISKS.md](docs/RISKS.md)).
2. **Histórico** em duas tabelas: `price_observation` (bruta, particionada por mês) e `price_daily` (um ponto por dia local).
3. **Detecção:** a referência é a mediana de `[hoje-90, hoje-14)`. Os 14 dias recentes ficam fora para que a inflação pré-desconto não contamine a referência. A regra exige histórico mínimo e um desconto mínimo configurável por nicho.
4. **Link de afiliado** com sub-IDs `[canal, p{postId}]` e um **redirecionador próprio** para contar cliques de forma uniforme entre redes.
5. **Texto:** o LLM escreve só o gancho. Preço, desconto, link e o aviso "link de afiliado" vêm do template, e o gancho passa por um validador antes de ir para aprovação.
6. **Publicação** só no Telegram, pela Bot API oficial, usando outbox transacional, rate limit por chat e global, `retry_after` no 429 e um limite editorial por hora. WhatsApp é manual.
7. **Métricas:** cliques humanos (os previews de link ficam de fora) e **cliques por 1.000 membros** por post e por nicho×hora.

## Decisões que valem a pena ler

| Decisão | Por quê |
|---|---|
| Mediana **sem os últimos 14 dias** | Contra o "metade do dobro": se o vendedor dobra o preço e "dá 50%", a referência continua no preço antigo e o desconto real fica 0%. Isso está coberto em `DealDetectorTests`. |
| Mediana sobre **`price_daily`**, não sobre observações brutas | Se a coleta roda 4×/dia numa semana e 1×/dia na outra, a mediana bruta pende para a semana com mais amostras. Com um ponto por dia, esse viés some. |
| "Dia" no fuso **America/Sao_Paulo** | Em UTC, o dia brasileiro vira às 21h. |
| Rollup ignora observações **sem estoque** | Preço de item indisponível não é preço que alguém pagou. |
| Inflação recente é **sinalizada**, não rejeitada (padrão) | Se o preço subiu para 200 e caiu para 80, contra uma referência de 100 é uma oferta real. A exclusão dos dias recentes já protege. `InflationPolicy.Reject` existe para quem prefere conservador. |
| LLM **não recebe os números** | O modelo não tem como inventar preço. O validador ainda barra `R$`, `%`, números fora do título, links e promessas não verificáveis ("frete grátis", "só hoje"). |
| **Uma** regra de aprovação para REST e Telegram | `ApprovalService` é a única porta. O botão do bot só aceita o `AdminUserId` configurado. |
| Revalida o preço **na aprovação e na publicação** | Se o preço mudou mais de 5%, não aprova. Aprovado há mais de 6 h, expira. Preço errado num post custa reputação do grupo. |
| **Outbox** + `UPDLOCK, READPAST` | Aprovar e enfileirar acontecem na mesma transação: não há post perdido nem duplicado se o processo cair. |
| CTR → **cliques por 1.000 membros** | A Bot API não expõe visualizações, e sem impressões não existe CTR. O nome da métrica diz o que ela é. |
| IP nunca é salvo | O clique guarda `sha256(sal + dia + ip + ua)`: dá para contar únicos no dia sem rastrear a pessoa entre dias (LGPD, minimização). |
| Token do bot fora dos logs | O token vai na URL da Bot API. Os `HttpClient` são registrados com `RemoveAllLoggers()`. |
| SQL explícito em vez de EF Migrations | Particionamento, índices filtrados, colunas computadas e a procedure de partições ficam legíveis em `0001_initial.sql`. O EF só mapeia. |
| SQL Server | Escolha do dono do projeto. As equivalências com o desenho original em Postgres e os custos (licença em produção, imagem só amd64) estão em [docs/ARCHITECTURE.md §10](docs/ARCHITECTURE.md#10-por-que-sql-server-e-o-que-isso-custa). |
| Monólito modular, 2 processos | Api (inclui o redirecionador, que precisa responder rápido) e Worker (jobs). Microsserviço não paga o custo aqui. |

O desenho completo e o modelo de dados estão em [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Estrutura

```
src/
  Ofertas.Domain/          regras puras: DealDetector, Post (máquina de estados), PostComposer, HookValidator, TokenBucket
  Ofertas.Application/     casos de uso e portas: ingestão, detecção, rascunho, aprovação, publicação, cliques
  Ofertas.Infrastructure/  EF Core, SQL, migrations, Telegram, Shopee, Claude
  Ofertas.Api/             Minimal APIs, Swagger, redirecionador /r/{code} e painel (Razor Pages)
  Ofertas.Worker/          jobs periódicos e polling dos botões de aprovação
tests/
  Ofertas.UnitTests/         domínio + adaptadores (HTTP stubado, fixtures da Shopee)
  Ofertas.Integration.Tests/ SQL Server real via Testcontainers + API em memória
```

## Rodando

Pré-requisitos: Docker (a imagem do SQL Server é amd64 e pede cerca de 2 GB de RAM; em Apple Silicon roda por emulação). Para rodar os testes, também o .NET 10 SDK.

```bash
cp .env.example .env        # preencha ADMIN_API_KEY, VISITOR_HASH_SALT e MSSQL_SA_PASSWORD
docker compose up --build
# Painel:  http://localhost:8080/painel   (login com ADMIN_API_KEY)
# Swagger: http://localhost:8080/swagger  (header X-Admin-Key)
```

Roteiro rápido sem integrações externas (produto manual + canal WhatsApp):

```bash
K="-H X-Admin-Key:$ADMIN_API_KEY -H Content-Type:application/json"
curl $K -X POST localhost:8080/api/niches   -d '{"slug":"casa","name":"Casa"}'
curl $K -X POST localhost:8080/api/products -d '{"marketplace":"manual","externalId":"air-1","title":"Air Fryer 4L",
  "canonicalUrl":"https://loja/air","source":"manual","manualAffiliateUrl":"https://loja/air?aff=9","nicheId":1}'
curl $K -X POST localhost:8080/api/channels -d '{"platform":"whatsapp_manual","name":"Zap Casa","subIdCode":"wacasa"}'
# ... histórico de preço (POST /api/products/1/prices diariamente, ou importe em price_daily)
curl $K -X POST localhost:8080/api/jobs/detect
curl $K -X POST localhost:8080/api/jobs/draft
curl $K localhost:8080/api/posts?status=pending_approval
curl $K -X POST localhost:8080/api/posts/1/approve
```

### Painel

`http://localhost:8080/painel`: entre com a mesma `ADMIN_API_KEY`. Razor Pages dentro da própria API, sem front-end separado:

- **Aprovação:** posts pendentes com preço atual, mediana de referência, desconto real × alegado e alertas ("loja anuncia desconto bem maior que o real", "preço subiu antes do desconto"). Aprovar, rejeitar com motivo, editar só o gancho. Para o WhatsApp: "Copiar texto" e "Já publiquei no grupo".
- **Histórico:** posts por status, com quem aprovou e por que falhou ou expirou.
- **Detecção:** toda avaliação, inclusive as rejeitadas e o motivo.
- **Métricas:** cliques humanos e cliques por 1.000 membros, por post e por nicho×hora.

O painel não tem regra própria: chama o mesmo `ApprovalService` da API e dos botões do Telegram. Segurança: cookie `HttpOnly` + `SameSite=Strict`, antiforgery em todo POST, bloqueio de 5 min após 5 chaves erradas por IP, `X-Frame-Options: DENY` (botões de aprovar não podem ser embutidos em iframe) e `ReturnUrl` só local. O link do post aparece como texto de propósito: clicar no painel contaria como clique de cliente.

Integrações (todas opcionais e desligadas por padrão, configuradas pelo `.env`):

| Integração | Variáveis | Observação |
|---|---|---|
| Telegram | `TELEGRAM_ENABLED`, `TELEGRAM_BOT_TOKEN`, `TELEGRAM_ADMIN_CHAT_ID`, `TELEGRAM_ADMIN_USER_ID` | O bot precisa ser admin do grupo/canal. A aprovação por botão usa long polling. |
| LLM (Claude) | `LLM_ENABLED`, `ANTHROPIC_API_KEY`, `LLM_MODEL` | Padrão `claude-opus-5-5` com esforço baixo. Para reduzir custo, `claude-haiku-5-5` também serve para frases curtas: decisão sua. Com o LLM desligado, o post sai sem gancho. |
| Shopee | `SHOPEE_ENABLED`, `SHOPEE_APP_ID`, `SHOPEE_SECRET` | Exige conta aprovada. Veja os itens **[VERIFICAR]** abaixo. |

## Testes

```bash
dotnet test          # 77 unitários + 37 de integração (precisa de Docker para o Testcontainers)
```

Os testes de integração percorrem o fluxo inteiro pela API, da detecção ao clique e à métrica, e cobrem: "metade do dobro", histórico insuficiente, regra por nicho, idempotência da detecção, preço que mudou antes da aprovação, aprovação dupla, edição do gancho, 429 com `retry_after`, erro permanente, rate limit por chat, limite editorial, expiração, fluxo manual do WhatsApp, rollup no fuso local, partições e `READPAST` concorrente.

## Limitações conhecidas e o que falta verificar

- **[VERIFICAR] Shopee Affiliate Open API:** o formato de assinatura, os nomes de campo (`productOfferV2`, `priceMin`, `generateShortLink`, `subIds`) e os limites foram escritos a partir da documentação pública e testados só contra fixtures. Sem conta aprovada, os testes validam o nosso lado do contrato, não o da Shopee. A API não expõe estoque nem preço "de" nos campos usados, então o adaptador assume em estoque e `list_price = null`.
- **[VERIFICAR] Termos dos programas:** é preciso confirmar se Shopee e Amazon permitem divulgação em grupos de mensagem e redirecionamento por domínio próprio (`/r/`). Se o redirecionamento for proibido num programa, use o link da rede direto e meça só pelo relatório dela.
- **Amazon:** não implementada. A PA-API exige vendas prévias, e há sinais de migração para uma "Creators API". A porta `IPriceSource` está pronta para receber o adaptador.
- **Histórico próprio tem um limite:** ele só protege a partir do dia em que a coleta começa. Se o rastreamento começar com o preço já inflado, a referência nasce contaminada.
- **O redirecionador é o ponto crítico:** se ele cair, todo link já postado quebra. Em produção ele precisa de domínio estável e monitoramento de uptime.
- **Atribuição:** clique não é venda. Importar o relatório de conversão por sub-ID é o próximo passo natural.
- **Admin único** com chave em header. Multiusuário pediria OIDC.

## Próximos passos

1. Importar conversões da Shopee por sub-ID (comissão por post e por canal).
2. Adaptador Amazon, quando houver acesso.
3. Rate limiting no `/r/{code}` e métricas Prometheus/OpenTelemetry.
4. Persistir as chaves de Data Protection (hoje, reiniciar a Api desloga o painel) e `ForwardedHeaders` atrás de proxy reverso.
