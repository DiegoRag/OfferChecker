using Ofertas.Application.Abstractions;
using Ofertas.Domain.Deals;
using Ofertas.Domain.Publishing;
using Ofertas.Infrastructure.Llm;
using Ofertas.Infrastructure.Persistence;

namespace Ofertas.UnitTests.Adapters;

public class MiscTests
{
    [Fact]
    public void Prompt_do_llm_nao_recebe_precos_e_repassa_erros_do_validador()
    {
        var prompt = ClaudeHookClient.BuildUserPrompt(new HookRequest("Fone XYZ 5.3", "Tecnologia", true, ["Gancho não pode citar preço (R$)."]));

        Assert.Contains("Fone XYZ 5.3", prompt);
        Assert.Contains("Gancho não pode citar preço", prompt);
        Assert.DoesNotContain("R$ ", prompt.Replace("(R$)", ""));
    }

    [Theory]
    [InlineData(PostStatus.PendingApproval, "pending_approval")]
    [InlineData(PostStatus.Published, "published")]
    public void Enum_snake_case_ida_e_volta(PostStatus status, string db)
    {
        var c = new SnakeEnumConverter<PostStatus>();
        Assert.Equal(db, c.ConvertToProvider(status));
        Assert.Equal(status, c.ConvertFromProvider(db));
        Assert.Equal("below_threshold", new SnakeEnumConverter<RejectionReason>().ConvertToProvider(RejectionReason.BelowThreshold));
    }

    [Fact]
    public void Dia_local_de_Sao_Paulo_comeca_as_3h_UTC()
    {
        var app = new AppOptions { TimeZone = "America/Sao_Paulo" };

        Assert.Equal(new DateTimeOffset(2026, 12, 12, 3, 0, 0, TimeSpan.Zero), app.StartOfLocalDay(new DateOnly(2026, 12, 12)));
        // 01:30 UTC do dia 13 ainda é dia 12 no Brasil.
        Assert.Equal(new DateOnly(2026, 12, 12), app.LocalDate(new DateTimeOffset(2026, 12, 13, 1, 30, 0, TimeSpan.Zero)));
    }
}
