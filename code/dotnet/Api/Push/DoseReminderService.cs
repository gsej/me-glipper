namespace Api.Push;

/// <summary>
/// Runs <see cref="DoseReminderJob"/> at startup and then every <see cref="Interval"/>, so a
/// reminder goes out within that long of the user's reminder time. Off when
/// <c>Reminders:Enabled</c> is false (the integration tests run the job directly).
/// </summary>
public class DoseReminderService : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ReminderSettings _settings;
    private readonly ILogger<DoseReminderService> _logger;

    public DoseReminderService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ReminderSettings settings,
        ILogger<DoseReminderService> logger)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _settings = settings;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_settings.Enabled)
            return;

        using var timer = new PeriodicTimer(Interval, _timeProvider);
        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<DoseReminderJob>()
                    .RunOnceAsync(_timeProvider.GetUtcNow().UtcDateTime);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Dose reminder run failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
