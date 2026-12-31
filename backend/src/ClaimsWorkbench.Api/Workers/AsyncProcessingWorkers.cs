using ClaimsWorkbench.Api.Services;

namespace ClaimsWorkbench.Api.Workers;

public sealed class OutboxDispatchWorker : BackgroundService
{
    private readonly ClaimsRepository _repo;
    private readonly ILogger<OutboxDispatchWorker> _logger;

    public OutboxDispatchWorker(ClaimsRepository repo, ILogger<OutboxDispatchWorker> logger)
    {
        _repo = repo;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1500));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                _repo.ProcessNextOutboxBatch();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error processing outbox dispatch batch.");
            }
        }
    }
}

public sealed class DocumentScanWorker : BackgroundService
{
    private readonly ClaimsRepository _repo;
    private readonly ILogger<DocumentScanWorker> _logger;

    public DocumentScanWorker(ClaimsRepository repo, ILogger<DocumentScanWorker> logger)
    {
        _repo = repo;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(2200));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                _repo.ProcessPendingDocumentScans();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error processing pending document scan batch.");
            }
        }
    }
}
