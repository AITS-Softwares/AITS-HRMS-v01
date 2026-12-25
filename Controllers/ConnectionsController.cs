using Erp_Aits.Services;
using Microsoft.AspNetCore.Mvc;

namespace Erp_Aits.Controllers;

public sealed class ConnectionsController(ErpConnectionsService connections, ILogger<ConnectionsController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Records(string token, string type)
    {
        try { return View(await connections.RecordsAsync(HttpContext, token, type)); }
        catch (InvalidOperationException ex) { return BadRequest(ex.Message); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not load connected records"); return StatusCode(502, "Connected records could not load. Return to the source record and refresh Connections."); }
    }
    [HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Data(string token, bool refresh = false, bool discover = false)
    {
        try { return Json(await connections.LoadAsync(HttpContext, token, refresh, discover)); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not load ERPNext connections"); return StatusCode(502, new { message = "Connections could not load from ERPNext. Check the connection and form permissions, then retry." }); }
    }
    [HttpGet]
    public async Task<IActionResult> Prefill(string token, string type)
    {
        try { return Json(await connections.PrefillAsync(HttpContext, token, type)); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not prefill connected {Type}", type); return StatusCode(502, new { message = "The connected form could not be prefilled. Select its linked record manually." }); }
    }
}
