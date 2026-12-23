using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Crown.Domain;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Settings;

namespace Crown.Infrastructure.Mail;

/// <summary>
/// Письма по заявкам без внимания:
/// 1) красный светофор — не ознакомились и не взяли в работу, один раз через N минут после подачи;
/// 2) зелёный, но статус всё ещё Submitted — ещё одно письмо через N минут после ознакомления.
/// </summary>
public sealed class RequestIgnoreMailService
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly AppSettingsService _settings;
    private readonly SmtpSettingsService _smtpSettings;
    private readonly ISmtpMailSender _sender;
    private readonly IConfiguration _configuration;
    private readonly ILogger<RequestIgnoreMailService> _logger;

    public RequestIgnoreMailService(
        AppDbContext db,
        UserManager<ApplicationUser> users,
        AppSettingsService settings,
        SmtpSettingsService smtpSettings,
        ISmtpMailSender sender,
        IConfiguration configuration,
        ILogger<RequestIgnoreMailService> logger)
    {
        _db = db;
        _users = users;
        _settings = settings;
        _smtpSettings = smtpSettings;
        _sender = sender;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var minutes = await _settings.GetRequestIgnoreCheckMinutesAsync(cancellationToken);
        if (minutes <= 0)
        {
            return;
        }

        var smtp = await _smtpSettings.GetRuntimeAsync(cancellationToken);
        if (!smtp.IsConfigured)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var threshold = now.AddMinutes(-minutes);

        // Красный: Submitted, не ознакомлены, письмо ещё не слали, подана ≥ N минут назад.
        var red = await _db.ServiceRequests
            .Where(x => x.Status == ServiceRequestStatus.Submitted
                && !x.Acknowledged
                && x.IgnoreAckMailSentAt == null
                && x.SubmittedAt <= threshold)
            .OrderBy(x => x.SubmittedAt)
            .Take(50)
            .ToListAsync(cancellationToken);

        foreach (var request in red)
        {
            await TrySendAsync(
                smtp,
                request,
                minutes,
                ackMail: true,
                cancellationToken);
        }

        // Зелёный: ознакомились, в работу не взяли, второе письмо ещё не слали.
        var green = await _db.ServiceRequests
            .Where(x => x.Status == ServiceRequestStatus.Submitted
                && x.Acknowledged
                && x.AcknowledgedAt != null
                && x.IgnoreWorkMailSentAt == null
                && x.AcknowledgedAt <= threshold)
            .OrderBy(x => x.AcknowledgedAt)
            .Take(50)
            .ToListAsync(cancellationToken);

        foreach (var request in green)
        {
            await TrySendAsync(
                smtp,
                request,
                minutes,
                ackMail: false,
                cancellationToken);
        }
    }

    private async Task TrySendAsync(
        SmtpRuntimeSettings smtp,
        Domain.Entities.ServiceRequest request,
        int minutes,
        bool ackMail,
        CancellationToken cancellationToken)
    {
        var to = await ResolveRecipientEmailAsync(request.ExecutorUserId, cancellationToken);
        if (to is null)
        {
            // Почты нет — отправку отменяем и не помечаем: если почту заполнят позже, письмо уйдёт.
            return;
        }

        var host = (_configuration["System:PublicHostname"] ?? string.Empty).Trim();
        var link = host.Length == 0
            ? $"/requests/{request.Id}"
            : $"http://{host}/requests/{request.Id}";

        var subject = ackMail
            ? $"Заявка №{request.Id} без внимания"
            : $"Заявка №{request.Id} не взята в работу";
        var body = ackMail
            ? $"Заявка №{request.Id} висит без внимания дольше {minutes} мин.\n"
              + $"Исполнитель: {request.ExecutorName}\n"
              + $"Инициатор: {request.InitiatorName}\n"
              + $"Подана: {request.SubmittedAt:yyyy-MM-dd HH:mm} UTC\n"
              + link
            : $"Заявка №{request.Id} ознакомлена, но не взята в работу дольше {minutes} мин.\n"
              + $"Исполнитель: {request.ExecutorName}\n"
              + $"Инициатор: {request.InitiatorName}\n"
              + $"Ознакомление: {request.AcknowledgedAt:yyyy-MM-dd HH:mm} UTC\n"
              + link;

        try
        {
            await _sender.SendAsync(smtp, to, subject, body, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Не удалось отправить оповещение по заявке {RequestId}.", request.Id);
            return;
        }

        var sentAt = DateTimeOffset.UtcNow;
        if (ackMail)
        {
            request.IgnoreAckMailSentAt = sentAt;
        }
        else
        {
            request.IgnoreWorkMailSentAt = sentAt;
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Письмо идёт подразделению, выбранному у исполнителя.
    /// Если получатель не выбран или у него нет почты — отправка отменяется.
    /// </summary>
    private async Task<string?> ResolveRecipientEmailAsync(
        Guid? executorUserId,
        CancellationToken cancellationToken)
    {
        if (executorUserId is null)
        {
            return null;
        }

        var executor = await _users.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == executorUserId, cancellationToken);
        if (executor?.IgnoreNotifyUserId is null)
        {
            return null;
        }

        var recipient = await _users.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == executor.IgnoreNotifyUserId, cancellationToken);
        if (recipient is null || !recipient.IsActive)
        {
            return null;
        }

        return UserEmail.Normalize(recipient.Email) is { } email && UserEmail.IsValid(email)
            ? email
            : null;
    }
}
