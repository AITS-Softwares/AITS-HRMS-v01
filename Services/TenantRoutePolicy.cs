namespace Erp_Aits.Services;

public static class TenantRoutePolicy
{
    private static readonly HashSet<string> CompanyAdminControllers = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApiConfiguration", "Users", "Permissions"
    };

    private static readonly HashSet<string> ErpMappedControllers = new(StringComparer.OrdinalIgnoreCase)
    {
        "HR", "Connections", "Workflow", "PayrollEntryActions", "MasterDataIntegration",
        "ErpNextIntegration", "EmployeeHealthInsurance", "EmploymentType", "HrmsCommunication", "Users"
    };

    private static readonly HashSet<string> LegacyUnscopedControllers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Calls", "Campaigns", "CommunicationSettings", "Customers", "Events", "Leads",
        "LeadEvents", "LeadTasks", "Opportunities", "OpportunityEvents", "OpportunityTasks",
        "Tasks", "WhatsAppSettings"
    };

    public static bool IsAnonymous(string controller, string action, string method) =>
        IsSignupRoute(controller, action) ||
        (controller.Equals("Account", StringComparison.OrdinalIgnoreCase) &&
         ((action.Equals("Login", StringComparison.OrdinalIgnoreCase) && HttpMethods.IsGet(method)) ||
          (action.Equals("CompanyLogin", StringComparison.OrdinalIgnoreCase) && HttpMethods.IsPost(method)) ||
          (action.Equals("UserLogin", StringComparison.OrdinalIgnoreCase) && HttpMethods.IsPost(method)) ||
          action.Equals("Logout", StringComparison.OrdinalIgnoreCase) ||
          action.Equals("AccessDenied", StringComparison.OrdinalIgnoreCase))) ||
        (controller.Equals("Home", StringComparison.OrdinalIgnoreCase) &&
         action.Equals("Error", StringComparison.OrdinalIgnoreCase));

    public static bool IsSignupRoute(string controller, string action) =>
        controller.Equals("Account", StringComparison.OrdinalIgnoreCase) &&
        (action.Equals("Register", StringComparison.OrdinalIgnoreCase) ||
         action.Equals("TrialLanding", StringComparison.OrdinalIgnoreCase) ||
         action.Equals("SendSignupEmailOtp", StringComparison.OrdinalIgnoreCase) ||
         action.Equals("VerifySignupEmailOtp", StringComparison.OrdinalIgnoreCase));

    public static bool IsExpiredAccessRoute(string controller, string action) =>
        controller.Equals("Account", StringComparison.OrdinalIgnoreCase) &&
        (action.Equals("TrialStatus", StringComparison.OrdinalIgnoreCase) ||
         action.Equals("Logout", StringComparison.OrdinalIgnoreCase) ||
         action.Equals("AccessDenied", StringComparison.OrdinalIgnoreCase) ||
         action.Equals("Upgrade", StringComparison.OrdinalIgnoreCase) ||
         action.Equals("SubmitUpgrade", StringComparison.OrdinalIgnoreCase));

    public static bool IsSuperAdmin(string controller) =>
        controller.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase);

    public static bool IsSuperAdminLogin(string controller, string action) =>
        IsSuperAdmin(controller) && action.Equals("Login", StringComparison.OrdinalIgnoreCase);

    public static bool RequiresCompanyAdmin(string controller) => CompanyAdminControllers.Contains(controller);
    public static bool RequiresVerifiedErpMapping(string controller) => ErpMappedControllers.Contains(controller);
    public static bool IsLegacyUnscopedModule(string controller) => LegacyUnscopedControllers.Contains(controller);

    public static IEnumerable<string> PermissionActions(string action, string method)
    {
        yield return action;

        string? normalized = null;
        if (action.StartsWith("Create", StringComparison.OrdinalIgnoreCase)) normalized = "Create";
        else if (action.StartsWith("Edit", StringComparison.OrdinalIgnoreCase) ||
                 action.StartsWith("Update", StringComparison.OrdinalIgnoreCase)) normalized = "Edit";
        else if (action.StartsWith("Delete", StringComparison.OrdinalIgnoreCase)) normalized = "Delete";
        else if (action.Equals("Details", StringComparison.OrdinalIgnoreCase) ||
                 action.EndsWith("Details", StringComparison.OrdinalIgnoreCase)) normalized = "Details";

        if (normalized is not null && !normalized.Equals(action, StringComparison.OrdinalIgnoreCase))
            yield return normalized;

        var write = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method);
        if (!write && normalized is null && !action.Equals("Index", StringComparison.OrdinalIgnoreCase))
            yield return "Index";
    }
}

