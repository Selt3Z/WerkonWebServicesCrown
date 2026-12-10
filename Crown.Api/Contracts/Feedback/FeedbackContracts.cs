namespace Crown.Contracts.Feedback;

public sealed class CreateFeedbackRequest
{
    public string Body { get; set; } = string.Empty;

    public string? SectionKey { get; set; }

    public string? SectionLabel { get; set; }
}

public sealed class CreateFeedbackReplyRequest
{
    public string Body { get; set; } = string.Empty;
}

public sealed class FeedbackListItemResponse
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastActivityAt { get; set; }
    public bool AwaitingStaff { get; set; }
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? SectionKey { get; set; }
    public string? SectionLabel { get; set; }
    public string BodyPreview { get; set; } = string.Empty;
    public int AttachmentCount { get; set; }
    public int MessageCount { get; set; }
    public bool HasStaffReply { get; set; }
}

public sealed class FeedbackDetailResponse
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastActivityAt { get; set; }
    public bool AwaitingStaff { get; set; }
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string? SectionKey { get; set; }
    public string? SectionLabel { get; set; }
    public string Body { get; set; } = string.Empty;
    public List<FeedbackAttachmentResponse> Attachments { get; set; } = [];
    public List<FeedbackMessageResponse> Messages { get; set; } = [];
}

public sealed class FeedbackMessageResponse
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid AuthorUserId { get; set; }
    public string AuthorDisplayName { get; set; } = string.Empty;
    public bool IsStaff { get; set; }
    public string Body { get; set; } = string.Empty;
}

public sealed class FeedbackAttachmentResponse
{
    public Guid Id { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
}
