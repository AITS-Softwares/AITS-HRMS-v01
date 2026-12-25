using Microsoft.AspNetCore.Mvc;
using Erp_Aits.Services;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;

namespace Erp_Aits.Controllers
{
    public class HomeController : Controller
    {
        private readonly ErpNextService _erpNext;
        private readonly ILogger<HomeController> _logger;
        private readonly IConfiguration _configuration;

        public HomeController(ErpNextService erpNext, ILogger<HomeController> logger, IConfiguration configuration)
        {
            _erpNext = erpNext;
            _logger = logger;
            _configuration = configuration;
        }

        [HttpGet("/Dashboard", Name = "Dashboard")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Index()
        {
            if (HttpContext.Session.GetString("UserId") == null &&
                HttpContext.Session.GetString("CompanyId") == null)
            {
                return RedirectToAction("Login", "Account");
            }

            ViewData["Title"] = "HRMS Dashboard";
            ViewData["Module"] = "HRMS Overview";
            ViewData["Icon"] = "chart-line";
            if (!_configuration.GetValue<bool>("CompanyIsolation:EnableLegacyUnscopedDashboard"))
            {
                return View(new HrmDashboardViewModel
                {
                    IsLive = false,
                    DataMessage = "Company-isolated dashboard metrics will appear after the tenant-safe ERP dashboard is enabled. HRMS modules remain available from the navigation menu."
                });
            }
            try
            {
                var dashboard = await new ErpNextDashboardData(_erpNext.GetAsync).ReadAsync();
                return View(dashboard);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unable to load HRMS dashboard.");
                return View(new HrmDashboardViewModel
                {
                    IsLive = false,
                    DataMessage = "Dashboard data is temporarily unavailable. Please refresh the page to try again."
                });
            }
        }

        [HttpGet("/")]
        public IActionResult Start() => RedirectToAction("Login", "Account");

        [Route("/Home/Error")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public IActionResult Error() => new ContentResult
        {
            StatusCode = StatusCodes.Status500InternalServerError,
            ContentType = "text/plain; charset=utf-8",
            Content = "An error occurred while processing your request. Please try again or contact your administrator."
        };

        [HttpGet("/Home")]
        [HttpGet("/Home/Index")]
        public IActionResult LegacyDashboard() => RedirectToRoute("Dashboard");

    }

    public class HrmDashboardViewModel
    {
        public bool IsLive { get; set; }
        public DateTime? LastUpdatedUtc { get; set; }
        public string? DataMessage { get; set; }
        public int TotalEmployees { get; set; } public int ActiveEmployees { get; set; } public int ActiveDepartments { get; set; } public int ActiveShiftTypes { get; set; }
        public int PresentToday { get; set; } public int AbsentToday { get; set; } public int LateToday { get; set; } public int OpenJobOpenings { get; set; }
        public int OpenApplicants { get; set; } public int AcceptedOffers { get; set; } public int PendingLeaves { get; set; } public int PendingExpenses { get; set; } public int AttendanceRate { get; set; }
        public List<HrmDepartmentSnapshot> Departments { get; set; } = new(); public List<HrmUpcomingLeave> UpcomingLeaves { get; set; } = new(); public List<HrmActivity> Activities { get; set; } = new();
    }
    public class HrmDepartmentSnapshot { public string Name { get; set; } = ""; public int Count { get; set; } }
    public class HrmUpcomingLeave { public string EmployeeName { get; set; } = ""; public string LeaveType { get; set; } = ""; public DateTime? FromDate { get; set; } public DateTime? ToDate { get; set; } public string Status { get; set; } = ""; }
    public class HrmActivity { public string Type { get; set; } = ""; public string Title { get; set; } = ""; public string Detail { get; set; } = ""; public DateTime Date { get; set; } public string Icon { get; set; } = ""; public string Theme { get; set; } = ""; }
}
