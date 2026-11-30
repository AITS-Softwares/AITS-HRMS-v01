using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Controllers
{
    [Route("HR")]
    public sealed class EmployeeHealthInsuranceController : Controller
    {
        private const string Doctype = "Employee Health Insurance";
        private readonly ErpNextService _erpNextService;

        public EmployeeHealthInsuranceController(ErpNextService erpNextService)
        {
            _erpNextService = erpNextService;
        }

        [HttpGet("EmployeeHealthInsurance")]
        public async Task<IActionResult> Index(string? search)
        {
            var records = await GetProvidersAsync(search, 200);
            ViewBag.Search = search ?? string.Empty;
            return View(records);
        }

        [HttpGet("EmployeeHealthInsurance/Create")]
        public IActionResult Create() => View(new EmployeeHealthInsurance());

        [HttpPost("EmployeeHealthInsurance/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(EmployeeHealthInsurance model)
        {
            var name = model.Name?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                ModelState.AddModelError(nameof(model.Name), "Health insurance name is required.");
                return View(model);
            }

            try
            {
                await _erpNextService.PostAsync($"/api/resource/{Uri.EscapeDataString(Doctype)}",
                    new Dictionary<string, object> { ["health_insurance_name"] = name });
                TempData["Success"] = "Employee Health Insurance created and synced to ERPNext.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, "Could not create the health insurance provider in ERPNext: " + ShortMessage(ex));
                return View(model);
            }
        }

        [HttpGet("EmployeeHealthInsurance/Details/{name}")]
        public async Task<IActionResult> Details(string name)
        {
            var provider = await GetProviderAsync(name);
            return provider is null ? NotFound() : View(provider);
        }

        [HttpGet("EmployeeHealthInsurance/Edit/{name}")]
        public async Task<IActionResult> Edit(string name)
        {
            var provider = await GetProviderAsync(name);
            return provider is null ? NotFound() : View(provider);
        }

        [HttpPost("EmployeeHealthInsurance/Edit/{name}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string name, EmployeeHealthInsurance model)
        {
            var updatedName = model.Name?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(updatedName))
            {
                ModelState.AddModelError(nameof(model.Name), "Health insurance name is required.");
                model.PreviousName = name;
                return View(model);
            }

            try
            {
                await _erpNextService.PutAsync($"/api/resource/{Uri.EscapeDataString(Doctype)}/{Uri.EscapeDataString(name)}",
                    new Dictionary<string, object> { ["health_insurance_name"] = updatedName });
                TempData["Success"] = "Employee Health Insurance updated in ERPNext.";
                return RedirectToAction(nameof(Details), new { name = updatedName });
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, "Could not update the health insurance provider in ERPNext: " + ShortMessage(ex));
                model.PreviousName = name;
                return View(model);
            }
        }

        [HttpPost("EmployeeHealthInsurance/Delete/{name}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(string name)
        {
            try
            {
                await _erpNextService.DeleteAsync($"/api/resource/{Uri.EscapeDataString(Doctype)}/{Uri.EscapeDataString(name)}");
                TempData["Success"] = "Employee Health Insurance deleted from ERPNext.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Could not delete the health insurance provider: " + ShortMessage(ex);
            }
            return RedirectToAction(nameof(Index));
        }

        [HttpGet("EmployeeHealthInsurance/Options")]
        public async Task<IActionResult> Options(string? term)
        {
            var providers = await GetProvidersAsync(term, 5);
            return Json(providers.Select(x => x.Name));
        }

        private async Task<List<EmployeeHealthInsurance>> GetProvidersAsync(string? search, int limit)
        {
            var url = $"/api/resource/{Uri.EscapeDataString(Doctype)}?fields=%5B%22name%22%2C%22health_insurance_name%22%5D&limit_page_length={limit}";
            if (!string.IsNullOrWhiteSpace(search))
                url += "&filters=" + Uri.EscapeDataString($"[[\"name\",\"like\",\"%{search.Trim()}%\"]]");

            var body = await _erpNextService.GetAsync(url);
            var data = JObject.Parse(body)["data"] as JArray ?? new JArray();
            return data.OfType<JObject>()
                .Select(x => new EmployeeHealthInsurance { Name = x["name"]?.ToString() ?? x["health_insurance_name"]?.ToString() ?? string.Empty })
                .Where(x => !string.IsNullOrWhiteSpace(x.Name))
                .ToList();
        }

        private async Task<EmployeeHealthInsurance?> GetProviderAsync(string name)
        {
            try
            {
                var body = await _erpNextService.GetAsync($"/api/resource/{Uri.EscapeDataString(Doctype)}/{Uri.EscapeDataString(name)}");
                var data = JObject.Parse(body)["data"] as JObject;
                var currentName = data?["name"]?.ToString();
                return string.IsNullOrWhiteSpace(currentName) ? null : new EmployeeHealthInsurance { Name = currentName, PreviousName = currentName };
            }
            catch
            {
                return null;
            }
        }

        private static string ShortMessage(Exception ex) => ex.GetBaseException().Message.Length > 300
            ? ex.GetBaseException().Message[..300]
            : ex.GetBaseException().Message;
    }
}
