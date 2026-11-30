using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.Mvc;

namespace Erp_Aits.Controllers
{
    [Route("HR/EmploymentType")]
    public sealed class EmploymentTypeController : Controller
    {
        private readonly ErpNextService _erpNextService;
        public EmploymentTypeController(ErpNextService erpNextService) => _erpNextService = erpNextService;

        [HttpGet("Create")]
        public IActionResult Create() => View(new EmployeeHealthInsurance());

        [HttpPost("Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(EmployeeHealthInsurance model)
        {
            var name = model.Name?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                ModelState.AddModelError(nameof(model.Name), "Employment Type is required.");
                return View(model);
            }

            try
            {
                await _erpNextService.PostAsync("/api/resource/Employment%20Type",
                    new Dictionary<string, object> { ["employment_type_name"] = name });
                TempData["Success"] = "Employment Type created and synced to ERPNext.";
                return RedirectToAction("CreateEmployee", "HR");
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, "Could not create Employment Type in ERPNext: " + ex.GetBaseException().Message);
                return View(model);
            }
        }
    }
}
