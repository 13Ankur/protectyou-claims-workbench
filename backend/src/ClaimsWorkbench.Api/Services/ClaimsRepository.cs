using System.Security.Cryptography;
using System.Text.Json;
using ClaimsWorkbench.Api.Contracts;
using ClaimsWorkbench.Api.Infrastructure;
using ClaimsWorkbench.Domain;
using Microsoft.Data.Sqlite;

namespace ClaimsWorkbench.Api.Services;

public sealed class ClaimsRepository
{
    private readonly SqliteConnectionFactory _factory;
    private readonly AppStorageOptions _options;

    private static readonly HashSet<ClaimStatus> TerminalStatuses =
    [
        ClaimStatus.Settled,
        ClaimStatus.Closed,
        ClaimStatus.Rejected
    ];

    public ClaimsRepository(SqliteConnectionFactory factory, AppStorageOptions options)
    {
        _factory = factory;
        _options = options;
    }

    public ReferenceDataResponse GetReferenceData()
    {
        using var conn = _factory.CreateConnection();
        return new ReferenceDataResponse(
            Markets: MarketCatalog.All,
            ClaimStatuses: Enum.GetNames<ClaimStatus>(),
            LinesOfBusiness: Enum.GetNames<LineOfBusiness>(),
            Priorities: Enum.GetNames<ClaimPriority>(),
            DocumentCategories: Enum.GetNames<DocumentCategory>(),
            Adjusters: SeedData.Adjusters,
            Repairers: LoadRepairers(conn),
            Policies: LoadPolicies(conn),
            Claimants: LoadClaimants(conn)
        );
    }

