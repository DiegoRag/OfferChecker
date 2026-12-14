using Ofertas.Domain.Deals;
using Ofertas.Domain.Pricing;
using static Ofertas.UnitTests.Domain.Series;

namespace Ofertas.UnitTests.Domain;

public class DealDetectorTests
{
    private static readonly DealRuleParameters Rule = new()
    {
        MinDiscountPct = 15m,
        ReferenceWindowDays = 90,
        ExcludeRecentDays = 14,
        MinHistoryDays = 21,
        InflationThresholdPct = 20m,
        InflationPolicy = InflationPolicy.FlagOnly,
    };

    private static DealEvaluation Eval(long current, IEnumerable<DailyPrice> history, DealRuleParameters? rule = null,
        long? list = null, bool inStock = true) =>
        DealDetector.Evaluate(current, list, inStock, history.ToList(), Today, rule ?? Rule);

    [Fact]
    public void Desconto_real_acima_do_minimo_e_aceito()
    {
        var e = Eval(8_000, Flat(10_000, 90));

        Assert.True(e.Accepted);
        Assert.Equal(10_000, e.ReferencePriceCents);
        Assert.Equal(20m, e.RealDiscountPct);
        Assert.True(e.LowestIn90Days);
    }

    [Fact]
    public void Desconto_abaixo_do_minimo_e_rejeitado()
    {
        var e = Eval(9_000, Flat(10_000, 90));

        Assert.False(e.Accepted);
        Assert.Equal(RejectionReason.BelowThreshold, e.RejectionReason);
        Assert.Equal(10m, e.RealDiscountPct);
    }

    [Fact]
    public void Exatamente_no_minimo_e_aceito()
    {
        Assert.True(Eval(8_500, Flat(10_000, 90)).Accepted);
    }

    [Fact]
    public void Metade_do_dobro_e_rejeitado_mesmo_com_desconto_anunciado_de_50_porcento()
    {
        // 76 dias a R$ 100, sobe para R$ 200 nos últimos 14 dias, "promoção" volta para R$ 100 com "de R$ 200".
        var history = Flat(10_000, 90, 15).Concat(Flat(20_000, 14));

        var e = Eval(10_000, history, list: 20_000);

        Assert.False(e.Accepted);
        Assert.Equal(RejectionReason.BelowThreshold, e.RejectionReason);
        Assert.Equal(0m, e.RealDiscountPct);
        Assert.Equal(50m, e.ClaimedDiscountPct);
        Assert.True(e.InflationDetected);
    }

    [Fact]
    public void Sem_exclusao_dos_dias_recentes_a_mediana_de_30_dias_seria_enganada()
    {
        // Documenta POR QUE a exclusão existe: inflação de 16+ dias puxa a mediana de 30 dias para o preço inflado.
        var history = Flat(10_000, 90, 21).Concat(Flat(20_000, 20));

        var e = Eval(10_000, history);

        Assert.Equal(20_000, e.Median30Cents);      // ingênuo: "50% de desconto"
        Assert.Equal(10_000, e.ReferencePriceCents); // nossa referência: 0% de desconto
        Assert.False(e.Accepted);
    }

    [Fact]
    public void Inflacao_com_desconto_real_e_aceita_e_sinalizada_na_politica_FlagOnly()
    {
        // Subiu para 200, mas caiu para 80: é 20% abaixo do preço típico, oferta real.
        var history = Flat(10_000, 90, 15).Concat(Flat(20_000, 14));

        var e = Eval(8_000, history);

        Assert.True(e.Accepted);
        Assert.True(e.InflationDetected);
        Assert.Equal(20m, e.RealDiscountPct);
    }

    [Fact]
    public void Inflacao_e_rejeitada_na_politica_Reject()
    {
        var history = Flat(10_000, 90, 15).Concat(Flat(20_000, 14));

        var e = Eval(8_000, history, Rule with { InflationPolicy = InflationPolicy.Reject });

        Assert.False(e.Accepted);
        Assert.Equal(RejectionReason.Inflated, e.RejectionReason);
    }

