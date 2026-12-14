using Ofertas.Domain.Publishing;

namespace Ofertas.UnitTests.Domain;

public class PostTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    private static Post Pending()
    {
        var p = new Post();
        p.SetContent("gancho", "corpo");
        p.SubmitForApproval();
        return p;
    }

    [Fact]
    public void Fluxo_feliz_ate_publicado()
    {
        var p = Pending();
        p.Approve("admin", 14_990, Now);
        p.MarkPublished("123", Now);

        Assert.Equal(PostStatus.Published, p.Status);
        Assert.Equal(14_990, p.PriceAtApprovalCents);
        Assert.Equal("123", p.ExternalMessageId);
    }

    [Fact]
    public void Nao_publica_sem_aprovacao()
    {
        var p = Pending();
        Assert.Throws<InvalidPostTransitionException>(() => p.MarkPublished("1", Now));
    }

    [Fact]
    public void Nao_aprova_duas_vezes()
    {
        var p = Pending();
        p.Approve("admin", 1, Now);
        Assert.Throws<InvalidPostTransitionException>(() => p.Approve("outro", 1, Now));
    }

    [Fact]
    public void Nao_edita_depois_de_aprovado()
    {
        var p = Pending();
        p.Approve("admin", 1, Now);
        Assert.Throws<InvalidPostTransitionException>(() => p.SetContent("x", "y"));
    }

    [Fact]
    public void Rejeitado_nao_volta_para_aprovacao()
    {
        var p = Pending();
        p.Reject("admin", "texto ruim");
        Assert.Throws<InvalidPostTransitionException>(() => p.Approve("admin", 1, Now));
    }
}
