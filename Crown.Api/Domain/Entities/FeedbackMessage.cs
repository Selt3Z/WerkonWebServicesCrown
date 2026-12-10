namespace Crown.Domain.Entities;

/// <summary>Сообщение в переписке по обращению (первое = исходный текст, далее ответы).</summary>
public sealed class FeedbackMessage
{
    public Guid Id { get; set; }

    public Guid FeedbackReportId { get; set; }

    public FeedbackReport? FeedbackReport { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid AuthorUserId { get; set; }

    /// <summary>Снимок ФИО автора на момент отправки.</summary>
    public string AuthorDisplayName { get; set; } = string.Empty;

    /// <summary>Ответ от администратора / поддержки.</summary>
    public bool IsStaff { get; set; }

    public string Body { get; set; } = string.Empty;
}
