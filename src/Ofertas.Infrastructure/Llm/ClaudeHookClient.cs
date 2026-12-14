using System.Text;
using Anthropic;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;
using Ofertas.Application.Abstractions;

namespace Ofertas.Infrastructure.Llm;

/// <summary>
/// Gera só o "gancho" (1-2 frases). Preço, desconto, link e aviso ficam fora do alcance do modelo:
/// ele nem recebe os números, para não ter o que inventar.
/// </summary>
public sealed class ClaudeHookClient(AnthropicClient client, IOptions<LlmOptions> options) : ILlmClient
{
    public const string SystemPrompt = """
        Você escreve a frase de abertura de posts de ofertas para grupos de Telegram no Brasil.
        Regras:
        - 1 ou 2 frases, no máximo 200 caracteres, português do Brasil, tom direto e simpático.
        - Fale do produto e de para quem ele serve. Não fale de preço, desconto, porcentagem, frete, estoque, prazo ou urgência.
        - Não use números que não estejam no nome do produto. Não inclua links, hashtags nem emojis em excesso (no máximo 1).
        - Não prometa nada que você não sabe (qualidade "garantida", "menor preço do Brasil" etc.).
        - Responda apenas com a frase, sem aspas e sem explicações.
        """;

    public async Task<HookResult> GenerateHookAsync(HookRequest request, CancellationToken ct)
    {
        var model = options.Value.Model;
        var response = await client.Beta.Messages.Create(new MessageCreateParams
        {
            Model = model,
            MaxTokens = 2048,
            System = SystemPrompt,
            // Tarefa curta e criativa: esforço baixo basta.
            OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
            // Se um classificador recusar, o próprio servidor tenta o modelo recomendado.
            Betas = ["server-side-fallback-2026-07-01"],
            Fallbacks = new Default(),
            Messages = [new BetaUserMessageParam { Content = BuildUserPrompt(request) }],
        }, ct);

        if (response.StopReason == "refusal")
            throw new InvalidOperationException("LLM recusou gerar o gancho.");

        var text = string.Concat(response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text));
        return new HookResult(text.Trim().Trim('"'), response.Model ?? model);
    }

    public static string BuildUserPrompt(HookRequest r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Produto: {r.ProductTitle}");
        if (r.Niche is not null) sb.AppendLine($"Nicho do grupo: {r.Niche}");
        if (r.PreviousErrors is { Count: > 0 })
        {
            sb.AppendLine("Sua tentativa anterior foi recusada pelo validador por:");
            foreach (var e in r.PreviousErrors) sb.AppendLine($"- {e}");
            sb.AppendLine("Escreva de novo respeitando as regras.");
        }
        return sb.ToString();
    }
}

/// <summary>LLM desligado: post sai só com título, preço, link e aviso.</summary>
public sealed class DisabledLlmClient : ILlmClient
{
    public Task<HookResult> GenerateHookAsync(HookRequest request, CancellationToken ct) => Task.FromResult(new HookResult("", "none"));
}
