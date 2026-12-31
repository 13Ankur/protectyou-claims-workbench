using System.Text;
using ClaimsWorkbench.Api.Contracts;
using ClaimsWorkbench.Api.Infrastructure;
using ClaimsWorkbench.Api.Services;
using ClaimsWorkbench.Domain;
using Xunit;

namespace ClaimsWorkbench.Tests;

public sealed class ClaimsRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AppStorageOptions _options;
    private readonly ClaimsRepository _repo;

    public ClaimsRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cw-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _options = new AppStorageOptions
        {
            DatabasePath = Path.Combine(_tempDir, "test.db"),
            UploadsPath = Path.Combine(_tempDir, "uploads"),
            EnableBackgroundWorkers = false
        };
        var factory = new SqliteConnectionFactory(_options);
        SeedData.Initialize(factory, _options);
        _repo = new ClaimsRepository(factory, _options);
    }

    [Fact]
    public void SeedData_CoversAllSixMarketsAndBothLinesOfBusiness()
    {
        var list = _repo.ListClaims(new ClaimQueryParams(PageSize: 100));
        var markets = list.Items.Select(c => c.Market).Distinct().OrderBy(m => m).ToArray();
        Assert.Equal(["AU", "DE", "FR", "SG", "UK", "US"], markets);
        Assert.Contains(list.Items, c => c.LineOfBusiness == LineOfBusiness.Motor);
        Assert.Contains(list.Items, c => c.LineOfBusiness == LineOfBusiness.Property);
        Assert.True(list.Summary.TotalNetExposureUsdMinor > 0);
    }

    [Fact]
    public void SeedData_EveryStatusHistoryEventFollowsValidStateMachineTransition()
    {
        var list = _repo.ListClaims(new ClaimQueryParams(PageSize: 100));
        foreach (var item in list.Items)
        {
            var detail = _repo.GetClaimDetail(item.Id);
            foreach (var evt in detail.Events.Where(e => e.EventType is "StatusChanged" or "Escalated"))
            {
                Assert.NotNull(evt.MetadataJson);
                using var doc = System.Text.Json.JsonDocument.Parse(evt.MetadataJson!);
                var from = Enum.Parse<ClaimStatus>(doc.RootElement.GetProperty("fromStatus").GetString()!);
                var to = Enum.Parse<ClaimStatus>(doc.RootElement.GetProperty("toStatus").GetString()!);
                var reason = doc.RootElement.TryGetProperty("reason", out var r) ? r.GetString() : null;

                var ex = Record.Exception(() => ClaimStateMachine.ValidateTransition(from, to, reason));
                Assert.True(ex is null, $"Invalid seeded transition on {detail.ClaimNumber}: {from} -> {to} ({ex?.Message})");
            }
        }
    }

    [Fact]
    public void UpdateStatus_EnforcesOptimisticConcurrency()
    {
        var claim = _repo.GetClaimDetail("c-1003");
        var initialVersion = claim.RowVersion;

        var updated = _repo.UpdateStatus("c-1003",
            new UpdateStatusRequest(ClaimStatus.AwaitingDocuments, "Requesting police report", initialVersion, "Priya Nair"),
            initialVersion);
        Assert.Equal(ClaimStatus.AwaitingDocuments, updated.Status);
        Assert.Equal(initialVersion + 1, updated.RowVersion);

        // Stale write using old version must throw ConcurrencyConflictException
        var conflict = Assert.Throws<ConcurrencyConflictException>(() =>
            _repo.UpdateStatus("c-1003",
                new UpdateStatusRequest(ClaimStatus.Approved, "Stale approval", initialVersion, "Oliver Grant"),
                initialVersion));
        Assert.Equal(initialVersion, conflict.ExpectedVersion);
        Assert.Equal(initialVersion + 1, conflict.ActualVersion);
    }

    [Fact]
    public void OutboxWorker_RetriesAndDeadLettersSimulatedFailure_ThenManualRetrySucceeds()
    {
        var queued = _repo.QueueRepairerMessage("c-1001", new CreateRepairerMessageRequest(
            Body: "Please confirm parts availability.",
            Sender: "Priya Nair",
            SimulateFailure: true));
        Assert.Equal(MessageDeliveryStatus.Queued, queued.DeliveryStatus);

        // Force 3 retries by verifying outbox transitions
        for (int attempt = 0; attempt < 3; attempt++)
        {
            _repo.ProcessNextOutboxBatch();
            if (attempt < 2)
                Thread.Sleep(attempt == 0 ? 2100 : 4100);
        }

        var afterFail = _repo.GetClaimDetail("c-1001").Messages.Single(m => m.Id == queued.Id);
        Assert.Equal(MessageDeliveryStatus.Failed, afterFail.DeliveryStatus);
        Assert.Equal(3, afterFail.AttemptCount);

        // Manual retry clears simulateFailure flag and dispatches cleanly
        var retried = _repo.RetryRepairerMessage("c-1001", queued.Id, "Priya Nair");
        Assert.Equal(MessageDeliveryStatus.Queued, retried.DeliveryStatus);

        _repo.ProcessNextOutboxBatch();
        var afterSuccess = _repo.GetClaimDetail("c-1001").Messages.Single(m => m.Id == queued.Id);
        Assert.Equal(MessageDeliveryStatus.Sent, afterSuccess.DeliveryStatus);
    }

    [Fact]
    public async Task UploadDocument_PersistsChecksumAndAsyncScanQuarantinesSuspiciousFile()
    {
        await using var cleanStream = new MemoryStream(Encoding.UTF8.GetBytes("Valid repair invoice PDF mock content"));
        var cleanDoc = await _repo.UploadDocumentAsync("c-1001", "repair_invoice.txt", "text/plain",
            cleanStream, DocumentCategory.Invoice, "Priya Nair", CancellationToken.None);
        Assert.Equal(DocumentScanStatus.PendingScan, cleanDoc.ScanStatus);
        Assert.Equal(64, cleanDoc.Sha256Checksum.Length);

        await using var badStream = new MemoryStream(Encoding.UTF8.GetBytes("Suspicious test payload"));
        var badDoc = await _repo.UploadDocumentAsync("c-1001", "eicar_test_payload.txt", "text/plain",
            badStream, DocumentCategory.Other, "Priya Nair", CancellationToken.None);

        _repo.ProcessPendingDocumentScans();

        var detail = _repo.GetClaimDetail("c-1001");
        Assert.Equal(DocumentScanStatus.Verified, detail.Documents.Single(d => d.Id == cleanDoc.Id).ScanStatus);
        Assert.Equal(DocumentScanStatus.Quarantined, detail.Documents.Single(d => d.Id == badDoc.Id).ScanStatus);

        // Downloading quarantined document must be blocked with 403
        var ex = Assert.Throws<DomainException>(() => _repo.GetDocumentFile("c-1001", badDoc.Id));
        Assert.Equal(403, ex.StatusCode);
    }

    [Fact]
    public void UpdateReserve_WritesAtomicAuditEventAndUpdatesExposure()
    {
        var before = _repo.GetClaimDetail("c-1005");
        var updated = _repo.UpdateReserve("c-1005",
            new UpdateReserveRequest(
                GrossReserveMinor: 1_500_000,
                PaidToDateMinor: 250_000,
                SubrogationRecoveryMinor: 100_000,
                AllowLimitOverride: false,
                Note: "Updated after garage inspection",
                ExpectedVersion: before.RowVersion,
                Actor: "Hannah Weber"),
            before.RowVersion);

        Assert.Equal(1_150_000, updated.Exposure.NetOutstandingExposureMinor);
        Assert.Equal(before.RowVersion + 1, updated.RowVersion);
        Assert.Contains(updated.Events, e => e.EventType == "ReserveUpdated" && e.Summary.Contains("garage inspection"));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }
}
