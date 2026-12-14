using Ofertas.Domain.Metrics;
using Ofertas.Domain.Links;
using Ofertas.Domain.Publishing;

namespace Ofertas.UnitTests.Domain;

public class TokenBucketTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Consome_ate_a_capacidade_e_depois_pede_espera()
    {
        var b = new TokenBucket(capacity: 2, tokensPerSecond: 1, T0);

        Assert.True(b.TryTake(T0, out _));
        Assert.True(b.TryTake(T0, out _));
        Assert.False(b.TryTake(T0, out var wait));
        Assert.Equal(TimeSpan.FromSeconds(1), wait);
        Assert.True(b.TryTake(T0.AddSeconds(1), out _));
    }

    [Fact]
    public void Penalize_respeita_retry_after()
    {
        var b = new TokenBucket(1, 1, T0);
        b.Penalize(T0, TimeSpan.FromSeconds(30));

        Assert.False(b.TryTake(T0.AddSeconds(29), out _));
        Assert.True(b.TryTake(T0.AddSeconds(31), out _));
    }

    [Theory]
    [InlineData("TelegramBot (like TwitterBot)", true)]
    [InlineData("WhatsApp/2.23.20.0 A", true)]
    [InlineData("facebookexternalhit/1.1", true)]
    [InlineData(null, true)]
    [InlineData("Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 Chrome/131 Mobile Safari/537.36", false)]
    public void Classifica_previews_como_bot(string? ua, bool expected) =>
        Assert.Equal(expected, UserAgentClassifier.IsProbableBot(ua));

    [Fact]
    public void SubIds_sanitiza_e_inclui_post()
    {
        Assert.Equal(["tgtech", "p42"], SubIds.For("tg-tech!", 42));
        Assert.Throws<ArgumentException>(() => SubIds.Sanitize("---"));
    }

    [Fact]
    public void ShortCode_tem_tamanho_e_alfabeto_sem_ambiguos()
    {
        var code = ShortCode.New();
        Assert.Equal(8, code.Length);
        Assert.DoesNotContain(code, c => "0O1lI".Contains(c));
    }
}
