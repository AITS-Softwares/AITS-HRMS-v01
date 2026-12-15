using Microsoft.AspNetCore.Authentication;

namespace Erp_Aits.Services;

public sealed class TenantAuthorizationMiddleware(RequestDelegate next)
{
    private const string DeniedMessage = "You do not have permission to access this page.";

    public async Task InvokeAsync(
        HttpContext context,
        ICompanyContextResolver companyContextResolver,
        IPageAccessService pageAccessService,
        IConfiguration configuration)
    {
        var controller = context.Request.RouteValues["controller"]?.ToString();
        var action = context.Request.RouteValues["action"]?.ToString() ?? "Index";
        if (string.IsNullOrWhiteSpace(controller))
        {
            await next(context);
            return;
        }

        if (TenantRoutePolicy.IsSignupRoute(controller, action) &&
            (!configuration.GetValue<bool>("CompanyTrials:Enabled") ||
             !configuration.GetValue<bool>("CompanyTrials:PublicSignupEnabled")))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (TenantRoutePolicy.IsAnonymous(controller, action, context.Request.Method))
        {
            await next(context);
            return;
        }

        if (TenantRoutePolicy.IsSuperAdmin(controller))
        {
            if (TenantRoutePolicy.IsSuperAdminLogin(controller, action))
            {
                await next(context);
                return;
            }

            var platformResult = await context.AuthenticateAsync(PlatformAdminAuthenticationDefaults.Scheme);
            if (!platformResult.Succeeded)
            {
                await DenyAsync(context, true, "/SuperAdmin/Login");
                return;
            }

            await next(context);
            return;
        }

        var companyContext = await companyContextResolver.ResolveAsync(context, context.RequestAborted);
        if (companyContext is null)
        {
            context.Session.Clear();
            await DenyAsync(context, true, "/Account/Login");
            return;
        }

        if (companyContext.AccessState == CompanyAccessState.Suspended ||
            (!companyContext.IsCompanyLogin && companyContext.OnLeave))
        {
            context.Session.Clear();
            await DenyAsync(context, false, "/Account/Login");
            return;
        }

        if (configuration.GetValue<bool>("CompanyTrials:Enabled") &&
            (companyContext.AccessState is CompanyAccessState.TrialExpired or CompanyAccessState.PaidExpired) &&
            !TenantRoutePolicy.IsExpiredAccessRoute(controller, action))
        {
            await DenyAsync(context, false, "/Account/TrialStatus");
            return;
        }

        if (TenantRoutePolicy.IsLegacyUnscopedModule(controller) &&
            !configuration.GetValue<bool>("CompanyIsolation:EnableLegacyUnscopedModules"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (TenantRoutePolicy.RequiresCompanyAdmin(controller) && !companyContext.IsCompanyAdmin)
        {
            await DenyAsync(context, false, "/Account/AccessDenied");
            return;
        }

        if (TenantRoutePolicy.RequiresVerifiedErpMapping(controller) && !companyContext.HasVerifiedErpMapping)
        {
            if (companyContext.IsCompanyAdmin && !IsApiRequest(context))
                context.Response.Redirect("/ApiConfiguration?mappingRequired=1");
            else
                await DenyAsync(context, false, "/Account/AccessDenied");
            return;
        }

        if (companyContext.IsCompanyAdmin)
        {
            await next(context);
            return;
        }

        if (companyContext.UserId is not int userId)
        {
            context.Session.Clear();
            await DenyAsync(context, true, "/Account/Login");
            return;
        }

        foreach (var permissionAction in TenantRoutePolicy.PermissionActions(action, context.Request.Method)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (await pageAccessService.HasAccess(userId, controller, permissionAction))
            {
                await next(context);
                return;
            }
        }

        await DenyAsync(context, false, "/Account/AccessDenied");
    }

    private static async Task DenyAsync(HttpContext context, bool unauthenticated, string destination)
    {
        if (IsApiRequest(context))
        {
            context.Response.StatusCode = unauthenticated
                ? StatusCodes.Status401Unauthorized
                : StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                success = false,
                message = unauthenticated ? "Your session is invalid or has expired. Please log in again." : DeniedMessage
            });
            return;
        }

        var returnUrl = Uri.EscapeDataString(context.Request.Path + context.Request.QueryString);
        context.Response.Redirect(destination + "?returnUrl=" + returnUrl);
    }

    private static bool IsApiRequest(HttpContext context)
    {
        var action = context.Request.RouteValues["action"]?.ToString() ?? string.Empty;
        return !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) ||
               action.StartsWith("Get", StringComparison.OrdinalIgnoreCase) ||
               context.Request.Headers.XRequestedWith == "XMLHttpRequest" ||
               context.Request.Headers.Accept.Any(value =>
                   value?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true);
    }
}