    [Fact]
    public void Variacao_pequena_nos_dias_recentes_nao_conta_como_inflacao()
    {
        var history = Flat(10_000, 90, 15).Concat(Flat(11_500, 14)); // +15% < limiar de 20%

        Assert.False(Eval(8_000, history).InflationDetected);
    }

    [Fact]
    public void Produto_novo_sem_historico_suficiente_e_rejeitado()
    {
        // 20 dias de dado na janela de referência, mínimo é 21.
        var e = Eval(5_000, Flat(10_000, 34, 15));

        Assert.False(e.Accepted);
        Assert.Equal(RejectionReason.InsufficientHistory, e.RejectionReason);
        Assert.Equal(20, e.HistoryDaysInWindow);
    }

    [Fact]
    public void Historico_so_nos_dias_recentes_nao_conta_para_a_referencia()
    {
        var e = Eval(5_000, Flat(10_000, 14));

        Assert.Equal(RejectionReason.InsufficientHistory, e.RejectionReason);
        Assert.Null(e.ReferencePriceCents);
    }

    [Fact]
    public void Serie_com_buracos_conta_apenas_dias_com_dado()
    {
        var history = Flat(10_000, 90, 15).Where((_, i) => i % 3 == 0); // 1 a cada 3 dias: 26 pontos

        var e = Eval(8_000, history);

        Assert.Equal(26, e.HistoryDaysInWindow);
        Assert.True(e.Accepted);
    }

    [Fact]
    public void Fora_de_estoque_e_rejeitado_antes_de_tudo()
    {
        var e = Eval(5_000, Flat(10_000, 90), inStock: false);

        Assert.Equal(RejectionReason.OutOfStock, e.RejectionReason);
    }

    [Fact]
    public void Picos_isolados_nao_movem_a_mediana()
    {
        // Mediana é robusta: 3 dias de pico absurdo não mudam a referência (a média mudaria).
        var history = Flat(10_000, 90, 15)
            .Select(p => p.Day.DayNumber % 25 == 0 ? p with { ClosePriceCents = 99_000 } : p);

        Assert.Equal(10_000, Eval(8_000, history).ReferencePriceCents);
    }

    [Fact]
    public void Dados_mais_antigos_que_a_janela_sao_ignorados()
    {
        var history = Flat(50_000, 200, 91).Concat(Flat(10_000, 90, 1));

        var e = Eval(9_000, history);

        Assert.Equal(10_000, e.ReferencePriceCents);
        Assert.False(e.Accepted);
    }

    [Fact]
    public void Preco_de_hoje_na_serie_nao_entra_em_nenhuma_janela()
    {
        var history = Flat(10_000, 90).Append(new DailyPrice(Today, 1));

        var e = Eval(8_000, history);

        Assert.Equal(10_000, e.Min90Cents);
    }

    [Fact]
    public void Desconto_alegado_so_existe_quando_preco_de_lista_e_maior()
    {
        Assert.Null(Eval(8_000, Flat(10_000, 90), list: 8_000).ClaimedDiscountPct);
        Assert.Null(Eval(8_000, Flat(10_000, 90)).ClaimedDiscountPct);
    }

    [Theory]
    [InlineData(0, 90, 14, 21)]
    [InlineData(15, 90, 90, 21)]
    [InlineData(15, 90, 14, 77)]
    [InlineData(15, 3, 1, 1)]
    public void Regra_invalida_lanca_excecao(decimal minPct, int window, int exclude, int minHistory)
    {
        var rule = Rule with { MinDiscountPct = minPct, ReferenceWindowDays = window, ExcludeRecentDays = exclude, MinHistoryDays = minHistory };

        Assert.Throws<ArgumentException>(() => Eval(8_000, Flat(10_000, 90), rule));
    }
}
