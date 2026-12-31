using System.Text.Json.Serialization;
using ClaimsWorkbench.Api.Contracts;
using ClaimsWorkbench.Api.Infrastructure;
using ClaimsWorkbench.Api.Services;
using ClaimsWorkbench.Api.Workers;
using ClaimsWorkbench.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

var dbPath = builder.Configuration["Storage:DatabasePath"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "data", "claims_workbench.db");
var uploadsPath = builder.Configuration["Storage:UploadsPath"]
    ?? Path.Combine(builder.Environment.ContentRootPath, "uploads");
var enableWorkers = builder.Configuration.GetValue("Storage:EnableBackgroundWorkers", true);

var storageOptions = new AppStorageOptions
{
    DatabasePath = dbPath,
    UploadsPath = uploadsPath,
    EnableBackgroundWorkers = enableWorkers
};

builder.Services.AddSingleton(storageOptions);
builder.Services.AddSingleton<SqliteConnectionFactory>();
builder.Services.AddSingleton<ClaimsRepository>();

if (storageOptions.EnableBackgroundWorkers)
{
    builder.Services.AddHostedService<OutboxDispatchWorker>();
    builder.Services.AddHostedService<DocumentScanWorker>();
}

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ProtectYou Claims Workbench API",
        Version = "v1",
        Description = "Contract-first API for ProtectYou Insurance Claims Workbench covering caseload management, liability exposure, workflow state machine, document scanning, and transactional outbox repairer messaging."
    });
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("WorkbenchClient", policy =>
        policy.WithOrigins("http://localhost:4200", "http://127.0.0.1:4200")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .WithExposedHeaders("ETag", "X-Correlation-Id"));
});

builder.Services.AddProblemDetails();

var app = builder.Build();

// Initialize SQLite schema & deterministic seed data
var connFactory = app.Services.GetRequiredService<SqliteConnectionFactory>();
SeedData.Initialize(connFactory, storageOptions);

app.UseCors("WorkbenchClient");

// Correlation ID + dev-only fault injection middleware
app.Use(async (context, next) =>
{
    var correlationId = context.Request.Headers["X-Correlation-Id"].FirstOrDefault()
        ?? Guid.NewGuid().ToString("N")[..12];
    context.Response.Headers["X-Correlation-Id"] = correlationId;
    context.Items["CorrelationId"] = correlationId;

    if (app.Environment.IsDevelopment())
    {
        if (context.Request.Headers.TryGetValue("X-Simulate-Delay-Ms", out var delayVal)
            && int.TryParse(delayVal.FirstOrDefault(), out var delayMs)
            && delayMs > 0)
        {
            await Task.Delay(Math.Clamp(delayMs, 0, 15_000), context.RequestAborted);
        }

        if (context.Request.Headers.TryGetValue("X-Simulate-Failure", out var failVal)
            && int.TryParse(failVal.FirstOrDefault(), out var statusCode)
            && statusCode >= 400 && statusCode <= 599)
        {
            context.Response.StatusCode = statusCode;
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = statusCode,
                Title = "Simulated downstream failure",
                Detail = $"Dev fault injection triggered HTTP {statusCode}.",
                Extensions = { ["errorCode"] = "SIMULATED_FAULT", ["correlationId"] = correlationId }
            });
            return;
        }
    }

    try
    {
        await next();
    }
    catch (ConcurrencyConflictException ex)
    {
        var repo = context.RequestServices.GetRequiredService<ClaimsRepository>();
        object? latest = null;
        try { latest = repo.GetClaimDetail(ex.ClaimId); } catch { }

        context.Response.StatusCode = StatusCodes.Status409Conflict;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Optimistic concurrency conflict",
            Detail = ex.Message,
            Extensions =
            {
                ["errorCode"] = "CONCURRENCY_CONFLICT",
                ["expectedVersion"] = ex.ExpectedVersion,
                ["actualVersion"] = ex.ActualVersion,
                ["latestClaim"] = latest,
                ["correlationId"] = correlationId
            }
        });
    }
    catch (DomainException ex)
    {
        context.Response.StatusCode = ex.StatusCode;
        var pd = new ProblemDetails
        {
            Status = ex.StatusCode,
            Title = ex.ErrorCode,
            Detail = ex.Message,
            Extensions =
            {
                ["errorCode"] = ex.ErrorCode,
                ["correlationId"] = correlationId
            }
        };
        foreach (var kv in ex.Details)
            pd.Extensions[kv.Key] = kv.Value;
        await context.Response.WriteAsJsonAsync(pd);
    }
    catch (NotFoundException ex)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status404NotFound,
            Title = "Resource not found",
            Detail = ex.Message,
            Extensions = { ["errorCode"] = "NOT_FOUND", ["correlationId"] = correlationId }
        });
    }
    catch (BadHttpRequestException ex)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Invalid request",
            Detail = ex.Message,
            Extensions = { ["errorCode"] = "BAD_REQUEST", ["correlationId"] = correlationId }
        });
    }
    catch (Exception ex)
    {
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("GlobalException");
        logger.LogError(ex, "Unhandled exception for correlationId {CorrelationId}", correlationId);
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "Unexpected server error",
            Detail = "An unexpected error occurred. Reference the correlationId when reporting this issue.",
            Extensions = { ["errorCode"] = "INTERNAL_ERROR", ["correlationId"] = correlationId }
        });
    }
});

