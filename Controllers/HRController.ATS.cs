using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json.Linq;
using Microsoft.Data.SqlClient;

namespace Erp_Aits.Controllers;

public partial class HRController
{
    private async Task<bool> ATSAccessAsync(string page, bool edit = false)
    {
        if (!int.TryParse(HttpContext.Session.GetString("CompanyId"), out var companyId) || companyId <= 0) return false;
        if (HttpContext.Session.GetString("LoginType") == "Company") return true;
        if (!int.TryParse(HttpContext.Session.GetString("UserId"), out var userId)) return false;
        try
        {
            using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(HttpContext.RequestAborted);
            using var command = new SqlCommand(@"
                SELECT CASE WHEN EXISTS (
                    SELECT 1 FROM Users u WHERE u.Id=@UserId AND u.CompanyId=@CompanyId
                    AND u.IsActive=1 AND ISNULL(u.IsDeleted,0)=0 AND (
                        u.Role IN ('Admin','Company Admin') OR EXISTS (
                            SELECT 1 FROM Permissions p
                            LEFT JOIN UserPermissions up ON up.PermissionId=p.Id AND up.UserId=u.Id
                            LEFT JOIN RolePermissions rp ON rp.PermissionId=p.Id AND rp.RoleName=u.Role
                            WHERE p.ControllerName='HR' AND p.ActionName=@Page AND p.IsActive=1
                            AND ((@Edit=0 AND (ISNULL(up.CanView,0)=1 OR ISNULL(rp.CanView,0)=1))
                                 OR (@Edit=1 AND (ISNULL(up.CanEdit,0)=1 OR ISNULL(rp.CanEdit,0)=1)))
                        )
                    )
                ) THEN 1 ELSE 0 END", connection);
            command.Parameters.AddWithValue("@UserId", userId); command.Parameters.AddWithValue("@CompanyId", companyId);
            command.Parameters.AddWithValue("@Page", page); command.Parameters.AddWithValue("@Edit", edit);
            return Convert.ToInt32(await command.ExecuteScalarAsync(HttpContext.RequestAborted)) == 1;
        }
        catch { return false; }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UploadATSCandidateResume(IFormFile file)
    {
        if (!await ATSAccessAsync(nameof(ATSCandidate), edit: true)) return StatusCode(403);
        if (file == null || file.Length == 0 || file.Length > 20 * 1024 * 1024
            || !new[] { ".pdf", ".doc", ".docx" }.Contains(Path.GetExtension(file.FileName).ToLowerInvariant()))
            return BadRequest(new { error = "Choose a PDF or Word resume smaller than 20 MB." });
        try
        {
            var json = await _erpNextService.UploadFileAsync(file, "", "", "", isPrivate: true);
            var url = JObject.Parse(json)["message"]?.Value<string>("file_url");
            if (string.IsNullOrWhiteSpace(url)) throw new InvalidOperationException("The upload did not return a file.");
            return Json(new { fileUrl = url, fileName = Path.GetFileName(file.FileName) });
        }
        catch { return StatusCode(502, new { error = "The resume could not be uploaded. Please try again." }); }
    }

    [HttpGet]
    public async Task<IActionResult> ATSCandidateResume(string erpId)
    {
        if (!await ATSAccessAsync(nameof(ATSCandidate))) return StatusCode(403);
        try
        {
            var candidate = await new Erp_Aits.Services.ATSDataService(_erpNextService).CandidateAsync(erpId);
            var path = candidate.ResumeAttachment;
            var file = await _erpNextService.DownloadATSResumeAsync(path);
            return File(file, "application/octet-stream", Path.GetFileName(Uri.UnescapeDataString(path)));
        }
        catch { return StatusCode(502, "This resume is temporarily unavailable. Please try again."); }
    }
}
