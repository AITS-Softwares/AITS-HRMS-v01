using Erp_Aits.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Erp_Aits.Controllers;

public partial class HRController
{
    private async Task EnsureWorkflowActionAllowedAsync(string module, string id, string operation)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        var workflows = HttpContext.RequestServices.GetRequiredService<ErpNextApprovalWorkflows>();
        if (await workflows.WorkflowAsync(module) == null) return;
        var actor = await HttpContext.RequestServices.GetRequiredService<WorkflowAppAccess>().GetAsync(HttpContext);
        await workflows.GuardAsync(module, id, operation, actor);
    }
}
