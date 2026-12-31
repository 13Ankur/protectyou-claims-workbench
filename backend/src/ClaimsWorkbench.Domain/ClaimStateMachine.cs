namespace ClaimsWorkbench.Domain;

public static class ClaimStateMachine
{
    private static readonly IReadOnlyDictionary<ClaimStatus, IReadOnlySet<ClaimStatus>> Transitions =
        new Dictionary<ClaimStatus, IReadOnlySet<ClaimStatus>>
        {
            [ClaimStatus.New] = new HashSet<ClaimStatus>
            {
                ClaimStatus.UnderReview,
                ClaimStatus.Rejected
            },
            [ClaimStatus.UnderReview] = new HashSet<ClaimStatus>
            {
                ClaimStatus.AwaitingDocuments,
                ClaimStatus.AwaitingRepairerQuote,
                ClaimStatus.Approved,
                ClaimStatus.Escalated,
                ClaimStatus.Rejected
            },
            [ClaimStatus.AwaitingDocuments] = new HashSet<ClaimStatus>
            {
                ClaimStatus.UnderReview,
                ClaimStatus.Escalated,
                ClaimStatus.Rejected
            },
            [ClaimStatus.AwaitingRepairerQuote] = new HashSet<ClaimStatus>
            {
                ClaimStatus.UnderReview,
                ClaimStatus.Approved,
                ClaimStatus.Escalated
            },
            [ClaimStatus.Escalated] = new HashSet<ClaimStatus>
            {
                ClaimStatus.UnderReview,
                ClaimStatus.Approved,
                ClaimStatus.Rejected
            },
            [ClaimStatus.Approved] = new HashSet<ClaimStatus>
            {
                ClaimStatus.SettlementPending,
                ClaimStatus.Closed
            },
            [ClaimStatus.SettlementPending] = new HashSet<ClaimStatus>
            {
                ClaimStatus.Settled,
                ClaimStatus.Escalated
            },
            [ClaimStatus.Settled] = new HashSet<ClaimStatus>
            {
                ClaimStatus.Closed
            },
            [ClaimStatus.Closed] = new HashSet<ClaimStatus>
            {
                ClaimStatus.UnderReview
            },
            [ClaimStatus.Rejected] = new HashSet<ClaimStatus>
            {
                ClaimStatus.UnderReview
            }
        };

    public static IReadOnlyList<ClaimStatus> GetAllowedNextStatuses(ClaimStatus current) =>
        Transitions.TryGetValue(current, out var allowed)
            ? allowed.OrderBy(s => s).ToList()
            : [];

    public static bool RequiresReason(ClaimStatus from, ClaimStatus to)
    {
        if (to is ClaimStatus.Rejected or ClaimStatus.Escalated)
            return true;
        if (from is ClaimStatus.Closed or ClaimStatus.Rejected && to == ClaimStatus.UnderReview)
            return true;
        if (from == ClaimStatus.Approved && to == ClaimStatus.Closed)
            return true;
        if (from == ClaimStatus.Escalated)
            return true;
        return false;
    }

    public static void ValidateTransition(ClaimStatus from, ClaimStatus to, string? reason)
    {
        if (from == to)
        {
            throw new DomainException(
                $"Claim is already in status '{to}'.",
                "CLAIM_STATUS_UNCHANGED",
                422);
        }

        var allowed = GetAllowedNextStatuses(from);
        if (!allowed.Contains(to))
        {
            throw new DomainException(
                $"Invalid transition from '{from}' to '{to}'.",
                "INVALID_STATUS_TRANSITION",
                422,
                new Dictionary<string, object?>
                {
                    ["currentStatus"] = from.ToString(),
                    ["requestedStatus"] = to.ToString(),
                    ["allowedNextStatuses"] = allowed.Select(s => s.ToString()).ToArray()
                });
        }

        if (RequiresReason(from, to) && string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException(
                $"A reason/note is required when transitioning from '{from}' to '{to}'.",
                "TRANSITION_REASON_REQUIRED",
                422,
                new Dictionary<string, object?>
                {
                    ["fromStatus"] = from.ToString(),
                    ["toStatus"] = to.ToString()
                });
        }
    }
}