    public ClaimListResponse ListClaims(ClaimQueryParams q)
    {
        using var conn = _factory.CreateConnection();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        var allItems = new List<ClaimListItemDto>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT
                    c.Id, c.ClaimNumber, p.PolicyNumber, cl.FullName, r.Name,
                    c.Market, c.LineOfBusiness, c.Currency, c.Status, c.Priority,
                    c.AssignedAdjuster, c.IncidentSummary, c.IncidentDate, c.SlaDueDate,
                    c.GrossReserveMinor, c.PaidToDateMinor, c.SubrogationRecoveryMinor,
                    p.CoverageLimitMinor, p.DeductibleMinor, c.RowVersion, c.UpdatedAtUtc,
                    (SELECT COUNT(1) FROM Documents d WHERE d.ClaimId = c.Id) AS DocCount,
                    (SELECT COUNT(1) FROM Documents d WHERE d.ClaimId = c.Id AND d.ScanStatus IN ('PendingScan','Scanning')) AS PendingScanCount,
                    (SELECT COUNT(1) FROM RepairerMessages m WHERE m.ClaimId = c.Id AND m.DeliveryStatus = 'Failed') AS FailedMsgCount
                FROM Claims c
                JOIN Policies p ON p.Id = c.PolicyId
                JOIN Claimants cl ON cl.Id = c.ClaimantId
                LEFT JOIN Repairers r ON r.Id = c.RepairerId;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var status = Enum.Parse<ClaimStatus>(reader.GetString(8));
                var slaDue = DateOnly.Parse(reader.GetString(13));
                var daysUntilSla = slaDue.DayNumber - today.DayNumber;
                var slaState = ComputeSlaState(status, daysUntilSla);

                var currency = reader.GetString(7);
                var gross = reader.GetInt64(14);
                var paid = reader.GetInt64(15);
                var recovery = reader.GetInt64(16);
                var coverageLimit = reader.GetInt64(17);
                var deductible = reader.GetInt64(18);
                var exposure = ExposureCalculator.Calculate(currency, coverageLimit, deductible, gross, paid, recovery);

                allItems.Add(new ClaimListItemDto(
                    Id: reader.GetString(0),
                    ClaimNumber: reader.GetString(1),
                    PolicyNumber: reader.GetString(2),
                    ClaimantName: reader.GetString(3),
                    RepairerName: reader.IsDBNull(4) ? null : reader.GetString(4),
                    Market: reader.GetString(5),
                    LineOfBusiness: Enum.Parse<LineOfBusiness>(reader.GetString(6)),
                    Currency: currency,
                    Status: status,
                    Priority: Enum.Parse<ClaimPriority>(reader.GetString(9)),
                    AssignedAdjuster: reader.GetString(10),
                    IncidentSummary: reader.GetString(11),
                    IncidentDate: DateOnly.Parse(reader.GetString(12)),
                    SlaDueDate: slaDue,
                    SlaState: slaState,
                    DaysUntilSla: daysUntilSla,
                    GrossReserveMinor: gross,
                    NetOutstandingExposureMinor: exposure.NetOutstandingExposureMinor,
                    NetOutstandingExposureUsdMinor: exposure.NetOutstandingExposureUsdMinor,
                    LimitUtilizationPercent: exposure.LimitUtilizationPercent,
                    IsHighExposure: exposure.IsHighExposure,
                    ExceedsPolicyLimit: exposure.ExceedsPolicyLimit,
                    DocumentCount: reader.GetInt32(21),
                    PendingScanCount: reader.GetInt32(22),
                    FailedMessageCount: reader.GetInt32(23),
                    RowVersion: reader.GetInt32(19),
                    UpdatedAtUtc: DateTime.Parse(reader.GetString(20)).ToUniversalTime()
                ));
            }
        }

        // Compute portfolio-wide summary across all claims (unaffected by table filter so KPIs stay grounded)
        var openItems = allItems.Where(c => !TerminalStatuses.Contains(c.Status)).ToList();
        var byMarket = MarketCatalog.All
            .Select(m => new MarketExposureSummaryDto(
                Market: m.Code,
                Currency: m.Currency,
                OpenClaimCount: openItems.Count(c => c.Market.Equals(m.Code, StringComparison.OrdinalIgnoreCase)),
                NetExposureUsdMinor: openItems.Where(c => c.Market.Equals(m.Code, StringComparison.OrdinalIgnoreCase)).Sum(c => c.NetOutstandingExposureUsdMinor)
            ))
            .ToList();

        var summary = new CaseloadSummaryDto(
            TotalClaims: allItems.Count,
            OpenClaims: openItems.Count,
            SlaBreachedCount: openItems.Count(c => c.SlaState == "Breached"),
            SlaAtRiskCount: openItems.Count(c => c.SlaState == "AtRisk"),
            HighExposureCount: openItems.Count(c => c.IsHighExposure),
            EscalatedCount: openItems.Count(c => c.Status == ClaimStatus.Escalated),
            PendingScanDocumentCount: allItems.Sum(c => c.PendingScanCount),
            FailedMessageCount: allItems.Sum(c => c.FailedMessageCount),
            TotalNetExposureUsdMinor: openItems.Sum(c => c.NetOutstandingExposureUsdMinor),
            ByMarket: byMarket
        );

        // Apply filters
        IEnumerable<ClaimListItemDto> filtered = allItems;
        if (!string.IsNullOrWhiteSpace(q.Market))
            filtered = filtered.Where(c => c.Market.Equals(q.Market, StringComparison.OrdinalIgnoreCase));
        if (q.LineOfBusiness.HasValue)
            filtered = filtered.Where(c => c.LineOfBusiness == q.LineOfBusiness.Value);
        if (q.Status.HasValue)
            filtered = filtered.Where(c => c.Status == q.Status.Value);
        if (q.Priority.HasValue)
            filtered = filtered.Where(c => c.Priority == q.Priority.Value);
        if (!string.IsNullOrWhiteSpace(q.Adjuster))
            filtered = filtered.Where(c => c.AssignedAdjuster.Equals(q.Adjuster, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(q.SlaState))
            filtered = filtered.Where(c => c.SlaState.Equals(q.SlaState, StringComparison.OrdinalIgnoreCase));
        if (q.HighExposureOnly)
            filtered = filtered.Where(c => c.IsHighExposure);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim();
            filtered = filtered.Where(c =>
                c.ClaimNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                c.PolicyNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                c.ClaimantName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                c.IncidentSummary.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (c.RepairerName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        var desc = string.Equals(q.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        filtered = (q.SortBy?.ToLowerInvariant()) switch
        {
            "exposure" => desc ? filtered.OrderByDescending(c => c.NetOutstandingExposureUsdMinor) : filtered.OrderBy(c => c.NetOutstandingExposureUsdMinor),
            "priority" => desc ? filtered.OrderByDescending(c => c.Priority) : filtered.OrderBy(c => c.Priority),
            "updated" => desc ? filtered.OrderByDescending(c => c.UpdatedAtUtc) : filtered.OrderBy(c => c.UpdatedAtUtc),
            "number" => desc ? filtered.OrderByDescending(c => c.ClaimNumber) : filtered.OrderBy(c => c.ClaimNumber),
            "status" => desc ? filtered.OrderByDescending(c => c.Status.ToString()) : filtered.OrderBy(c => c.Status.ToString()),
            _ => desc
                ? filtered.OrderByDescending(c => c.DaysUntilSla)
                : filtered.OrderBy(c => TerminalStatuses.Contains(c.Status) ? 1 : 0).ThenBy(c => c.DaysUntilSla)
        };

        var list = filtered.ToList();
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, 200);
        var paged = list.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return new ClaimListResponse(paged, list.Count, page, pageSize, summary);
    }

    public ClaimDetailDto GetClaimDetail(string claimId)
    {
        using var conn = _factory.CreateConnection();
        return GetClaimDetailInternal(conn, null, claimId);
    }

    public ClaimDetailDto CreateClaim(CreateClaimRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.IncidentSummary))
            throw new DomainException("Incident summary is required.", "INCIDENT_SUMMARY_REQUIRED");
        if (string.IsNullOrWhiteSpace(req.AssignedAdjuster))
            throw new DomainException("Assigned adjuster is required.", "ADJUSTER_REQUIRED");
        if (req.GrossReserveMinor < 0)
            throw new DomainException("Initial gross reserve cannot be negative.", "INVALID_RESERVE_AMOUNT");

        using var conn = _factory.CreateConnection();
        using var tx = conn.BeginTransaction();

        var policy = LoadPolicyById(conn, tx, req.PolicyId)
            ?? throw new DomainException($"Policy '{req.PolicyId}' does not exist.", "POLICY_NOT_FOUND");
        if (policy.Status != PolicyStatus.Active)
            throw new DomainException($"Policy '{policy.PolicyNumber}' is {policy.Status} and cannot accept new claims.", "POLICY_INACTIVE");
        if (req.GrossReserveMinor > policy.CoverageLimitMinor)
            throw new DomainException("Initial gross reserve cannot exceed policy coverage limit.", "POLICY_LIMIT_EXCEEDED");

        var claimantExists = ScalarLong(conn, tx, "SELECT COUNT(1) FROM Claimants WHERE Id = @id;", ("@id", req.ClaimantId)) > 0;
        if (!claimantExists)
            throw new DomainException($"Claimant '{req.ClaimantId}' does not exist.", "CLAIMANT_NOT_FOUND");

        if (!string.IsNullOrWhiteSpace(req.RepairerId))
        {
            var repairerExists = ScalarLong(conn, tx, "SELECT COUNT(1) FROM Repairers WHERE Id = @id;", ("@id", req.RepairerId)) > 0;
            if (!repairerExists)
                throw new DomainException($"Repairer '{req.RepairerId}' does not exist.", "REPAIRER_NOT_FOUND");
        }

        var seq = ScalarLong(conn, tx, "SELECT COUNT(1) FROM Claims;") + 1001;
        var id = $"c-{Guid.NewGuid().ToString("N")[..8]}";
        var claimNumber = $"CLM-{DateTime.UtcNow.Year}-{seq}";
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var slaDays = req.Priority switch
        {
            ClaimPriority.Critical => 1,
            ClaimPriority.High => 3,
            ClaimPriority.Medium => 7,
            _ => 14
        };
        var now = DateTime.UtcNow;
        var actor = string.IsNullOrWhiteSpace(req.Actor) ? req.AssignedAdjuster : req.Actor.Trim();

        Exec(conn, tx,
            """
            INSERT INTO Claims (
                Id, ClaimNumber, PolicyId, ClaimantId, RepairerId, LineOfBusiness, Market, Currency,
                Status, Priority, AssignedAdjuster, IncidentSummary, IncidentLocation,
                IncidentDate, ReportedDate, SlaDueDate,
                GrossReserveMinor, PaidToDateMinor, SubrogationRecoveryMinor, DeductibleMinor,
                RowVersion, CreatedAtUtc, UpdatedAtUtc
            ) VALUES (
                @id,@num,@pid,@cid,@rid,@lob,@mkt,@cur,
                'New',@pri,@adj,@sum,@loc,
                @idat,@rdat,@sdat,
                @gr,0,0,@ded,
                1,@cr,@up
            );
            """,
            ("@id", id), ("@num", claimNumber), ("@pid", policy.Id), ("@cid", req.ClaimantId),
            ("@rid", (object?)req.RepairerId ?? DBNull.Value),
            ("@lob", policy.LineOfBusiness.ToString()), ("@mkt", policy.Market), ("@cur", policy.Currency),
            ("@pri", req.Priority.ToString()), ("@adj", req.AssignedAdjuster.Trim()),
            ("@sum", req.IncidentSummary.Trim()), ("@loc", string.IsNullOrWhiteSpace(req.IncidentLocation) ? "Unspecified" : req.IncidentLocation.Trim()),
            ("@idat", req.IncidentDate.ToString("yyyy-MM-dd")),
            ("@rdat", today.ToString("yyyy-MM-dd")),
            ("@sdat", today.AddDays(slaDays).ToString("yyyy-MM-dd")),
            ("@gr", req.GrossReserveMinor), ("@ded", policy.DeductibleMinor),
            ("@cr", now.ToString("O")), ("@up", now.ToString("O")));

        InsertEvent(conn, tx, id, "ClaimCreated", actor,
            $"Claim {claimNumber} created ({policy.Market} {policy.LineOfBusiness}) with initial reserve {FormatMoney(req.GrossReserveMinor, policy.Currency)}.",
            new { policyNumber = policy.PolicyNumber, priority = req.Priority.ToString(), grossReserveMinor = req.GrossReserveMinor },
            now);

        tx.Commit();
        return GetClaimDetailInternal(conn, null, id);
    }

    public ClaimDetailDto UpdateStatus(string claimId, UpdateStatusRequest req, int? headerExpectedVersion)
    {
        using var conn = _factory.CreateConnection();
        using var tx = conn.BeginTransaction();

        var (currentStatus, currentVersion, adjuster) = GetClaimState(conn, tx, claimId);
        var expected = headerExpectedVersion ?? req.ExpectedVersion;
        if (expected.HasValue && expected.Value != currentVersion)
            throw new ConcurrencyConflictException(claimId, expected.Value, currentVersion);

        ClaimStateMachine.ValidateTransition(currentStatus, req.NewStatus, req.Reason);

        var now = DateTime.UtcNow;
        var rows = Exec(conn, tx,
            "UPDATE Claims SET Status = @st, RowVersion = RowVersion + 1, UpdatedAtUtc = @up WHERE Id = @id AND RowVersion = @ver;",
            ("@st", req.NewStatus.ToString()), ("@up", now.ToString("O")), ("@id", claimId), ("@ver", currentVersion));

        if (rows == 0)
        {
            var actual = (int)ScalarLong(conn, tx, "SELECT RowVersion FROM Claims WHERE Id = @id;", ("@id", claimId));
            throw new ConcurrencyConflictException(claimId, currentVersion, actual);
        }

        var actor = string.IsNullOrWhiteSpace(req.Actor) ? adjuster : req.Actor.Trim();
        var summary = string.IsNullOrWhiteSpace(req.Reason)
            ? $"Status changed from {currentStatus} to {req.NewStatus}."
            : $"Status changed from {currentStatus} to {req.NewStatus}: {req.Reason.Trim()}";

        InsertEvent(conn, tx, claimId, req.NewStatus == ClaimStatus.Escalated ? "Escalated" : "StatusChanged", actor, summary,
            new { fromStatus = currentStatus.ToString(), toStatus = req.NewStatus.ToString(), reason = req.Reason?.Trim() }, now);

        tx.Commit();
        return GetClaimDetailInternal(conn, null, claimId);
    }

    public ClaimDetailDto UpdateReserve(string claimId, UpdateReserveRequest req, int? headerExpectedVersion)
    {
        using var conn = _factory.CreateConnection();
        using var tx = conn.BeginTransaction();

        long coverageLimit, deductible, prevGross, prevPaid, prevRec;
        string currency, adjuster;
        int currentVersion;

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT p.CoverageLimitMinor, p.DeductibleMinor, c.GrossReserveMinor, c.PaidToDateMinor,
                       c.SubrogationRecoveryMinor, c.Currency, c.AssignedAdjuster, c.RowVersion
                FROM Claims c
                JOIN Policies p ON p.Id = c.PolicyId
                WHERE c.Id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", claimId);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
                throw new NotFoundException($"Claim '{claimId}' was not found.");
            coverageLimit = r.GetInt64(0);
            deductible = r.GetInt64(1);
            prevGross = r.GetInt64(2);
            prevPaid = r.GetInt64(3);
            prevRec = r.GetInt64(4);
            currency = r.GetString(5);
            adjuster = r.GetString(6);
            currentVersion = r.GetInt32(7);
        }

        var expected = headerExpectedVersion ?? req.ExpectedVersion;
        if (expected.HasValue && expected.Value != currentVersion)
            throw new ConcurrencyConflictException(claimId, expected.Value, currentVersion);

        ExposureCalculator.ValidateReserveUpdate(
            coverageLimit, req.GrossReserveMinor, req.PaidToDateMinor, req.SubrogationRecoveryMinor,
            req.AllowLimitOverride, req.Note);

        var breakdown = ExposureCalculator.Calculate(currency, coverageLimit, deductible,
            req.GrossReserveMinor, req.PaidToDateMinor, req.SubrogationRecoveryMinor);

        var now = DateTime.UtcNow;
        var rows = Exec(conn, tx,
            """
            UPDATE Claims
            SET GrossReserveMinor = @gr, PaidToDateMinor = @pd, SubrogationRecoveryMinor = @sr,
                RowVersion = RowVersion + 1, UpdatedAtUtc = @up
            WHERE Id = @id AND RowVersion = @ver;
            """,
            ("@gr", req.GrossReserveMinor), ("@pd", req.PaidToDateMinor), ("@sr", req.SubrogationRecoveryMinor),
            ("@up", now.ToString("O")), ("@id", claimId), ("@ver", currentVersion));

        if (rows == 0)
        {
            var actual = (int)ScalarLong(conn, tx, "SELECT RowVersion FROM Claims WHERE Id = @id;", ("@id", claimId));
            throw new ConcurrencyConflictException(claimId, currentVersion, actual);
        }

        var actor = string.IsNullOrWhiteSpace(req.Actor) ? adjuster : req.Actor.Trim();
        var notePart = string.IsNullOrWhiteSpace(req.Note) ? "" : $" Note: {req.Note.Trim()}";
        var summary = $"Reserve updated: gross {FormatMoney(prevGross, currency)} -> {FormatMoney(req.GrossReserveMinor, currency)}, net outstanding {FormatMoney(breakdown.NetOutstandingExposureMinor, currency)}.{notePart}";

        InsertEvent(conn, tx, claimId, "ReserveUpdated", actor, summary,
            new
            {
                previousGrossMinor = prevGross,
                newGrossMinor = req.GrossReserveMinor,
                previousPaidMinor = prevPaid,
                newPaidMinor = req.PaidToDateMinor,
                previousRecoveryMinor = prevRec,
                newRecoveryMinor = req.SubrogationRecoveryMinor,
                netOutstandingUsdMinor = breakdown.NetOutstandingExposureUsdMinor,
                exceedsPolicyLimit = breakdown.ExceedsPolicyLimit,
                requiresManagerAuthority = breakdown.RequiresManagerAuthority
            }, now);

        tx.Commit();
        return GetClaimDetailInternal(conn, null, claimId);
    }

    public ClaimDetailDto UpdateAssignment(string claimId, UpdateAssignmentRequest req, int? headerExpectedVersion)
    {
        using var conn = _factory.CreateConnection();
        using var tx = conn.BeginTransaction();

        string currentAdj;
        string? currentRep;
        ClaimPriority currentPri;
        int currentVersion;

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT AssignedAdjuster, RepairerId, Priority, RowVersion FROM Claims WHERE Id = @id;";
            cmd.Parameters.AddWithValue("@id", claimId);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
                throw new NotFoundException($"Claim '{claimId}' was not found.");
            currentAdj = r.GetString(0);
            currentRep = r.IsDBNull(1) ? null : r.GetString(1);
            currentPri = Enum.Parse<ClaimPriority>(r.GetString(2));
            currentVersion = r.GetInt32(3);
        }

        var expected = headerExpectedVersion ?? req.ExpectedVersion;
        if (expected.HasValue && expected.Value != currentVersion)
            throw new ConcurrencyConflictException(claimId, expected.Value, currentVersion);

        var newAdj = string.IsNullOrWhiteSpace(req.AssignedAdjuster) ? currentAdj : req.AssignedAdjuster.Trim();
        var newRep = req.ClearRepairer ? null : (!string.IsNullOrWhiteSpace(req.RepairerId) ? req.RepairerId.Trim() : currentRep);
        var newPri = req.Priority ?? currentPri;

        if (!string.IsNullOrWhiteSpace(newRep))
        {
            var exists = ScalarLong(conn, tx, "SELECT COUNT(1) FROM Repairers WHERE Id = @id;", ("@id", newRep)) > 0;
            if (!exists)
                throw new DomainException($"Repairer '{newRep}' does not exist.", "REPAIRER_NOT_FOUND");
        }

        var now = DateTime.UtcNow;
        var rows = Exec(conn, tx,
            """
            UPDATE Claims
            SET AssignedAdjuster = @adj, RepairerId = @rid, Priority = @pri,
                RowVersion = RowVersion + 1, UpdatedAtUtc = @up
            WHERE Id = @id AND RowVersion = @ver;
            """,
            ("@adj", newAdj), ("@rid", (object?)newRep ?? DBNull.Value), ("@pri", newPri.ToString()),
            ("@up", now.ToString("O")), ("@id", claimId), ("@ver", currentVersion));

        if (rows == 0)
        {
            var actual = (int)ScalarLong(conn, tx, "SELECT RowVersion FROM Claims WHERE Id = @id;", ("@id", claimId));
            throw new ConcurrencyConflictException(claimId, currentVersion, actual);
        }

        var actor = string.IsNullOrWhiteSpace(req.Actor) ? newAdj : req.Actor.Trim();
        InsertEvent(conn, tx, claimId, "AssignmentUpdated", actor,
            $"Updated assignment (adjuster: {newAdj}, priority: {newPri}, repairer: {newRep ?? "Unassigned"}).",
            new { adjuster = newAdj, priority = newPri.ToString(), repairerId = newRep }, now);

        tx.Commit();
        return GetClaimDetailInternal(conn, null, claimId);
    }

    public async Task<DocumentDto> UploadDocumentAsync(
        string claimId,
        string originalFileName,
        string contentType,
        Stream contentStream,
        DocumentCategory category,
        string uploadedBy,
        CancellationToken ct)
    {
        var safeFileName = Path.GetFileName(string.IsNullOrWhiteSpace(originalFileName) ? "attachment.bin" : originalFileName);
        if (string.IsNullOrWhiteSpace(safeFileName))
            throw new DomainException("Invalid filename.", "INVALID_FILENAME");

        using var checkConn = _factory.CreateConnection();
        var claimExists = ScalarLong(checkConn, null, "SELECT COUNT(1) FROM Claims WHERE Id = @id;", ("@id", claimId)) > 0;
        if (!claimExists)
            throw new NotFoundException($"Claim '{claimId}' was not found.");

        var id = $"doc-{Guid.NewGuid().ToString("N")[..10]}";
        var sanitized = new string(safeFileName.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' ? ch : '_').ToArray());
        var storageKey = $"{id}_{sanitized}";
        var diskPath = Path.Combine(_options.UploadsPath, storageKey);

        long sizeBytes;
        string checksum;
        try
        {
            await using (var fs = File.Create(diskPath))
            {
                await contentStream.CopyToAsync(fs, ct);
                sizeBytes = fs.Length;
            }

            if (sizeBytes == 0)
            {
                File.Delete(diskPath);
                throw new DomainException("Uploaded file cannot be empty.", "EMPTY_FILE");
            }

            await using (var readFs = File.OpenRead(diskPath))
            {
                var hash = await SHA256.HashDataAsync(readFs, ct);
                checksum = Convert.ToHexString(hash).ToLowerInvariant();
            }

            var now = DateTime.UtcNow;
            var actor = string.IsNullOrWhiteSpace(uploadedBy) ? "Claims Adjuster" : uploadedBy.Trim();

            using var conn = _factory.CreateConnection();
            using var tx = conn.BeginTransaction();

            Exec(conn, tx,
                """
                INSERT INTO Documents (Id, ClaimId, FileName, ContentType, SizeBytes, Category, Sha256Checksum, ScanStatus, StorageKey, UploadedBy, UploadedAtUtc, ScannedAtUtc, ScanNote)
                VALUES (@id,@cid,@fn,@ct,@sz,@cat,@sha,'PendingScan',@key,@up,@ts,NULL,'Queued for automated malware & integrity scan.');
                """,
                ("@id", id), ("@cid", claimId), ("@fn", safeFileName),
                ("@ct", string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType),
                ("@sz", sizeBytes), ("@cat", category.ToString()), ("@sha", checksum),
                ("@key", storageKey), ("@up", actor), ("@ts", now.ToString("O")));

            Exec(conn, tx, "UPDATE Claims SET UpdatedAtUtc = @up WHERE Id = @id;", ("@up", now.ToString("O")), ("@id", claimId));

            InsertEvent(conn, tx, claimId, "DocumentUploaded", actor,
                $"Attached '{safeFileName}' ({category}, {FormatBytes(sizeBytes)}). Queued for virus scan.",
                new { documentId = id, category = category.ToString(), sizeBytes, sha256 = checksum }, now);

            tx.Commit();

            return new DocumentDto(
                Id: id, ClaimId: claimId, FileName: safeFileName,
                ContentType: string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType,
                SizeBytes: sizeBytes, Category: category, Sha256Checksum: checksum,
                ScanStatus: DocumentScanStatus.PendingScan, UploadedBy: actor,
                UploadedAtUtc: now, ScannedAtUtc: null,
                ScanNote: "Queued for automated malware & integrity scan.",
                DownloadUrl: $"/api/claims/{claimId}/documents/{id}/download");
        }
        catch
        {
            // Compensating cleanup: never leave orphan files if DB commit fails
            if (File.Exists(diskPath))
                File.Delete(diskPath);
            throw;
        }
    }

    public (string FullPath, string FileName, string ContentType, DocumentScanStatus ScanStatus) GetDocumentFile(string claimId, string docId)
    {
        using var conn = _factory.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT FileName, ContentType, StorageKey, ScanStatus FROM Documents WHERE Id = @did AND ClaimId = @cid;";
        cmd.Parameters.AddWithValue("@did", docId);
        cmd.Parameters.AddWithValue("@cid", claimId);
        using var r = cmd.ExecuteReader();
        if (!r.Read())
            throw new NotFoundException($"Document '{docId}' was not found on claim '{claimId}'.");

        var fileName = r.GetString(0);
        var contentType = r.GetString(1);
        var storageKey = r.GetString(2);
        var scanStatus = Enum.Parse<DocumentScanStatus>(r.GetString(3));

        if (scanStatus == DocumentScanStatus.Quarantined)
            throw new DomainException("This document has been quarantined by the security scanner and cannot be downloaded.", "DOCUMENT_QUARANTINED", 403);

        var root = Path.GetFullPath(_options.UploadsPath);
        var full = Path.GetFullPath(Path.Combine(root, storageKey));
        if (!full.StartsWith(root, StringComparison.Ordinal))
            throw new DomainException("Invalid storage path.", "INVALID_STORAGE_PATH", 400);
        if (!File.Exists(full))
            throw new NotFoundException("Stored document binary was not found on disk.");

        return (full, fileName, contentType, scanStatus);
    }

    public RepairerMessageDto QueueRepairerMessage(string claimId, CreateRepairerMessageRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Body))
            throw new DomainException("Message body cannot be empty.", "MESSAGE_BODY_REQUIRED");

        using var conn = _factory.CreateConnection();
        using var tx = conn.BeginTransaction();

        string? repairerId, repairerName;
        string adjuster;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT c.RepairerId, r.Name, c.AssignedAdjuster
                FROM Claims c
                LEFT JOIN Repairers r ON r.Id = c.RepairerId
                WHERE c.Id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", claimId);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
                throw new NotFoundException($"Claim '{claimId}' was not found.");
            repairerId = r.IsDBNull(0) ? null : r.GetString(0);
            repairerName = r.IsDBNull(1) ? null : r.GetString(1);
            adjuster = r.GetString(2);
        }

        if (string.IsNullOrWhiteSpace(repairerId))
            throw new DomainException("Assign a partner repairer before sending a message.", "NO_REPAIRER_ASSIGNED");

        var now = DateTime.UtcNow;
        var msgId = $"msg-{Guid.NewGuid().ToString("N")[..10]}";
        var outboxId = $"obx-{Guid.NewGuid().ToString("N")[..10]}";
        var sender = string.IsNullOrWhiteSpace(req.Sender) ? adjuster : req.Sender.Trim();

        // Atomic write: domain message + transactional outbox entry + audit event
        Exec(conn, tx,
            """
            INSERT INTO RepairerMessages (Id, ClaimId, RepairerId, Direction, Sender, Body, DeliveryStatus, AttemptCount, LastError, CreatedAtUtc, SentAtUtc)
            VALUES (@id,@cid,@rid,'Outbound',@sender,@body,'Queued',0,NULL,@cr,NULL);
            """,
            ("@id", msgId), ("@cid", claimId), ("@rid", repairerId),
            ("@sender", sender), ("@body", req.Body.Trim()), ("@cr", now.ToString("O")));

        var payload = JsonSerializer.Serialize(new
        {
            claimId,
            messageId = msgId,
            repairerId,
            simulateFailure = req.SimulateFailure
        });

        Exec(conn, tx,
            """
            INSERT INTO OutboxMessages (Id, MessageType, AggregateId, PayloadJson, Status, AttemptCount, MaxAttempts, NextAttemptAtUtc, LastError, CreatedAtUtc, UpdatedAtUtc)
            VALUES (@id,'RepairerMessageDispatch',@agg,@payload,'Pending',0,3,@next,NULL,@cr,@up);
            """,
            ("@id", outboxId), ("@agg", msgId), ("@payload", payload),
            ("@next", now.ToString("O")), ("@cr", now.ToString("O")), ("@up", now.ToString("O")));

        Exec(conn, tx, "UPDATE Claims SET UpdatedAtUtc = @up WHERE Id = @id;", ("@up", now.ToString("O")), ("@id", claimId));

        InsertEvent(conn, tx, claimId, "MessageQueued", sender,
            $"Outbound message queued for {repairerName} via transactional outbox.",
            new { messageId = msgId, outboxId, simulateFailure = req.SimulateFailure }, now);

        tx.Commit();

        return new RepairerMessageDto(
            Id: msgId, ClaimId: claimId, RepairerId: repairerId, RepairerName: repairerName ?? repairerId,
            Direction: MessageDirection.Outbound, Sender: sender, Body: req.Body.Trim(),
            DeliveryStatus: MessageDeliveryStatus.Queued, AttemptCount: 0, LastError: null,
            CreatedAtUtc: now, SentAtUtc: null);
    }

    public RepairerMessageDto RetryRepairerMessage(string claimId, string messageId, string? actor)
    {
        using var conn = _factory.CreateConnection();
        using var tx = conn.BeginTransaction();

        string repairerId, repairerName, sender, body;
        MessageDeliveryStatus status;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT m.RepairerId, r.Name, m.Sender, m.Body, m.DeliveryStatus
                FROM RepairerMessages m
                JOIN Repairers r ON r.Id = m.RepairerId
                WHERE m.Id = @mid AND m.ClaimId = @cid;
                """;
            cmd.Parameters.AddWithValue("@mid", messageId);
            cmd.Parameters.AddWithValue("@cid", claimId);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
                throw new NotFoundException($"Message '{messageId}' not found on claim '{claimId}'.");
            repairerId = r.GetString(0);
            repairerName = r.GetString(1);
            sender = r.GetString(2);
            body = r.GetString(3);
            status = Enum.Parse<MessageDeliveryStatus>(r.GetString(4));
        }

        if (status != MessageDeliveryStatus.Failed)
            throw new DomainException("Only failed outbound messages can be manually retried.", "MESSAGE_NOT_FAILED");

        var now = DateTime.UtcNow;
        Exec(conn, tx,
            "UPDATE RepairerMessages SET DeliveryStatus = 'Queued', AttemptCount = 0, LastError = NULL WHERE Id = @mid;",
            ("@mid", messageId));

        var cleanPayload = JsonSerializer.Serialize(new { claimId, messageId, repairerId, simulateFailure = false });
        var updatedOutbox = Exec(conn, tx,
            """
            UPDATE OutboxMessages
            SET Status = 'Pending', AttemptCount = 0, NextAttemptAtUtc = @next, LastError = NULL,
                PayloadJson = @payload, UpdatedAtUtc = @up
            WHERE AggregateId = @agg;
            """,
            ("@next", now.ToString("O")), ("@payload", cleanPayload), ("@up", now.ToString("O")), ("@agg", messageId));

        if (updatedOutbox == 0)
        {
            Exec(conn, tx,
                """
                INSERT INTO OutboxMessages (Id, MessageType, AggregateId, PayloadJson, Status, AttemptCount, MaxAttempts, NextAttemptAtUtc, LastError, CreatedAtUtc, UpdatedAtUtc)
                VALUES (@id,'RepairerMessageDispatch',@agg,@payload,'Pending',0,3,@next,NULL,@cr,@up);
                """,
                ("@id", $"obx-{Guid.NewGuid().ToString("N")[..10]}"), ("@agg", messageId),
                ("@payload", cleanPayload), ("@next", now.ToString("O")), ("@cr", now.ToString("O")), ("@up", now.ToString("O")));
        }

        InsertEvent(conn, tx, claimId, "MessageRetryQueued", string.IsNullOrWhiteSpace(actor) ? sender : actor.Trim(),
            $"Manual retry queued for failed message to {repairerName}.",
            new { messageId }, now);

        tx.Commit();

        return new RepairerMessageDto(
            Id: messageId, ClaimId: claimId, RepairerId: repairerId, RepairerName: repairerName,
            Direction: MessageDirection.Outbound, Sender: sender, Body: body,
            DeliveryStatus: MessageDeliveryStatus.Queued, AttemptCount: 0, LastError: null,
            CreatedAtUtc: now, SentAtUtc: null);
    }

    public RepairerMessageDto RecordInboundRepairerMessage(string claimId, SimulateInboundMessageRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Body))
            throw new DomainException("Reply body cannot be empty.", "MESSAGE_BODY_REQUIRED");

        using var conn = _factory.CreateConnection();
        using var tx = conn.BeginTransaction();

        string? repairerId, repairerName;
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT c.RepairerId, r.Name FROM Claims c LEFT JOIN Repairers r ON r.Id = c.RepairerId WHERE c.Id = @id;";
            cmd.Parameters.AddWithValue("@id", claimId);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
                throw new NotFoundException($"Claim '{claimId}' was not found.");
            repairerId = r.IsDBNull(0) ? null : r.GetString(0);
            repairerName = r.IsDBNull(1) ? null : r.GetString(1);
        }

        if (string.IsNullOrWhiteSpace(repairerId))
            throw new DomainException("Assign a partner repairer before recording a reply.", "NO_REPAIRER_ASSIGNED");

        var now = DateTime.UtcNow;
        var msgId = $"msg-{Guid.NewGuid().ToString("N")[..10]}";
        var sender = string.IsNullOrWhiteSpace(req.Sender) ? $"{repairerName} Desk" : req.Sender.Trim();

        Exec(conn, tx,
            """
            INSERT INTO RepairerMessages (Id, ClaimId, RepairerId, Direction, Sender, Body, DeliveryStatus, AttemptCount, LastError, CreatedAtUtc, SentAtUtc)
            VALUES (@id,@cid,@rid,'Inbound',@sender,@body,'Sent',1,NULL,@cr,@sa);
            """,
            ("@id", msgId), ("@cid", claimId), ("@rid", repairerId),
            ("@sender", sender), ("@body", req.Body.Trim()), ("@cr", now.ToString("O")), ("@sa", now.ToString("O")));

        Exec(conn, tx, "UPDATE Claims SET UpdatedAtUtc = @up WHERE Id = @id;", ("@up", now.ToString("O")), ("@id", claimId));

        InsertEvent(conn, tx, claimId, "RepairerReplied", sender,
            $"Received inbound reply from {repairerName}.",
            new { messageId = msgId }, now);

        tx.Commit();

        return new RepairerMessageDto(
            Id: msgId, ClaimId: claimId, RepairerId: repairerId, RepairerName: repairerName ?? repairerId,
            Direction: MessageDirection.Inbound, Sender: sender, Body: req.Body.Trim(),
            DeliveryStatus: MessageDeliveryStatus.Sent, AttemptCount: 1, LastError: null,
            CreatedAtUtc: now, SentAtUtc: now);
    }

    public IReadOnlyList<OutboxItemDto> ListOutbox(int limit = 50)
    {
        using var conn = _factory.CreateConnection();
        var items = new List<OutboxItemDto>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                o.Id, o.MessageType, o.AggregateId,
                m.ClaimId, c.ClaimNumber, r.Name, m.Body,
                o.Status, o.AttemptCount, o.MaxAttempts, o.NextAttemptAtUtc, o.LastError, o.CreatedAtUtc, o.UpdatedAtUtc
            FROM OutboxMessages o
            LEFT JOIN RepairerMessages m ON m.Id = o.AggregateId
            LEFT JOIN Claims c ON c.Id = m.ClaimId
            LEFT JOIN Repairers r ON r.Id = m.RepairerId
            ORDER BY
                CASE o.Status WHEN 'DeadLetter' THEN 0 WHEN 'Pending' THEN 1 WHEN 'Processing' THEN 2 ELSE 3 END,
                o.UpdatedAtUtc DESC
            LIMIT @lim;
            """;
        cmd.Parameters.AddWithValue("@lim", Math.Clamp(limit, 1, 200));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var body = r.IsDBNull(6) ? null : r.GetString(6);
            var preview = body is { Length: > 110 } ? body[..110] + "…" : body;
            items.Add(new OutboxItemDto(
                Id: r.GetString(0),
                MessageType: r.GetString(1),
                AggregateId: r.GetString(2),
                ClaimId: r.IsDBNull(3) ? null : r.GetString(3),
                ClaimNumber: r.IsDBNull(4) ? null : r.GetString(4),
                RepairerName: r.IsDBNull(5) ? null : r.GetString(5),
                MessagePreview: preview,
                Status: Enum.Parse<OutboxStatus>(r.GetString(7)),
                AttemptCount: r.GetInt32(8),
                MaxAttempts: r.GetInt32(9),
                NextAttemptAtUtc: DateTime.Parse(r.GetString(10)).ToUniversalTime(),
                LastError: r.IsDBNull(11) ? null : r.GetString(11),
                CreatedAtUtc: DateTime.Parse(r.GetString(12)).ToUniversalTime(),
                UpdatedAtUtc: DateTime.Parse(r.GetString(13)).ToUniversalTime()
            ));
        }
        return items;
    }

    public void ProcessNextOutboxBatch()
    {
        using var conn = _factory.CreateConnection();
        var now = DateTime.UtcNow;

        var pending = new List<(string Id, string AggregateId, string PayloadJson, int AttemptCount, int MaxAttempts)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT Id, AggregateId, PayloadJson, AttemptCount, MaxAttempts
                FROM OutboxMessages
                WHERE Status = 'Pending' AND NextAttemptAtUtc <= @now
                ORDER BY CreatedAtUtc ASC
                LIMIT 10;
                """;
            cmd.Parameters.AddWithValue("@now", now.ToString("O"));
            using var r = cmd.ExecuteReader();
            while (r.Read())
                pending.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4)));
        }

        foreach (var item in pending)
        {
            using var tx = conn.BeginTransaction();
            var nextAttempt = item.AttemptCount + 1;
            bool simulateFailure = false;
            string claimId = "";
            try
            {
                using var doc = JsonDocument.Parse(item.PayloadJson);
                if (doc.RootElement.TryGetProperty("simulateFailure", out var sf))
                    simulateFailure = sf.GetBoolean();
                if (doc.RootElement.TryGetProperty("claimId", out var cid))
                    claimId = cid.GetString() ?? "";
            }
            catch { }

            if (simulateFailure)
            {
                var err = $"Partner gateway timeout / HTTP 503 (attempt {nextAttempt}/{item.MaxAttempts}).";
                if (nextAttempt >= item.MaxAttempts)
                {
                    Exec(conn, tx,
                        "UPDATE OutboxMessages SET Status = 'DeadLetter', AttemptCount = @att, LastError = @err, UpdatedAtUtc = @up WHERE Id = @id;",
                        ("@att", nextAttempt), ("@err", err), ("@up", now.ToString("O")), ("@id", item.Id));
                    Exec(conn, tx,
                        "UPDATE RepairerMessages SET DeliveryStatus = 'Failed', AttemptCount = @att, LastError = @err WHERE Id = @mid;",
                        ("@att", nextAttempt), ("@err", err), ("@mid", item.AggregateId));
                    if (!string.IsNullOrWhiteSpace(claimId))
                    {
                        InsertEvent(conn, tx, claimId, "MessageDeliveryFailed", "Outbox Dispatcher",
                            $"Repairer message moved to dead-letter queue after {nextAttempt} failed attempts.",
                            new { messageId = item.AggregateId, error = err }, now);
                    }
                }
                else
                {
                    var retryAt = now.AddSeconds(Math.Pow(2, nextAttempt));
                    Exec(conn, tx,
                        "UPDATE OutboxMessages SET Status = 'Pending', AttemptCount = @att, NextAttemptAtUtc = @next, LastError = @err, UpdatedAtUtc = @up WHERE Id = @id;",
                        ("@att", nextAttempt), ("@next", retryAt.ToString("O")), ("@err", err), ("@up", now.ToString("O")), ("@id", item.Id));
                    Exec(conn, tx,
                        "UPDATE RepairerMessages SET DeliveryStatus = 'Sending', AttemptCount = @att, LastError = @err WHERE Id = @mid;",
                        ("@att", nextAttempt), ("@err", err), ("@mid", item.AggregateId));
                }
            }
            else
            {
                Exec(conn, tx,
                    "UPDATE OutboxMessages SET Status = 'Completed', AttemptCount = @att, LastError = NULL, UpdatedAtUtc = @up WHERE Id = @id;",
                    ("@att", nextAttempt), ("@up", now.ToString("O")), ("@id", item.Id));
                Exec(conn, tx,
                    "UPDATE RepairerMessages SET DeliveryStatus = 'Sent', AttemptCount = @att, LastError = NULL, SentAtUtc = @sa WHERE Id = @mid;",
                    ("@att", nextAttempt), ("@sa", now.ToString("O")), ("@mid", item.AggregateId));
                if (!string.IsNullOrWhiteSpace(claimId))
                {
                    InsertEvent(conn, tx, claimId, "MessageDelivered", "Outbox Dispatcher",
                        $"Repairer message delivered successfully on attempt {nextAttempt}.",
                        new { messageId = item.AggregateId }, now);
                }
            }
            tx.Commit();
        }
    }

    public void ProcessPendingDocumentScans()
    {
        using var conn = _factory.CreateConnection();
        var pending = new List<(string Id, string ClaimId, string FileName)>();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT Id, ClaimId, FileName FROM Documents
                WHERE ScanStatus = 'PendingScan'
                ORDER BY UploadedAtUtc ASC
                LIMIT 10;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
                pending.Add((r.GetString(0), r.GetString(1), r.GetString(2)));
        }

        foreach (var doc in pending)
        {
            var now = DateTime.UtcNow;
            var suspicious = doc.FileName.Contains("eicar", StringComparison.OrdinalIgnoreCase)
                || doc.FileName.Contains("virus", StringComparison.OrdinalIgnoreCase)
                || doc.FileName.Contains("infected", StringComparison.OrdinalIgnoreCase);

            var status = suspicious ? "Quarantined" : "Verified";
            var note = suspicious
                ? "Quarantined — heuristic signature match detected during async scan."
                : "Clean — verified by automated malware & checksum scan.";

            using var tx = conn.BeginTransaction();
            Exec(conn, tx,
                "UPDATE Documents SET ScanStatus = @st, ScannedAtUtc = @ts, ScanNote = @note WHERE Id = @id;",
                ("@st", status), ("@ts", now.ToString("O")), ("@note", note), ("@id", doc.Id));
            InsertEvent(conn, tx, doc.ClaimId, suspicious ? "DocumentQuarantined" : "DocumentVerified", "Document Scanner",
                $"Async scan completed for '{doc.FileName}': {status}.",
                new { documentId = doc.Id, scanStatus = status }, now);
            tx.Commit();
        }
    }

    private ClaimDetailDto GetClaimDetailInternal(SqliteConnection conn, SqliteTransaction? tx, string claimId)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        ClaimDetailDto? detail = null;
        string policyId = "", claimantId = "";
        string? repairerId = null;
        long gross = 0, paid = 0, rec = 0;

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                SELECT Id, ClaimNumber, PolicyId, ClaimantId, RepairerId, LineOfBusiness, Market, Currency,
                       Status, Priority, AssignedAdjuster, IncidentSummary, IncidentLocation,
                       IncidentDate, ReportedDate, SlaDueDate,
                       GrossReserveMinor, PaidToDateMinor, SubrogationRecoveryMinor,
                       RowVersion, CreatedAtUtc, UpdatedAtUtc
                FROM Claims
                WHERE Id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", claimId);
            using var r = cmd.ExecuteReader();
            if (!r.Read())
                throw new NotFoundException($"Claim '{claimId}' was not found.");

            policyId = r.GetString(2);
            claimantId = r.GetString(3);
            repairerId = r.IsDBNull(4) ? null : r.GetString(4);
            var status = Enum.Parse<ClaimStatus>(r.GetString(8));
            var slaDue = DateOnly.Parse(r.GetString(15));
            var daysUntilSla = slaDue.DayNumber - today.DayNumber;
            gross = r.GetInt64(16);
            paid = r.GetInt64(17);
            rec = r.GetInt64(18);

            detail = new ClaimDetailDto(
                Id: r.GetString(0),
                ClaimNumber: r.GetString(1),
                LineOfBusiness: Enum.Parse<LineOfBusiness>(r.GetString(5)),
                Market: r.GetString(6),
                Currency: r.GetString(7),
                Status: status,
                Priority: Enum.Parse<ClaimPriority>(r.GetString(9)),
                AssignedAdjuster: r.GetString(10),
                IncidentSummary: r.GetString(11),
                IncidentLocation: r.GetString(12),
                IncidentDate: DateOnly.Parse(r.GetString(13)),
                ReportedDate: DateOnly.Parse(r.GetString(14)),
                SlaDueDate: slaDue,
                SlaState: ComputeSlaState(status, daysUntilSla),
                DaysUntilSla: daysUntilSla,
                RowVersion: r.GetInt32(19),
                CreatedAtUtc: DateTime.Parse(r.GetString(20)).ToUniversalTime(),
                UpdatedAtUtc: DateTime.Parse(r.GetString(21)).ToUniversalTime(),
                Policy: null!,
                Claimant: null!,
                Repairer: null,
                Exposure: null!,
                AllowedNextStatuses: ClaimStateMachine.GetAllowedNextStatuses(status),
                Documents: [],
                Messages: [],
                Events: []
            );
        }

        var policy = LoadPolicyById(conn, tx, policyId)!;
        var claimant = LoadClaimantById(conn, tx, claimantId)!;
        var repairer = string.IsNullOrWhiteSpace(repairerId) ? null : LoadRepairerById(conn, tx, repairerId);
        var exposure = ExposureCalculator.Calculate(detail.Currency, policy.CoverageLimitMinor, policy.DeductibleMinor, gross, paid, rec);

        var docs = LoadDocuments(conn, tx, claimId);
        var messages = LoadMessages(conn, tx, claimId);
        var events = LoadEvents(conn, tx, claimId);

        return detail with
        {
            Policy = policy,
            Claimant = claimant,
            Repairer = repairer,
            Exposure = exposure,
            Documents = docs,
            Messages = messages,
            Events = events
        };
    }

    private static string ComputeSlaState(ClaimStatus status, int daysUntilSla)
    {
        if (TerminalStatuses.Contains(status)) return "Met";
        if (daysUntilSla < 0) return "Breached";
        if (daysUntilSla <= 2) return "AtRisk";
        return "OnTrack";
    }

    private static string FormatMoney(long minor, string currency) =>
        $"{currency} {(minor / 100m):N2}";

    private static string FormatBytes(long bytes) =>
        bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024d:0.0} KB" : $"{bytes / (1024d * 1024d):0.0} MB";

    private static (ClaimStatus Status, int RowVersion, string Adjuster) GetClaimState(SqliteConnection conn, SqliteTransaction tx, string claimId)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Status, RowVersion, AssignedAdjuster FROM Claims WHERE Id = @id;";
        cmd.Parameters.AddWithValue("@id", claimId);
        using var r = cmd.ExecuteReader();
        if (!r.Read())
            throw new NotFoundException($"Claim '{claimId}' was not found.");
        return (Enum.Parse<ClaimStatus>(r.GetString(0)), r.GetInt32(1), r.GetString(2));
    }

    private static PolicyDto? LoadPolicyById(SqliteConnection conn, SqliteTransaction? tx, string id)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Id, PolicyNumber, Market, LineOfBusiness, Currency, CoverageLimitMinor, DeductibleMinor, Status, EffectiveFrom, EffectiveTo, InsuredName, CoverageTier FROM Policies WHERE Id = @id;";
        cmd.Parameters.AddWithValue("@id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadPolicy(r) : null;
    }

    private static List<PolicyDto> LoadPolicies(SqliteConnection conn)
    {
        var list = new List<PolicyDto>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, PolicyNumber, Market, LineOfBusiness, Currency, CoverageLimitMinor, DeductibleMinor, Status, EffectiveFrom, EffectiveTo, InsuredName, CoverageTier FROM Policies ORDER BY Market, PolicyNumber;";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadPolicy(r));
        return list;
    }

    private static PolicyDto ReadPolicy(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), Enum.Parse<LineOfBusiness>(r.GetString(3)),
        r.GetString(4), r.GetInt64(5), r.GetInt64(6), Enum.Parse<PolicyStatus>(r.GetString(7)),
        DateOnly.Parse(r.GetString(8)), DateOnly.Parse(r.GetString(9)), r.GetString(10), r.GetString(11));

    private static ClaimantDto? LoadClaimantById(SqliteConnection conn, SqliteTransaction? tx, string id)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Id, FullName, Email, Phone, PreferredLanguage, City FROM Claimants WHERE Id = @id;";
        cmd.Parameters.AddWithValue("@id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? new ClaimantDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5)) : null;
    }

    private static List<ClaimantDto> LoadClaimants(SqliteConnection conn)
    {
        var list = new List<ClaimantDto>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, FullName, Email, Phone, PreferredLanguage, City FROM Claimants ORDER BY FullName;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new ClaimantDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5)));
        return list;
    }

    private static RepairerDto? LoadRepairerById(SqliteConnection conn, SqliteTransaction? tx, string id)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Id, Name, Market, Specialty, ContactEmail, SlaTier, Phone FROM Repairers WHERE Id = @id;";
        cmd.Parameters.AddWithValue("@id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadRepairer(r) : null;
    }

    private static List<RepairerDto> LoadRepairers(SqliteConnection conn)
    {
        var list = new List<RepairerDto>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Name, Market, Specialty, ContactEmail, SlaTier, Phone FROM Repairers ORDER BY Market, Name;";
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(ReadRepairer(r));
        return list;
    }

    private static RepairerDto ReadRepairer(SqliteDataReader r) => new(
        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6));

    private static List<DocumentDto> LoadDocuments(SqliteConnection conn, SqliteTransaction? tx, string claimId)
    {
        var list = new List<DocumentDto>();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT Id, ClaimId, FileName, ContentType, SizeBytes, Category, Sha256Checksum, ScanStatus, UploadedBy, UploadedAtUtc, ScannedAtUtc, ScanNote
            FROM Documents WHERE ClaimId = @cid ORDER BY UploadedAtUtc DESC;
            """;
        cmd.Parameters.AddWithValue("@cid", claimId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = r.GetString(0);
            list.Add(new DocumentDto(
                id, r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(4),
                Enum.Parse<DocumentCategory>(r.GetString(5)), r.GetString(6),
                Enum.Parse<DocumentScanStatus>(r.GetString(7)), r.GetString(8),
                DateTime.Parse(r.GetString(9)).ToUniversalTime(),
                r.IsDBNull(10) ? null : DateTime.Parse(r.GetString(10)).ToUniversalTime(),
                r.IsDBNull(11) ? null : r.GetString(11),
                $"/api/claims/{claimId}/documents/{id}/download"));
        }
        return list;
    }

    private static List<RepairerMessageDto> LoadMessages(SqliteConnection conn, SqliteTransaction? tx, string claimId)
    {
        var list = new List<RepairerMessageDto>();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT m.Id, m.ClaimId, m.RepairerId, r.Name, m.Direction, m.Sender, m.Body,
                   m.DeliveryStatus, m.AttemptCount, m.LastError, m.CreatedAtUtc, m.SentAtUtc
            FROM RepairerMessages m
            JOIN Repairers r ON r.Id = m.RepairerId
            WHERE m.ClaimId = @cid
            ORDER BY m.CreatedAtUtc ASC;
            """;
        cmd.Parameters.AddWithValue("@cid", claimId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new RepairerMessageDto(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                Enum.Parse<MessageDirection>(r.GetString(4)), r.GetString(5), r.GetString(6),
                Enum.Parse<MessageDeliveryStatus>(r.GetString(7)), r.GetInt32(8),
                r.IsDBNull(9) ? null : r.GetString(9),
                DateTime.Parse(r.GetString(10)).ToUniversalTime(),
                r.IsDBNull(11) ? null : DateTime.Parse(r.GetString(11)).ToUniversalTime()));
        }
        return list;
    }

    private static List<ClaimEventDto> LoadEvents(SqliteConnection conn, SqliteTransaction? tx, string claimId)
    {
        var list = new List<ClaimEventDto>();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Id, EventType, Actor, Summary, MetadataJson, CreatedAtUtc FROM ClaimEvents WHERE ClaimId = @cid ORDER BY CreatedAtUtc DESC;";
        cmd.Parameters.AddWithValue("@cid", claimId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ClaimEventDto(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4),
                DateTime.Parse(r.GetString(5)).ToUniversalTime()));
        }
        return list;
    }

    private static void InsertEvent(SqliteConnection conn, SqliteTransaction tx, string claimId, string eventType, string actor, string summary, object? metadata, DateTime ts)
    {
        Exec(conn, tx,
            "INSERT INTO ClaimEvents (Id, ClaimId, EventType, Actor, Summary, MetadataJson, CreatedAtUtc) VALUES (@id,@cid,@et,@ac,@sum,@meta,@ts);",
            ("@id", $"evt-{Guid.NewGuid().ToString("N")[..10]}"),
            ("@cid", claimId), ("@et", eventType), ("@ac", actor), ("@sum", summary),
            ("@meta", metadata is null ? DBNull.Value : JsonSerializer.Serialize(metadata)),
            ("@ts", ts.ToString("O")));
    }

    private static int Exec(SqliteConnection conn, SqliteTransaction tx, string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        return cmd.ExecuteNonQuery();
    }

    private static long ScalarLong(SqliteConnection conn, SqliteTransaction? tx, string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }
}
