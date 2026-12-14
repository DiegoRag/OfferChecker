# Riscos e decisões de conformidade

## Scraping de marketplace: fora do MVP

Raspar páginas de marketplace pode violar os termos de uso, quebra a cada mudança
de layout e tende a ser bloqueado (CAPTCHA, bloqueio de IP). O MVP usa só fontes oficiais.

Se um dia entrar:
- projeto separado (`Ofertas.Scraping`) implementando `IPriceSource`, **desligado por padrão**;
- este documento atualizado com a análise dos termos de cada site, feita antes;
- respeito a `robots.txt`, taxa baixa e identificação honesta do cliente;
- nenhum dado pessoal coletado.

## Automação de WhatsApp: fora de escopo

Não há API oficial para postar em grupos. Bibliotecas não oficiais violam os termos e podem
banir o número. O sistema gera o texto e o link rastreado; uma pessoa publica e marca
`POST /api/posts/{id}/mark-published`.

## Termos dos programas de afiliado: [VERIFICAR]

- Divulgação em grupos de mensagem: permitida por cada programa?
- Redirecionamento por domínio próprio (`/r/{code}`): alguns programas restringem encurtar
  ou esconder o destino. Se for proibido, publicar o link da rede direto e medir pelo relatório dela.
- Exibição de preço: alguns programas exigem preço atualizado ou com data. O sistema já
  revalida o preço na aprovação e na publicação e expira posts aprovados há mais de 6 h.

## Publicidade

O aviso de link de afiliado é fixo no template e não pode ser removido na edição,
em linha com o guia do CONAR para publicidade de influenciadores. O desconto exibido é o
**real** (contra o histórico próprio), nunca o "de/por" do anúncio.

## Dados pessoais (LGPD)

O clique guarda só `sha256(sal + dia + ip + user-agent)` e uma marcação de bot.
Não há IP cru nem cookie. O sal diário impede rastrear a mesma pessoa entre dias.

## Segredos

Token do bot, segredo da Shopee e chave da Anthropic vêm de variáveis de ambiente
(`.env` está no `.gitignore`). Os `HttpClient` são registrados sem loggers,
porque o token do Telegram vai na URL.
