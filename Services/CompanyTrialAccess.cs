namespace Erp_Aits.Services;

public sealed record CompanyTrialAccess(
    DateTime? ExpiresAtUtc,
    bool Activated,
    DateTime CheckedAtUtc,
    string CompanyName,
    string? PaidPlanName,
    DateTime? PaidExpiresAtUtc,
    int TrialUserLimit,
    int? PaidUserLimit)
{
    public bool IsLegacy => ExpiresAtUtc is null;
    public bool IsExpired => Activated
        ? PaidExpiresAtUtc is DateTime paidExpiry && paidExpiry <= CheckedAtUtc
        : ExpiresAtUtc is DateTime trialExpiry && trialExpiry <= CheckedAtUtc;
    public bool IsEndingSoon => !Activated && !IsExpired && ExpiresAtUtc is DateTime expiry &&
        expiry - CheckedAtUtc <= TimeSpan.FromDays(3);
    public int? DaysRemaining => !Activated && ExpiresAtUtc is DateTime expiry
        ? Math.Max(0, (int)Math.Ceiling((expiry - CheckedAtUtc).TotalDays)) : null;
    public int? EffectiveUserLimit => Activated ? PaidUserLimit : IsLegacy ? null : TrialUserLimit;

    public static CompanyTrialAccess From(CompanyContext context, int trialUserLimit, int? paidUserLimit, string? paidPlanName) =>
        new(context.TrialExpiresAtUtc,
            context.AccessState is CompanyAccessState.PaidActive or CompanyAccessState.PaidExpired or CompanyAccessState.LegacyPaid,
            context.CheckedAtUtc, context.CompanyName, paidPlanName, context.PaidExpiresAtUtc,
            trialUserLimit, paidUserLimit);
}
