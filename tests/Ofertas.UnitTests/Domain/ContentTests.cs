using Ofertas.Domain.Content;

namespace Ofertas.UnitTests.Domain;

public class ContentTests
{
    private static readonly PostFacts Facts = new("Fone Bluetooth XYZ 5.3", 14_990, 19_990, 25.01m, 90, true, "https://ex.com/r/abc");

    [Fact]
    public void Composer_inclui_preco_desconto_link_e_aviso()
    {
        var text = PostComposer.Compose("Som bom pra academia.", Facts);

        Assert.StartsWith("Som bom pra academia.", text);
        Assert.Contains("R$ 149,90", text);
        Assert.Contains("25% abaixo do preço mediano de R$ 199,90 nos últimos 90 dias", text);
        Assert.Contains("Menor preço que registramos em 90 dias", text);
        Assert.Contains("https://ex.com/r/abc", text);
        Assert.EndsWith(PostComposer.AffiliateDisclaimer, text);
    }

    [Fact]
    public void Composer_sem_gancho_ainda_tem_aviso()
    {
        var text = PostComposer.Compose("  ", Facts with { LowestIn90Days = false });

        Assert.StartsWith("Fone Bluetooth", text);
        Assert.DoesNotContain("Menor preço", text);
        Assert.Contains(PostComposer.AffiliateDisclaimer, text);
    }

    [Theory]
    [InlineData(0, "R$ 0,00")]
    [InlineData(99, "R$ 0,99")]
    [InlineData(123456, "R$ 1.234,56")]
    [InlineData(100000000, "R$ 1.000.000,00")]
    public void Brl_formata_padrao_brasileiro(long cents, string expected) =>
        Assert.Equal(expected, Brl.FromCents(cents));

    [Fact]
    public void Desconto_arredonda_para_baixo_para_nao_exagerar() =>
        Assert.Equal("19%", Brl.Pct(19.99m));

    [Fact]
    public void Gancho_valido_passa() =>
        Assert.Empty(HookValidator.Validate("Bluetooth 5.3 e bateria que aguenta o dia.", "Fone Bluetooth XYZ 5.3"));

    [Theory]
    [InlineData("Por apenas R$ 99!", "R$")]
    [InlineData("Com 40% off", "percentual")]
    [InlineData("Era 299, agora sai barato", "'299'")]
    [InlineData("Frete grátis pra todo o Brasil", "frete grátis")]
    [InlineData("Corre que é só hoje", "só hoje")]
    [InlineData("Veja em https://x.com", "link")]
    public void Gancho_com_afirmacao_nao_sustentada_e_barrado(string hook, string expectedFragment)
    {
        var errors = HookValidator.Validate(hook, "Fone Bluetooth XYZ 5.3");

        Assert.Contains(errors, e => e.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Gancho_longo_demais_e_barrado() =>
        Assert.NotEmpty(HookValidator.Validate(new string('a', 281), "x"));
}
