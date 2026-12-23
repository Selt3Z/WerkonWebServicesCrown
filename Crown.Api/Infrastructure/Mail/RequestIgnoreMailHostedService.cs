using Crown.Infrastructure.Settings;

namespace Crown.Infrastructure.Mail;

/// <summary>
/// Фоновая проверка заявок без внимания: по таймеру смотрит порог и шлёт письма.
/// Интервал берётся из настроек на каждом круге, без перезапуска API.
/// </summary>
public sealed class RequestIgnoreMailHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RequestIgnoreMailHostedService> _logger;

    public RequestIgnoreMailHostedService(
        IServiceScopeFactory scopeFactory,
        ILogger<RequestIgnoreMailHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = TimeSpan.FromMinutes(AppSettingsDefaults.RequestIgnoreCheckIntervalMinutes);
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var settings = scope.ServiceProvider.GetRequiredService<AppSettingsService>();
                var minutes = await settings.GetRequestIgnoreCheckIntervalMinutesAsync(stoppingToken);
                delay = TimeSpan.FromMinutes(minutes);

                var mail = scope.ServiceProvider.GetRequiredService<RequestIgnoreMailService>();
                await mail.RunAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Проверка заявок без внимания не удалась.");
            }

            await Task.Delay(delay, stoppingToken);
        }
    }
}
