namespace ClaimsWorkbench.Domain;

public sealed class DomainException : Exception
{
    public string ErrorCode { get; }
    public int StatusCode { get; }
    public IDictionary<string, object?> Details { get; }

    public DomainException(
        string message,
        string errorCode,
        int statusCode = 422,
        IDictionary<string, object?>? details = null)
        : base(message)
    {
        ErrorCode = errorCode;
        StatusCode = statusCode;
        Details = details ?? new Dictionary<string, object?>();
    }
}

public sealed class ConcurrencyConflictException : Exception
{
    public int ExpectedVersion { get; }
    public int ActualVersion { get; }
    public string ClaimId { get; }

    public ConcurrencyConflictException(string claimId, int expectedVersion, int actualVersion)
        : base($"Claim '{claimId}' was modified by another user. Expected version {expectedVersion}, current version is {actualVersion}.")
    {
        ClaimId = claimId;
        ExpectedVersion = expectedVersion;
        ActualVersion = actualVersion;
    }
}

public sealed class NotFoundException : Exception
{
    public NotFoundException(string message) : base(message) { }
}
