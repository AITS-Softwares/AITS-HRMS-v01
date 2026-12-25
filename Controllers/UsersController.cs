using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Controllers
{
    public class UsersController : Controller
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<UsersController> _logger;
        private readonly ErpNextService _erpNextService;

        public UsersController(IConfiguration configuration, ILogger<UsersController> logger, ErpNextService erpNextService)
        {
            _configuration = configuration;
            _logger = logger;
            _erpNextService = erpNextService;
        }

        private string GetConnectionString()
        {
            return _configuration.GetConnectionString("DefaultConnection");
        }

        private string HashPassword(string password)
        {
            string salt = _configuration["AppSettings:Salt"] ?? "DefaultSalt";
            using (SHA256 sha256 = SHA256.Create())
            {
                string saltedPassword = password + salt;
                byte[] bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(saltedPassword));
                return Convert.ToBase64String(bytes);
            }
        }

        private string GetCurrentUser()
        {
            return HttpContext.Session.GetString("CompanyName") ?? "System";
        }

        private int? GetCompanyId()
        {
            var companyId = HttpContext.Session.GetString("CompanyId");
            if (!string.IsNullOrEmpty(companyId))
            {
                return Convert.ToInt32(companyId);
            }
            return null;
        }

        // ============================================================
        // INDEX - List all users
        // ============================================================
        public IActionResult Index(UserSearchModel searchModel)
        {
            try
            {
                ViewData["Title"] = "Users";
                ViewData["Module"] = "Administration";
                ViewData["Icon"] = "users-gear";

                var users = GetUsers(searchModel);

                var viewModel = new UserViewModel
                {
                    User = new User(),
                    RoleList = GetRoles()
                };

                ViewBag.Users = users;
                ViewBag.SearchModel = searchModel;

                return View(viewModel);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in Index action");
                TempData["Error"] = "Error loading users. Please try again.";
                return View(new UserViewModel());
            }
        }

        // ============================================================
        // DETAILS - View single user
        // ============================================================
        public IActionResult Details(int id)
        {
            try
            {
                ViewData["Title"] = "User Details";
                ViewData["Module"] = "Administration";
                ViewData["Icon"] = "user";

                var user = GetUserById(id);
                if (user == null)
                {
                    TempData["Error"] = "User not found.";
                    return RedirectToAction(nameof(Index));
                }

                return View(user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error in Details action for ID: {id}");
                TempData["Error"] = "Error loading user details.";
                return RedirectToAction(nameof(Index));
            }
        }

        // ============================================================
        // CREATE - GET
        // ============================================================
        public async Task<IActionResult> Create(int? employeeId = null)
        {
            try
            {
                ViewData["Title"] = "Create User";
                ViewData["Module"] = "Administration";
                ViewData["Icon"] = "user-plus";

                var viewModel = new UserViewModel
                {
                    User = new User
                    {
                        IsActive = true,
                        OnLeave = false,
                        Role = "User"
                    },
                    RoleList = GetRoles()
                };

                if (employeeId.HasValue)
                {
                    if (!CanManageEmployeeUsers()) return StatusCode(403);
                    var employee = new EmployeeService(GetConnectionString()).GetById(employeeId.Value);
                    if (employee == null) return NotFound();
                    var companyId = GetCompanyId() ?? throw new InvalidOperationException("Sign in as the company administrator to create employee app access.");
                    var accessStore = new EmployeeAppAccessStore(_configuration);
                    accessStore.CheckCompany(employee, companyId);
                    var linked = accessStore.Get(employee.Id, companyId);
                    if (linked != null)
                    {
                        TempData["Error"] = "This employee already has app access. Manage the account under Users.";
                        return RedirectToAction(nameof(Edit), new { id = linked.UserId });
                    }
                    if (string.IsNullOrWhiteSpace(employee.ErpNextId) || string.IsNullOrWhiteSpace(employee.UserId))
                        throw new InvalidOperationException("Save the employee with an ERPNext User ID before creating app access.");

                    var employeeJson = JObject.Parse(await _erpNextService.GetAsync("/api/resource/Employee/" + Uri.EscapeDataString(employee.ErpNextId)))["data"] as JObject;
                    if (!string.Equals(employeeJson?.Value<string>("user_id"), employee.UserId, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(employeeJson?.Value<string>("company"), employee.Company, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("The employee’s ERPNext User ID or company has changed. Refresh and save the employee first.");
                    var erpUser = JObject.Parse(await _erpNextService.GetAsync("/api/resource/User/" + Uri.EscapeDataString(employee.UserId)))["data"] as JObject;
                    var email = erpUser?.Value<string>("email") ?? employee.UserId;
                    if (erpUser?.Value<int?>("enabled") != 1 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
                        throw new InvalidOperationException("The selected ERPNext account is disabled or has no valid email address.");

                    viewModel.EmployeeId = employee.Id;
                    viewModel.EmployeeErpNextId = employee.ErpNextId;
                    viewModel.EmployeeErpUserId = employee.UserId;
                    viewModel.User.Name = employee.FullName;
                    viewModel.User.Email = email;
                    ViewBag.EmployeeCode = employee.EmployeeCode;
                }

                return View(viewModel);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in Create GET action");
                TempData[employeeId.HasValue ? "ErpNextError" : "Error"] = employeeId.HasValue ? ex.Message : "Error loading create form.";
                return employeeId.HasValue
                    ? RedirectToAction("EditEmployee", "HR", new { id = employeeId.Value })
                    : RedirectToAction(nameof(Index));
            }
        }

        // ============================================================
        // CREATE - POST
        // ============================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(UserViewModel viewModel)
        {
            if (viewModel.EmployeeId.HasValue)
                return await CreateEmployeeAppUser(viewModel);

            try
            {
                if (ModelState.IsValid)
                {
                    // Check if email already exists
                    if (EmailExists(viewModel.User.Email))
                    {
                        ModelState.AddModelError("User.Email", "Email is already registered.");
                        viewModel.RoleList = GetRoles();
                        return View(viewModel);
                    }

                    using (SqlConnection conn = new SqlConnection(GetConnectionString()))
                    {
                        conn.Open();
                        using var transaction = conn.BeginTransaction(IsolationLevel.Serializable);
                        var companyId = GetCompanyId() ?? throw new InvalidOperationException("A company context is required.");
                        CompanyUserCapacityService.AssertCanCreate(conn, transaction, companyId);
                        using (var duplicate = new SqlCommand("SELECT COUNT(*) FROM Users WITH (UPDLOCK,HOLDLOCK) WHERE LOWER(Email)=LOWER(@Email) AND IsDeleted=0", conn, transaction))
                        {
                            duplicate.Parameters.AddWithValue("@Email", viewModel.User.Email);
                            if (Convert.ToInt32(duplicate.ExecuteScalar()) > 0)
                                throw new InvalidOperationException("Email is already registered.");
                        }
                        string query = @"INSERT INTO Users (
                            Name, Email, PasswordHash, Role, IsActive, OnLeave,
                            CreatedBy, CompanyId
                        ) VALUES (
                            @Name, @Email, @PasswordHash, @Role, @IsActive, @OnLeave,
                            @CreatedBy, @CompanyId
                        );
                        SELECT SCOPE_IDENTITY();";

                        using (SqlCommand cmd = new SqlCommand(query, conn, transaction))
                        {
                            var user = viewModel.User;
                            string passwordHash = HashPassword(user.Password);

                            cmd.Parameters.AddWithValue("@Name", user.Name);
                            cmd.Parameters.AddWithValue("@Email", user.Email);
                            cmd.Parameters.AddWithValue("@PasswordHash", passwordHash);
                            cmd.Parameters.AddWithValue("@Role", user.Role);
                            cmd.Parameters.AddWithValue("@IsActive", user.IsActive);
                            cmd.Parameters.AddWithValue("@OnLeave", user.OnLeave);
                            cmd.Parameters.AddWithValue("@CreatedBy", GetCurrentUser());
                            cmd.Parameters.AddWithValue("@CompanyId", companyId);

                            int newId = Convert.ToInt32(cmd.ExecuteScalar());

                            if (newId > 0)
                            {
                                transaction.Commit();
                                TempData["Success"] = "User created successfully!";
                                return RedirectToAction(nameof(Index));
                            }
                            else
                            {
                                ModelState.AddModelError("", "Failed to create user. Please try again.");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in Create POST action");
                ModelState.AddModelError("", ex is InvalidOperationException ? ex.Message : "An error occurred while creating the user.");
            }

            viewModel.RoleList = GetRoles();
            return View(viewModel);
        }

        private bool CanManageEmployeeUsers() => GetCompanyId().HasValue
            && (HttpContext.Session.GetString("LoginType") == "Company" || HttpContext.Session.GetString("UserRole") == "Admin");

        private async Task<IActionResult> CreateEmployeeAppUser(UserViewModel viewModel)
        {
            if (!CanManageEmployeeUsers()) return StatusCode(403);
            var employee = new EmployeeService(GetConnectionString()).GetById(viewModel.EmployeeId!.Value);
            if (employee == null) return NotFound();
            var employeeId = viewModel.EmployeeId.Value;
            try
            {
                var companyId = GetCompanyId() ?? throw new InvalidOperationException("Sign in as the company administrator to create employee app access.");
                var store = new EmployeeAppAccessStore(_configuration);
                store.CheckCompany(employee, companyId);
                if (!ModelState.IsValid) throw new InvalidOperationException("Complete the required user details and enter matching passwords of at least 6 characters.");
                if (string.IsNullOrEmpty(viewModel.User.Password) || viewModel.User.Password.Length < 6 || viewModel.User.Password.Length > 100)
                    throw new InvalidOperationException("Use a password between 6 and 100 characters.");
                if (string.IsNullOrWhiteSpace(employee.ErpNextId) || string.IsNullOrWhiteSpace(employee.UserId)
                    || !string.Equals(viewModel.EmployeeErpNextId, employee.ErpNextId, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(viewModel.EmployeeErpUserId, employee.UserId, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The employee’s ERPNext link changed. Return to the employee page and reopen Create User.");

                var employeeJson = JObject.Parse(await _erpNextService.GetAsync("/api/resource/Employee/" + Uri.EscapeDataString(employee.ErpNextId)))["data"] as JObject;
                if (!string.Equals(employeeJson?.Value<string>("user_id"), employee.UserId, StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(employeeJson?.Value<string>("company"), employee.Company, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The employee’s ERPNext User ID or company has changed. Refresh and save the employee first.");
                var erpUser = JObject.Parse(await _erpNextService.GetAsync("/api/resource/User/" + Uri.EscapeDataString(employee.UserId)))["data"] as JObject;
                var email = erpUser?.Value<string>("email") ?? employee.UserId;
                if (erpUser?.Value<int?>("enabled") != 1 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
                    throw new InvalidOperationException("The selected ERPNext account is disabled or has no valid email address.");
                if (!string.Equals(viewModel.User.Email, email, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The login email must match the linked ERPNext account.");

                store.Create(employee, companyId, employee.UserId, email, viewModel.User.Password, viewModel.User.Role,
                    HttpContext.Session.GetString("UserEmail") ?? HttpContext.Session.GetString("Email") ?? "Company admin",
                    viewModel.User.IsActive, viewModel.User.OnLeave);
                TempData["Success"] = $"App user created for {employee.FullName} and linked to {employee.EmployeeCode}.";
                return RedirectToAction("EditEmployee", "HR", new { id = employee.Id });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not create employee app user for employee {EmployeeId}.", employeeId);
                ModelState.AddModelError(string.Empty, ex.Message);
                viewModel.EmployeeErpNextId = employee.ErpNextId;
                viewModel.EmployeeErpUserId = employee.UserId;
                viewModel.User.Name = employee.FullName;
                viewModel.RoleList = GetRoles();
                ViewBag.EmployeeCode = employee.EmployeeCode;
                ViewData["Title"] = "Create Employee User";
                return View("Create", viewModel);
            }
        }

        // ============================================================
        // EDIT - GET
        // ============================================================
        public IActionResult Edit(int id)
        {
            try
            {
                ViewData["Title"] = "Edit User";
                ViewData["Module"] = "Administration";
                ViewData["Icon"] = "user-edit";

                var user = GetUserById(id);
                if (user == null)
                {
                    TempData["Error"] = "User not found.";
                    return RedirectToAction(nameof(Index));
                }

                // Clear password for security
                user.Password = string.Empty;
                user.ConfirmPassword = string.Empty;

                var viewModel = new UserViewModel
                {
                    User = user,
                    RoleList = GetRoles()
                };

                return View(viewModel);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error in Edit GET action for ID: {id}");
                TempData["Error"] = "Error loading edit form.";
                return RedirectToAction(nameof(Index));
            }
        }

        // ============================================================
        // EDIT - POST
        // ============================================================
        // ============================================================
        // EDIT - POST
        // ============================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Edit(int id, UserViewModel viewModel)
        {
            try
            {
                if (id != viewModel.User.Id)
                {
                    return NotFound();
                }

                // ============================================================
                // IMPORTANT: Remove password validation from ModelState
                // ============================================================
                ModelState.Remove("User.Password");
                ModelState.Remove("User.ConfirmPassword");

                if (!string.IsNullOrEmpty(viewModel.User.Password) || !string.IsNullOrEmpty(viewModel.User.ConfirmPassword))
                {
                    if (string.IsNullOrEmpty(viewModel.User.Password) || viewModel.User.Password.Length < 6 || viewModel.User.Password.Length > 100)
                        ModelState.AddModelError("User.Password", "Use a password between 6 and 100 characters.");
                    if (viewModel.User.Password != viewModel.User.ConfirmPassword)
                        ModelState.AddModelError("User.ConfirmPassword", "Passwords do not match.");
                }

                // Also remove any validation errors for password fields

                // Check if ModelState is valid (excluding password)
                if (ModelState.IsValid)
                {
                    using (SqlConnection conn = new SqlConnection(GetConnectionString()))
                    {
                        // Check if email already exists (excluding current user)
                        if (EmailExists(viewModel.User.Email, id))
                        {
                            ModelState.AddModelError("User.Email", "Email is already registered.");
                            viewModel.RoleList = GetRoles();
                            return View(viewModel);
                        }

                        // Build update query - only update password if provided
                        string query = @"UPDATE Users SET
                            Name = @Name,
                            Email = @Email,
                            Role = @Role,
                            IsActive = @IsActive,
                            OnLeave = @OnLeave,
                            ModifiedDate = GETDATE(),
                            ModifiedBy = @ModifiedBy";

                        // Add password update only if password is provided
                        if (!string.IsNullOrEmpty(viewModel.User.Password))
                        {
                            query += ", PasswordHash = @PasswordHash";
                        }

                        query += " WHERE Id = @Id AND CompanyId = @CompanyId";

                        using (SqlCommand cmd = new SqlCommand(query, conn))
                        {
                            var user = viewModel.User;

                            cmd.Parameters.AddWithValue("@Id", id);
                            cmd.Parameters.AddWithValue("@CompanyId", GetCompanyId()!.Value);
                            cmd.Parameters.AddWithValue("@Name", user.Name);
                            cmd.Parameters.AddWithValue("@Email", user.Email);
                            cmd.Parameters.AddWithValue("@Role", user.Role);
                            cmd.Parameters.AddWithValue("@IsActive", user.IsActive);
                            cmd.Parameters.AddWithValue("@OnLeave", user.OnLeave);
                            cmd.Parameters.AddWithValue("@ModifiedBy", GetCurrentUser());

                            // Only add password parameter if provided
                            if (!string.IsNullOrEmpty(user.Password))
                            {
                                string passwordHash = HashPassword(user.Password);
                                cmd.Parameters.AddWithValue("@PasswordHash", passwordHash);
                            }

                            conn.Open();
                            int rowsAffected = cmd.ExecuteNonQuery();

                            if (rowsAffected > 0)
                            {
                                TempData["Success"] = "User updated successfully!";
                                return RedirectToAction(nameof(Index));
                            }
                            else
                            {
                                ModelState.AddModelError("", "Failed to update user. No changes were made.");
                            }
                        }
                    }
                }
                else
                {
                    // Log validation errors for debugging
                    var errors = ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage);
                    _logger.LogWarning($"Validation errors: {string.Join(", ", errors)}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error in Edit POST action for ID: {id}");
                ModelState.AddModelError("", "An error occurred while updating the user.");
            }

            viewModel.RoleList = GetRoles();
            return View(viewModel);
        }
        // ============================================================
        // DELETE - GET (Confirmation)
        // ============================================================
        public IActionResult Delete(int id)
        {
            try
            {
                ViewData["Title"] = "Delete User";
                ViewData["Module"] = "Administration";
                ViewData["Icon"] = "user-slash";

                var user = GetUserById(id);
                if (user == null)
                {
                    TempData["Error"] = "User not found.";
                    return RedirectToAction(nameof(Index));
                }

                return View(user);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error in Delete GET action for ID: {id}");
                TempData["Error"] = "Error loading delete confirmation.";
                return RedirectToAction(nameof(Index));
            }
        }

        // ============================================================
        // DELETE - POST (Confirm)
        // ============================================================
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public IActionResult DeleteConfirmed(int id)
        {
            try
            {
                using (SqlConnection conn = new SqlConnection(GetConnectionString()))
                {
                    string query = @"UPDATE Users SET 
                                    IsDeleted = 1, 
                                    IsActive = 0,
                                    ModifiedDate = GETDATE(),
                                    ModifiedBy = @ModifiedBy 
                                    WHERE Id = @Id AND CompanyId = @CompanyId";

                    using (SqlCommand cmd = new SqlCommand(query, conn))
                    {
                        cmd.Parameters.AddWithValue("@Id", id);
                        cmd.Parameters.AddWithValue("@CompanyId", GetCompanyId()!.Value);
                        cmd.Parameters.AddWithValue("@ModifiedBy", GetCurrentUser());

                        conn.Open();
                        int rowsAffected = cmd.ExecuteNonQuery();

                        if (rowsAffected > 0)
                        {
                            TempData["Success"] = "User deleted successfully!";
                        }
                        else
                        {
                            TempData["Error"] = "Failed to delete user.";
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error in Delete POST action for ID: {id}");
                TempData["Error"] = "An error occurred while deleting the user.";
            }

            return RedirectToAction(nameof(Index));
        }

        // ============================================================
        // TOGGLE ACTIVE STATUS - AJAX
        // ============================================================
        [HttpPost]
        public IActionResult ToggleActive(int id)
        {
            try
            {
                using (SqlConnection conn = new SqlConnection(GetConnectionString()))
                {
                    string query = @"UPDATE Users SET 
                                    IsActive = ~IsActive,
                                    ModifiedDate = GETDATE(),
                                    ModifiedBy = @ModifiedBy 
                                    WHERE Id = @Id AND CompanyId = @CompanyId";

                    using (SqlCommand cmd = new SqlCommand(query, conn))
                    {
                        cmd.Parameters.AddWithValue("@Id", id);
                        cmd.Parameters.AddWithValue("@CompanyId", GetCompanyId()!.Value);
                        cmd.Parameters.AddWithValue("@ModifiedBy", GetCurrentUser());

                        conn.Open();
                        int rowsAffected = cmd.ExecuteNonQuery();

                        if (rowsAffected > 0)
                        {
                            return Json(new { success = true, message = "Status updated successfully!" });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error in ToggleActive action for ID: {id}");
                return Json(new { success = false, message = "Error updating status." });
            }

            return Json(new { success = false, message = "Failed to update status." });
        }

        // ============================================================
        // TOGGLE LEAVE STATUS - AJAX
        // ============================================================
        [HttpPost]
        public IActionResult ToggleLeave(int id)
        {
            try
            {
                using (SqlConnection conn = new SqlConnection(GetConnectionString()))
                {
                    string query = @"UPDATE Users SET 
                                    OnLeave = ~OnLeave,
                                    ModifiedDate = GETDATE(),
                                    ModifiedBy = @ModifiedBy 
                                    WHERE Id = @Id AND CompanyId = @CompanyId";

                    using (SqlCommand cmd = new SqlCommand(query, conn))
                    {
                        cmd.Parameters.AddWithValue("@Id", id);
                        cmd.Parameters.AddWithValue("@CompanyId", GetCompanyId()!.Value);
                        cmd.Parameters.AddWithValue("@ModifiedBy", GetCurrentUser());

                        conn.Open();
                        int rowsAffected = cmd.ExecuteNonQuery();

                        if (rowsAffected > 0)
                        {
                            return Json(new { success = true, message = "Leave status updated successfully!" });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error in ToggleLeave action for ID: {id}");
                return Json(new { success = false, message = "Error updating leave status." });
            }

            return Json(new { success = false, message = "Failed to update leave status." });
        }

        // ============================================================
        // HELPER METHODS
        // ============================================================

        private List<User> GetUsers(UserSearchModel search = null)
        {
            var users = new List<User>();

            using (SqlConnection conn = new SqlConnection(GetConnectionString()))
            {
                string query = "SELECT * FROM Users WHERE IsDeleted = 0 AND CompanyId = @CompanyId";

                if (search != null)
                {
                    var conditions = new List<string>();

                    if (!string.IsNullOrEmpty(search.SearchTerm))
                    {
                        conditions.Add("(Name LIKE @SearchTerm OR Email LIKE @SearchTerm)");
                    }
                    if (!string.IsNullOrEmpty(search.Role))
                    {
                        conditions.Add("Role = @Role");
                    }
                    if (search.IsActive.HasValue)
                    {
                        conditions.Add("IsActive = @IsActive");
                    }
                    if (search.OnLeave.HasValue)
                    {
                        conditions.Add("OnLeave = @OnLeave");
                    }

                    if (conditions.Any())
                    {
                        query += " AND " + string.Join(" AND ", conditions);
                    }
                }

                query += " ORDER BY Name ASC";

                using (SqlCommand cmd = new SqlCommand(query, conn))
                {
                    cmd.Parameters.AddWithValue("@CompanyId", GetCompanyId()!.Value);
                    if (search != null)
                    {
                        if (!string.IsNullOrEmpty(search.SearchTerm))
                        {
                            cmd.Parameters.AddWithValue("@SearchTerm", $"%{search.SearchTerm}%");
                        }
                        if (!string.IsNullOrEmpty(search.Role))
                        {
                            cmd.Parameters.AddWithValue("@Role", search.Role);
                        }
                        if (search.IsActive.HasValue)
                        {
                            cmd.Parameters.AddWithValue("@IsActive", search.IsActive.Value);
                        }
                        if (search.OnLeave.HasValue)
                        {
                            cmd.Parameters.AddWithValue("@OnLeave", search.OnLeave.Value);
                        }
                    }

                    conn.Open();
                    using (SqlDataReader reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            users.Add(MapDataReaderToUser(reader));
                        }
                    }
                }
            }

            return users;
        }

        private User? GetUserById(int id)
        {
            using (SqlConnection conn = new SqlConnection(GetConnectionString()))
            {
                string query = "SELECT * FROM Users WHERE Id = @Id AND CompanyId = @CompanyId AND IsDeleted = 0";
                using (SqlCommand cmd = new SqlCommand(query, conn))
                {
                    cmd.Parameters.AddWithValue("@Id", id);
                    cmd.Parameters.AddWithValue("@CompanyId", GetCompanyId()!.Value);
                    conn.Open();

                    using (SqlDataReader reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            return MapDataReaderToUser(reader);
                        }
                    }
                }
            }
            return null;
        }

        private User MapDataReaderToUser(SqlDataReader reader)
        {
            return new User
            {
                Id = Convert.ToInt32(reader["Id"]),
                Name = reader["Name"]?.ToString() ?? string.Empty,
                Email = reader["Email"]?.ToString() ?? string.Empty,
                PasswordHash = reader["PasswordHash"]?.ToString(),
                Role = reader["Role"]?.ToString() ?? "User",
                IsActive = Convert.ToBoolean(reader["IsActive"]),
                OnLeave = Convert.ToBoolean(reader["OnLeave"]),
                CreatedDate = Convert.ToDateTime(reader["CreatedDate"]),
                CreatedBy = reader["CreatedBy"]?.ToString(),
                ModifiedDate = reader["ModifiedDate"] != DBNull.Value ? Convert.ToDateTime(reader["ModifiedDate"]) : null,
                ModifiedBy = reader["ModifiedBy"]?.ToString(),
                IsDeleted = Convert.ToBoolean(reader["IsDeleted"]),
                CompanyId = reader["CompanyId"] != DBNull.Value ? Convert.ToInt32(reader["CompanyId"]) : null
            };
        }

        private bool EmailExists(string email, int? excludeId = null)
        {
            using (SqlConnection conn = new SqlConnection(GetConnectionString()))
            {
                string query = "SELECT COUNT(*) FROM Users WHERE Email = @Email AND CompanyId = @CompanyId AND IsDeleted = 0";
                if (excludeId.HasValue)
                {
                    query += " AND Id != @ExcludeId";
                }

                using (SqlCommand cmd = new SqlCommand(query, conn))
                {
                    cmd.Parameters.AddWithValue("@Email", email);
                    cmd.Parameters.AddWithValue("@CompanyId", GetCompanyId()!.Value);
                    if (excludeId.HasValue)
                    {
                        cmd.Parameters.AddWithValue("@ExcludeId", excludeId.Value);
                    }

                    conn.Open();
                    int count = Convert.ToInt32(cmd.ExecuteScalar());
                    return count > 0;
                }
            }
        }

        private List<string> GetRoles()
        {
            return new List<string> { "Admin", "Manager", "User", "Viewer" };
        }
    }
}
