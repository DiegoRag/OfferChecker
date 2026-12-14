using Ofertas.Domain.Deals;

namespace Ofertas.Domain.Publishing;

public static class Platforms
{
    public const string Telegram = "telegram";
    /// <summary>Sem automação: o sistema gera texto + link, uma pessoa cola no WhatsApp.</summary>
    public const string WhatsAppManual = "whatsapp_manual";
}

public sealed class Channel
{
    public int Id { get; set; }
    public required string Platform { get; set; }
    public required string Name { get; set; }
    public string? ExternalChatId { get; set; }
    /// <summary>Código curto usado como sub-ID da rede, ex.: "tgtech".</summary>
    public required string SubIdCode { get; set; }
    /// <summary>Limite editorial (não técnico) de posts por hora.</summary>
    public int MaxPostsPerHour { get; set; } = 4;
    public bool IsActive { get; set; } = true;
}

public enum PostStatus { Draft, PendingApproval, Approved, Rejected, Published, Failed, Expired }

public sealed class InvalidPostTransitionException(PostStatus from, string action)
    : InvalidOperationException($"Não é possível '{action}' um post em '{from}'.")
{
    public PostStatus From { get; } = from;
}

public sealed class Post
{
    public long Id { get; set; }
    public long DealCandidateId { get; set; }
    public DealCandidate? DealCandidate { get; set; }
    public int ChannelId { get; set; }
    public Channel? Channel { get; set; }
    public PostStatus Status { get; private set; } = PostStatus.Draft;
    /// <summary>Parte livre (LLM ou editada pelo humano). Preço/link/aviso nunca ficam aqui.</summary>
    public string HookText { get; private set; } = "";
    /// <summary>Texto final composto pelo template. É exatamente o que vai para o canal.</summary>
    public string BodyText { get; private set; } = "";
    public string? LlmModel { get; set; }
    public string? PromptVersion { get; set; }
    public long? PriceAtApprovalCents { get; private set; }
    public string? ApprovedBy { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public string? RejectedReason { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public string? ExternalMessageId { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset CreatedAt { get; set; }
    public AffiliateLink? AffiliateLink { get; set; }

    public void SetContent(string hook, string body)
    {
        if (Status is not (PostStatus.Draft or PostStatus.PendingApproval))
            throw new InvalidPostTransitionException(Status, "editar");
        HookText = hook;
        BodyText = body;
    }

    public void SubmitForApproval()
    {
        if (Status != PostStatus.Draft) throw new InvalidPostTransitionException(Status, "enviar para aprovação");
        if (string.IsNullOrWhiteSpace(BodyText)) throw new InvalidOperationException("Post sem conteúdo.");
        Status = PostStatus.PendingApproval;
    }

    public void Approve(string approver, long currentPriceCents, DateTimeOffset now)
    {
        if (Status != PostStatus.PendingApproval) throw new InvalidPostTransitionException(Status, "aprovar");
        ArgumentException.ThrowIfNullOrWhiteSpace(approver);
        Status = PostStatus.Approved;
        ApprovedBy = approver;
        ApprovedAt = now;
        PriceAtApprovalCents = currentPriceCents;
    }

    public void Reject(string by, string? reason)
    {
        if (Status is not (PostStatus.PendingApproval or PostStatus.Draft)) throw new InvalidPostTransitionException(Status, "rejeitar");
        Status = PostStatus.Rejected;
        ApprovedBy = by;
        RejectedReason = reason;
    }

    public void Expire(string reason)
    {
        if (Status is not (PostStatus.Draft or PostStatus.PendingApproval or PostStatus.Approved))
            throw new InvalidPostTransitionException(Status, "expirar");
        Status = PostStatus.Expired;
        LastError = reason;
    }

    public void MarkPublished(string externalMessageId, DateTimeOffset now)
    {
        if (Status != PostStatus.Approved) throw new InvalidPostTransitionException(Status, "publicar");
        Status = PostStatus.Published;
        ExternalMessageId = externalMessageId;
        PublishedAt = now;
        LastError = null;
    }

    public void MarkFailed(string error)
    {
        if (Status != PostStatus.Approved) throw new InvalidPostTransitionException(Status, "marcar falha");
        Status = PostStatus.Failed;
        LastError = error;
    }
}

public sealed class AffiliateLink
{
    public long Id { get; set; }
    public long PostId { get; set; }
    public required string ShortCode { get; set; }
    public required string TargetUrl { get; set; }
    public required string[] SubIds { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class OutboxMessage
{
    public long Id { get; set; }
    public long PostId { get; set; }
    public DateTimeOffset NotBefore { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset? DoneAt { get; set; }
}

public sealed class ChannelSnapshot
{
    public int ChannelId { get; set; }
    public DateTimeOffset CapturedAt { get; set; }
    public int MemberCount { get; set; }
}

public sealed class Click
{
    public long Id { get; set; }
    public long AffiliateLinkId { get; set; }
    public DateTimeOffset ClickedAt { get; set; }
    /// <summary>SHA-256 de ip + user-agent + sal do dia. Nunca o IP cru (LGPD).</summary>
    public string? VisitorHash { get; set; }
    public bool IsProbableBot { get; set; }
}
