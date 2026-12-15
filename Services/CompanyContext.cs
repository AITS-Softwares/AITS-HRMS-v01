namespace Erp_Aits.Services;

public enum CompanyAccessState
{
    Legacy,
    TrialActive,
    TrialExpired,
    PaidActive,
    PaidExpired,
    LegacyPaid,
    Suspended
}

public sealed record CompanyContext(
    int CompanyId,
    string CompanyName,
    string LoginType,
    int? UserId,
    string ActorEmail,
    string Role,
    bool OnLeave,
    CompanyAccessState AccessState,
    DateTime CheckedAtUtc,
    DateTime? TrialExpiresAtUtc,
    DateTime? PaidExpiresAtUtc,
    long AuthorizationRevision,
    string? ErpNextSiteUrl,
    string? ErpNextCompany,
    long ConfigurationRevision,
    bool ErpMappingVerified)
{
    public const string HttpContextItemKey = "HRMS.ValidatedCompanyContext";
    public bool IsCompanyLogin => LoginType.Equals("Company", StringComparison.OrdinalIgnoreCase);
    public bool IsCompanyAdmin => IsCompanyLogin || Role.Equals("Admin", StringComparison.OrdinalIgnoreCase);
    public bool HasVerifiedErpMapping => ErpMappingVerified &&
        !string.IsNullOrWhiteSpace(ErpNextSiteUrl) && !string.IsNullOrWhiteSpace(ErpNextCompany);
}

public interface ICompanyContextResolver
{
    Task<CompanyContext?> ResolveAsync(HttpContext httpContext, CancellationToken cancellationToken = default);
}

public static class CompanyContextHttpExtensions
{
    public static CompanyContext? GetCompanyContext(this HttpContext context) =>
        context.Items.TryGetValue(CompanyContext.HttpContextItemKey, out var value)
            ? value as CompanyContext
            : null;
}

