namespace Crown.Domain.Entities;

/// <summary>Пользователь, которому админ открыл чужое обращение.</summary>
public sealed class FeedbackViewer
{
    public Guid Id { get; set; }

    public Guid FeedbackReportId { get; set; }

    public FeedbackReport? FeedbackReport { get; set; }

    public Guid UserId { get; set; }

    /// <summary>Снимок имени на момент выдачи доступа.</summary>
    public string DisplayName { get; set; } = string.Empty;

    public DateTimeOffset GrantedAt { get; set; }

    public Guid GrantedByUserId { get; set; }
}
