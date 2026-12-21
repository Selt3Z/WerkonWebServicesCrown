namespace Crown.Domain.Entities;

/// <summary>Сообщение об ошибке / обращение пользователя.</summary>
public sealed class FeedbackReport
{
    public Guid Id { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Последнее сообщение в треде (для сортировки списков).</summary>
    public DateTimeOffset LastActivityAt { get; set; }

    /// <summary>true = ждём ответа поддержки; false = ответили, ждём пользователя (или закрыто по смыслу).</summary>
    public bool AwaitingStaff { get; set; } = true;

    public Guid UserId { get; set; }

    /// <summary>Снимок ФИО на момент отправки.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Ключ раздела сайдбара (requests, transport, …); null = не указан.</summary>
    public string? SectionKey { get; set; }

    public string? SectionLabel { get; set; }

    /// <summary>Исходный текст обращения (дублирует первое сообщение для поиска/превью).</summary>
    public string Body { get; set; } = string.Empty;

    public List<FeedbackAttachment> Attachments { get; set; } = [];

    public List<FeedbackMessage> Messages { get; set; } = [];

    public List<FeedbackViewer> Viewers { get; set; } = [];
}
