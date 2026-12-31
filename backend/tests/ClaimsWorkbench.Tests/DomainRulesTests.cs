using ClaimsWorkbench.Domain;
using Xunit;

namespace ClaimsWorkbench.Tests;

public sealed class DomainRulesTests
{
    [Fact]
    public void StateMachine_AllowsValidTransition_NewToUnderReview()
    {
        var ex = Record.Exception(() =>
            ClaimStateMachine.ValidateTransition(ClaimStatus.New, ClaimStatus.UnderReview, null));
        Assert.Null(ex);
    }

    [Fact]
    public void StateMachine_BlocksInvalidJump_NewToSettled()
    {
        var ex = Assert.Throws<DomainException>(() =>
            ClaimStateMachine.ValidateTransition(ClaimStatus.New, ClaimStatus.Settled, "skip workflow"));
        Assert.Equal("INVALID_STATUS_TRANSITION", ex.ErrorCode);
        Assert.Equal(422, ex.StatusCode);
    }

    [Fact]
    public void StateMachine_RequiresReason_ForRejectionAndEscalation()
    {
        var rej = Assert.Throws<DomainException>(() =>
            ClaimStateMachine.ValidateTransition(ClaimStatus.UnderReview, ClaimStatus.Rejected, "   "));
        Assert.Equal("TRANSITION_REASON_REQUIRED", rej.ErrorCode);

        var esc = Assert.Throws<DomainException>(() =>
            ClaimStateMachine.ValidateTransition(ClaimStatus.UnderReview, ClaimStatus.Escalated, null));
        Assert.Equal("TRANSITION_REASON_REQUIRED", esc.ErrorCode);
    }

    [Fact]
    public void StateMachine_RequiresReason_WhenReopeningClosedClaim()
    {
        var ex = Assert.Throws<DomainException>(() =>
            ClaimStateMachine.ValidateTransition(ClaimStatus.Closed, ClaimStatus.UnderReview, ""));
        Assert.Equal("TRANSITION_REASON_REQUIRED", ex.ErrorCode);

        var ok = Record.Exception(() =>
            ClaimStateMachine.ValidateTransition(ClaimStatus.Closed, ClaimStatus.UnderReview, "New repair invoice received"));
        Assert.Null(ok);
    }

    [Fact]
    public void ExposureCalculator_ComputesMultiCurrencyNetExposureAndFlags()
    {
        // GBP 80,000 gross, GBP 10,000 paid, GBP 5,000 recovery => GBP 65,000 net => $82,550 USD (@ 1.27)
        var result = ExposureCalculator.Calculate(
            currency: "GBP",
            coverageLimitMinor: 10_000_000,
            policyDeductibleMinor: 250_000,
            grossReserveMinor: 8_000_000,
            paidToDateMinor: 1_000_000,
            subrogationRecoveryMinor: 500_000);

        Assert.Equal(7_750_000, result.GrossCoveredEstimateMinor);
        Assert.Equal(6_500_000, result.NetOutstandingExposureMinor);
        Assert.Equal(8_255_000, result.NetOutstandingExposureUsdMinor);
        Assert.Equal(2_000_000, result.PolicyHeadroomMinor);
        Assert.Equal(80.0m, result.LimitUtilizationPercent);
        Assert.True(result.IsHighExposure);
        Assert.True(result.RequiresManagerAuthority);
        Assert.False(result.ExceedsPolicyLimit);
    }

    [Fact]
    public void ExposureCalculator_BlocksExceedingPolicyLimitWithoutOverride()
    {
        var ex = Assert.Throws<DomainException>(() =>
            ExposureCalculator.ValidateReserveUpdate(
                coverageLimitMinor: 5_000_000,
                grossReserveMinor: 6_000_000,
                paidToDateMinor: 0,
                subrogationRecoveryMinor: 0,
                allowLimitOverride: false,
                note: null));
        Assert.Equal("POLICY_LIMIT_EXCEEDED", ex.ErrorCode);
    }

    [Fact]
    public void ExposureCalculator_RequiresNoteWhenOverridingPolicyLimit()
    {
        var ex = Assert.Throws<DomainException>(() =>
            ExposureCalculator.ValidateReserveUpdate(
                coverageLimitMinor: 5_000_000,
                grossReserveMinor: 6_000_000,
                paidToDateMinor: 0,
                subrogationRecoveryMinor: 0,
                allowLimitOverride: true,
                note: " "));
        Assert.Equal("LIMIT_OVERRIDE_NOTE_REQUIRED", ex.ErrorCode);
    }

    [Fact]
    public void ExposureCalculator_BlocksPaidExceedingReserve()
    {
        var ex = Assert.Throws<DomainException>(() =>
            ExposureCalculator.ValidateReserveUpdate(
                coverageLimitMinor: 10_000_000,
                grossReserveMinor: 1_000_000,
                paidToDateMinor: 1_500_000,
                subrogationRecoveryMinor: 0,
                allowLimitOverride: false,
                note: null));
        Assert.Equal("PAID_EXCEEDS_RESERVE", ex.ErrorCode);
    }
}
