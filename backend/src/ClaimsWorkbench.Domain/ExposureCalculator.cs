namespace ClaimsWorkbench.Domain;

public sealed record ExposureBreakdown(
    string Currency,
    long CoverageLimitMinor,
    long DeductibleMinor,
    long GrossReserveMinor,
    long PaidToDateMinor,
    long SubrogationRecoveryMinor,
    long GrossCoveredEstimateMinor,
    long NetOutstandingExposureMinor,
    long NetOutstandingExposureUsdMinor,
    long PolicyHeadroomMinor,
    decimal LimitUtilizationPercent,
    bool IsHighExposure,
    bool ExceedsPolicyLimit,
    bool RequiresManagerAuthority
);

public static class ExposureCalculator
{
    public const long HighExposureThresholdUsdMinor = 5_000_000; // $50,000.00
    public const long ManagerAuthorityThresholdUsdMinor = 7_500_000; // $75,000.00
    public const decimal HighUtilizationPercent = 80m;

    public static ExposureBreakdown Calculate(
        string currency,
        long coverageLimitMinor,
        long policyDeductibleMinor,
        long grossReserveMinor,
        long paidToDateMinor,
        long subrogationRecoveryMinor)
    {
        var appliedDeductible = Math.Min(Math.Max(0, grossReserveMinor), Math.Max(0, policyDeductibleMinor));
        var grossCovered = Math.Max(0, grossReserveMinor - appliedDeductible);
        var netOutstanding = Math.Max(0, grossReserveMinor - paidToDateMinor - subrogationRecoveryMinor);
        var netOutstandingUsd = MarketCatalog.ToUsdMinor(netOutstanding, currency);
        var headroom = coverageLimitMinor - grossReserveMinor;
        var utilization = coverageLimitMinor > 0
            ? Math.Round((decimal)grossReserveMinor / coverageLimitMinor * 100m, 1, MidpointRounding.AwayFromZero)
            : 0m;
        var exceedsLimit = grossReserveMinor > coverageLimitMinor;
        var isHighExposure = netOutstandingUsd >= HighExposureThresholdUsdMinor || utilization >= HighUtilizationPercent;
        var requiresManagerAuthority = netOutstandingUsd >= ManagerAuthorityThresholdUsdMinor || exceedsLimit;

        return new ExposureBreakdown(
            Currency: currency,
            CoverageLimitMinor: coverageLimitMinor,
            DeductibleMinor: policyDeductibleMinor,
            GrossReserveMinor: grossReserveMinor,
            PaidToDateMinor: paidToDateMinor,
            SubrogationRecoveryMinor: subrogationRecoveryMinor,
            GrossCoveredEstimateMinor: grossCovered,
            NetOutstandingExposureMinor: netOutstanding,
            NetOutstandingExposureUsdMinor: netOutstandingUsd,
            PolicyHeadroomMinor: headroom,
            LimitUtilizationPercent: utilization,
            IsHighExposure: isHighExposure,
            ExceedsPolicyLimit: exceedsLimit,
            RequiresManagerAuthority: requiresManagerAuthority
        );
    }

    public static void ValidateReserveUpdate(
        long coverageLimitMinor,
        long grossReserveMinor,
        long paidToDateMinor,
        long subrogationRecoveryMinor,
        bool allowLimitOverride,
        string? note)
    {
        if (grossReserveMinor < 0 || paidToDateMinor < 0 || subrogationRecoveryMinor < 0)
        {
            throw new DomainException(
                "Monetary reserve values cannot be negative.",
                "INVALID_RESERVE_AMOUNT",
                422);
        }

        if (paidToDateMinor > grossReserveMinor)
        {
            throw new DomainException(
                "Paid-to-date amount cannot exceed gross reserve. Increase gross reserve first.",
                "PAID_EXCEEDS_RESERVE",
                422);
        }

        if (subrogationRecoveryMinor > grossReserveMinor)
        {
            throw new DomainException(
                "Subrogation recovery cannot exceed gross reserve.",
                "RECOVERY_EXCEEDS_RESERVE",
                422);
        }

        if (grossReserveMinor > coverageLimitMinor && !allowLimitOverride)
        {
            throw new DomainException(
                "Gross reserve exceeds the policy coverage limit. Enable limit override and provide escalation rationale.",
                "POLICY_LIMIT_EXCEEDED",
                422,
                new Dictionary<string, object?>
                {
                    ["grossReserveMinor"] = grossReserveMinor,
                    ["coverageLimitMinor"] = coverageLimitMinor
                });
        }

        if (grossReserveMinor > coverageLimitMinor && string.IsNullOrWhiteSpace(note))
        {
            throw new DomainException(
                "A rationale note is required when overriding the policy coverage limit.",
                "LIMIT_OVERRIDE_NOTE_REQUIRED",
                422);
        }
    }
}