app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "ProtectYou Claims Workbench API v1");
    c.RoutePrefix = "swagger";
});

static int? ParseIfMatchVersion(HttpRequest request)
{
    if (!request.Headers.TryGetValue("If-Match", out var values))
        return null;
    var raw = values.FirstOrDefault()?.Trim().Trim('"');
    if (string.IsNullOrWhiteSpace(raw))
        return null;
    if (raw.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        raw = raw[1..];
    return int.TryParse(raw, out var version) ? version : null;
}

static void SetETag(HttpResponse response, int rowVersion) =>
    response.Headers.ETag = $"\"v{rowVersion}\"";

// Health
app.MapGet("/api/health", () => Results.Ok(new
{
    status = "healthy",
    service = "ClaimsWorkbench.Api",
    timestampUtc = DateTime.UtcNow
}))
.WithName("GetHealth")
.WithTags("System");

// Reference data (markets, FX rates, policies, claimants, repairers, enums)
app.MapGet("/api/reference", (ClaimsRepository repo) => Results.Ok(repo.GetReferenceData()))
    .WithName("GetReferenceData")
    .WithTags("Reference");

// Claims list & caseload KPIs
app.MapGet("/api/claims", (
    [FromQuery] string? market,
    [FromQuery] LineOfBusiness? lineOfBusiness,
    [FromQuery] ClaimStatus? status,
    [FromQuery] ClaimPriority? priority,
    [FromQuery] string? adjuster,
    [FromQuery] string? slaState,
    [FromQuery] bool? highExposureOnly,
    [FromQuery] string? search,
    [FromQuery] string? sortBy,
    [FromQuery] string? sortDir,
    [FromQuery] int? page,
    [FromQuery] int? pageSize,
    ClaimsRepository repo) =>
{
    var result = repo.ListClaims(new ClaimQueryParams(
        Market: market, LineOfBusiness: lineOfBusiness, Status: status, Priority: priority,
        Adjuster: adjuster, SlaState: slaState, HighExposureOnly: highExposureOnly ?? false,
        Search: search, SortBy: sortBy, SortDir: sortDir, Page: page ?? 1, PageSize: pageSize ?? 50));
    return Results.Ok(result);
})
.WithName("ListClaims")
.WithTags("Claims");

// Claim detail (returns ETag)
app.MapGet("/api/claims/{claimId}", (string claimId, HttpResponse response, ClaimsRepository repo) =>
{
    var detail = repo.GetClaimDetail(claimId);
    SetETag(response, detail.RowVersion);
    return Results.Ok(detail);
})
.WithName("GetClaimById")
.WithTags("Claims");

// Create new claim (FNOL intake)
app.MapPost("/api/claims", (CreateClaimRequest req, HttpResponse response, ClaimsRepository repo) =>
{
    var created = repo.CreateClaim(req);
    SetETag(response, created.RowVersion);
    return Results.Created($"/api/claims/{created.Id}", created);
})
.WithName("CreateClaim")
.WithTags("Claims");

// Transition claim status (state machine + optimistic concurrency)
app.MapPatch("/api/claims/{claimId}/status", (string claimId, UpdateStatusRequest req, HttpRequest request, HttpResponse response, ClaimsRepository repo) =>
{
    var updated = repo.UpdateStatus(claimId, req, ParseIfMatchVersion(request));
    SetETag(response, updated.RowVersion);
    return Results.Ok(updated);
})
.WithName("UpdateClaimStatus")
.WithTags("Claims");

// Update financial reserves (policy limit & authority checks + optimistic concurrency)
app.MapPatch("/api/claims/{claimId}/reserves", (string claimId, UpdateReserveRequest req, HttpRequest request, HttpResponse response, ClaimsRepository repo) =>
{
    var updated = repo.UpdateReserve(claimId, req, ParseIfMatchVersion(request));
    SetETag(response, updated.RowVersion);
    return Results.Ok(updated);
})
.WithName("UpdateClaimReserves")
.WithTags("Claims");

// Update adjuster / repairer / priority assignment
app.MapPatch("/api/claims/{claimId}/assignment", (string claimId, UpdateAssignmentRequest req, HttpRequest request, HttpResponse response, ClaimsRepository repo) =>
{
    var updated = repo.UpdateAssignment(claimId, req, ParseIfMatchVersion(request));
    SetETag(response, updated.RowVersion);
    return Results.Ok(updated);
})
.WithName("UpdateClaimAssignment")
.WithTags("Claims");

// Upload document attachment (sync persist + SHA-256 + async scan queue)
app.MapPost("/api/claims/{claimId}/documents", async (
    string claimId,
    HttpRequest request,
    ClaimsRepository repo,
    CancellationToken ct) =>
{
    if (!request.HasFormContentType)
        throw new DomainException("Expected multipart/form-data upload.", "MULTIPART_REQUIRED", 400);

    var form = await request.ReadFormAsync(ct);
    var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
    if (file is null)
        throw new DomainException("A file field named 'file' is required.", "FILE_REQUIRED", 400);
    if (file.Length > 15 * 1024 * 1024)
        throw new DomainException("File exceeds maximum allowed size of 15 MB.", "FILE_TOO_LARGE", 413);

    var catStr = form["category"].FirstOrDefault();
    var category = Enum.TryParse<DocumentCategory>(catStr, true, out var parsedCat) ? parsedCat : DocumentCategory.Other;
    var uploadedBy = form["uploadedBy"].FirstOrDefault() ?? "Claims Adjuster";

    await using var stream = file.OpenReadStream();
    var doc = await repo.UploadDocumentAsync(claimId, file.FileName, file.ContentType, stream, category, uploadedBy, ct);
    return Results.Created($"/api/claims/{claimId}/documents/{doc.Id}", doc);
})
.WithName("UploadDocument")
.WithTags("Documents")
.DisableAntiforgery();

// Download document
app.MapGet("/api/claims/{claimId}/documents/{docId}/download", (string claimId, string docId, ClaimsRepository repo) =>
{
    var (fullPath, fileName, contentType, _) = repo.GetDocumentFile(claimId, docId);
    return Results.File(fullPath, contentType, fileDownloadName: fileName);
})
.WithName("DownloadDocument")
.WithTags("Documents");

// Queue outbound repairer message (202 Accepted via transactional outbox)
app.MapPost("/api/claims/{claimId}/messages", (string claimId, CreateRepairerMessageRequest req, ClaimsRepository repo) =>
{
    var queued = repo.QueueRepairerMessage(claimId, req);
    return Results.Accepted($"/api/claims/{claimId}", queued);
})
.WithName("SendRepairerMessage")
.WithTags("Communications");

// Manual retry for dead-letter / failed repairer message
app.MapPost("/api/claims/{claimId}/messages/{messageId}/retry", (string claimId, string messageId, [FromQuery] string? actor, ClaimsRepository repo) =>
{
    var queued = repo.RetryRepairerMessage(claimId, messageId, actor);
    return Results.Accepted($"/api/claims/{claimId}", queued);
})
.WithName("RetryRepairerMessage")
.WithTags("Communications");

// Simulate inbound reply from partner repairer (demo / workflow completeness)
app.MapPost("/api/claims/{claimId}/messages/inbound", (string claimId, SimulateInboundMessageRequest req, ClaimsRepository repo) =>
{
    var msg = repo.RecordInboundRepairerMessage(claimId, req);
    return Results.Created($"/api/claims/{claimId}", msg);
})
.WithName("RecordInboundRepairerMessage")
.WithTags("Communications");

// Outbox visibility endpoint (operations / supportability)
app.MapGet("/api/outbox", ([FromQuery] int? limit, ClaimsRepository repo) =>
    Results.Ok(repo.ListOutbox(limit ?? 50)))
    .WithName("ListOutboxMessages")
    .WithTags("Operations");

app.Run();

public partial class Program;
