//using System;
//using System.Collections.Generic;
//using System.Net.Http;
//using System.Text;
//using System.Threading.Tasks;
//using Newtonsoft.Json;
//using Microsoft.Extensions.Configuration;

//namespace Erp_Aits.Services
//{
//    public class ErpNextService
//    {
//        private readonly HttpClient _httpClient;
//        private readonly string _baseUrl;
//        private readonly IConfiguration _configuration;

//        // Constructor 1: ASP.NET Core Dependency Injection / Typed HttpClient
//        public ErpNextService(HttpClient httpClient, IConfiguration configuration)
//        {
//            _configuration = configuration;

//            _httpClient = httpClient;
//            if (_httpClient.BaseAddress == null && !string.IsNullOrEmpty(_baseUrl))
//            {
//                _httpClient.BaseAddress = new Uri(_baseUrl);
//            }

//            if (!_httpClient.DefaultRequestHeaders.Contains("Authorization"))
//            {
//                _httpClient.DefaultRequestHeaders.Add("Authorization", $"token {apiKey}:{apiSecret}");
//            }
//        }

//        // Constructor 2: Fallback for manual instantiation
//        public ErpNextService(IConfiguration configuration)
//            : this(new HttpClient(), configuration)
//        {
//        }

//        public async Task<string> GetAsync(string url)
//        {
//            var response = await _httpClient.GetAsync(url);
//            string content = await response.Content.ReadAsStringAsync();

//            if (!response.IsSuccessStatusCode)
//            {
//                throw new Exception($"ERPNext returned {(int)response.StatusCode}: {content}");
//            }

//            return content;
//        }

//        //public async Task<string> PostAsync(string url, object payload)
//        //{
//        //    string json = JsonConvert.SerializeObject(payload);
//        //    var content = new StringContent(json, Encoding.UTF8, "application/json");

//        //    var response = await _httpClient.PostAsync(url, content);
//        //    string responseContent = await response.Content.ReadAsStringAsync();

//        //    if (!response.IsSuccessStatusCode)
//        //    {
//        //        throw new Exception($"ERPNext returned {(int)response.StatusCode}: {responseContent}");
//        //    }

//        //    return responseContent;
//        //}


//        public async Task<string> PostAsync(string url, object payload)
//        {
//            // Wrap the payload in a "data" wrapper as required by ERPNext Resource API
//            var wrappedPayload = new { data = payload };
//            string json = JsonConvert.SerializeObject(wrappedPayload);
//            var content = new StringContent(json, Encoding.UTF8, "application/json");

//            var response = await _httpClient.PostAsync(url, content);
//            string responseContent = await response.Content.ReadAsStringAsync();

//            if (!response.IsSuccessStatusCode)
//            {
//                throw new Exception($"ERPNext returned {(int)response.StatusCode}: {responseContent}");
//            }

//            return responseContent;
//        }

//        public async Task<string> PutAsync(string url, object payload)
//        {
//            string json = JsonConvert.SerializeObject(payload);
//            var content = new StringContent(json, Encoding.UTF8, "application/json");

//            var response = await _httpClient.PutAsync(url, content);
//            string responseContent = await response.Content.ReadAsStringAsync();

//            if (!response.IsSuccessStatusCode)
//            {
//                throw new Exception($"ERPNext returned {(int)response.StatusCode}: {responseContent}");
//            }

//            return responseContent;
//        }

//        public async Task<string> DeleteAsync(string url)
//        {
//            var response = await _httpClient.DeleteAsync(url);
//            string content = await response.Content.ReadAsStringAsync();

//            if (!response.IsSuccessStatusCode)
//            {
//                throw new Exception($"ERPNext returned {(int)response.StatusCode}: {content}");
//            }

//            return content;
//        }

//        // Auto-creates missing Link master records in ERPNext
//        public async Task EnsureLinkExistsAsync(string doctype, string value, string fieldName = "name")
//        {
//            if (string.IsNullOrWhiteSpace(value)) return;

//            try
//            {
//                string checkUrl = $"/api/resource/{Uri.EscapeDataString(doctype)}/{Uri.EscapeDataString(value)}";
//                await GetAsync(checkUrl);
//            }
//            catch
//            {
//                try
//                {
//                    var payload = new Dictionary<string, object>();

//                    if (doctype == "Holiday List")
//                    {
//                        payload["holiday_list_name"] = value;
//                        payload["from_date"] = new DateTime(DateTime.Now.Year, 1, 1).ToString("yyyy-MM-dd");
//                        payload["to_date"] = new DateTime(DateTime.Now.Year, 12, 31).ToString("yyyy-MM-dd");
//                        payload["weekly_off"] = "Sunday";

//                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
//                    }
//                    else if (doctype == "Company")
//                    {
//                        string holidayListName = $"Standard Holiday List {DateTime.Now.Year}";
//                        await EnsureLinkExistsAsync("Holiday List", holidayListName, "holiday_list_name");

//                        payload["company_name"] = value;
//                        payload["company_abbr"] = "VCIPL";
//                        payload["default_currency"] = "INR";
//                        payload["country"] = "India";
//                        payload["default_holiday_list"] = holidayListName;

//                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
//                    }
//                    else if (doctype == "Employee")
//                    {
//                        string companyName = "Vinod Cookware India Private Limited - VCIPL";
//                        await EnsureLinkExistsAsync("Company", companyName, "company_name");

//                        string holidayListName = $"Standard Holiday List {DateTime.Now.Year}";
//                        await EnsureLinkExistsAsync("Holiday List", holidayListName, "holiday_list_name");

//                        payload["first_name"] = value;
//                        payload["company"] = companyName;
//                        payload["date_of_joining"] = DateTime.Now.ToString("yyyy-MM-dd");
//                        payload["gender"] = "Male";
//                        payload["date_of_birth"] = "1995-01-01";
//                        payload["status"] = "Active";
//                        payload["holiday_list"] = holidayListName;

//                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
//                    }
//                    else if (doctype == "User")
//                    {
//                        string userEmail = value.Contains("@") ? value : $"{value.ToLower().Replace(" ", ".")}@vcipl.in";
//                        payload["email"] = userEmail;
//                        payload["first_name"] = value.Contains("@") ? value.Split('@')[0] : value;
//                        payload["send_welcome_email"] = 0;
//                        payload["enabled"] = 1;

//                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
//                    }
//                    //    else if (doctype == "Leave Type")
//                    //    {
//                    //        payload["leave_type_name"] = value;
//                    //        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
//                    //    }
//                    //    else
//                    //    {
//                    //        payload[fieldName] = value;
//                    //        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
//                    //    }

//                    //    else if (doctype == "Mode of Payment")
//                    //    {
//                    //        payload["mode_of_payment"] = value;
//                    //        payload["type"] = "Cash"; // Default type requirement for Frappe
//                    //        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
//                    //    }

//                    //}
//                    else if (doctype == "Leave Type")
//                    {
//                        payload["leave_type_name"] = value;
//                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
//                    }
//                    else if (doctype == "Mode of Payment")
//                    {
//                        payload["mode_of_payment"] = value;
//                        payload["type"] = "Cash"; // Default type requirement for Frappe
//                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
//                    }
//                    else
//                    {
//                        payload[fieldName] = value;
//                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
//                    }
//                }
//                catch
//                {
//                    // Ignore on-the-fly creation failures safely
//                }
//            }
//        }
//        //}

//        public async Task<string> GetOrCreateEmployeeIdAsync(string employeeInput, string employeeName)
//        {
//            if (string.IsNullOrWhiteSpace(employeeInput)) return employeeInput;

//            try
//            {
//                string checkUrl = $"/api/resource/Employee/{Uri.EscapeDataString(employeeInput)}";
//                await GetAsync(checkUrl);
//                return employeeInput;
//            }
//            catch
//            {
//                try
//                {
//                    string searchName = string.IsNullOrWhiteSpace(employeeName) ? employeeInput : employeeName;
//                    string filters = Uri.EscapeDataString($"[[\"first_name\",\"=\",\"{searchName}\"]]");
//                    string searchUrl = $"/api/resource/Employee?fields=[\"name\"]&filters={filters}";

//                    string searchResponse = await GetAsync(searchUrl);
//                    dynamic searchParsed = JsonConvert.DeserializeObject(searchResponse);

//                    if (searchParsed.data != null && searchParsed.data.Count > 0)
//                    {
//                        return (string)searchParsed.data[0].name;
//                    }
//                }
//                catch { }

//                try
//                {
//                    string companyName = "Vinod Cookware India Private Limited - VCIPL";
//                    await EnsureLinkExistsAsync("Company", companyName, "company_name");

//                    var payload = new Dictionary<string, object>
//                    {
//                        ["first_name"] = string.IsNullOrWhiteSpace(employeeName) ? employeeInput : employeeName,
//                        ["company"] = companyName,
//                        ["date_of_joining"] = DateTime.Now.ToString("yyyy-MM-dd"),
//                        ["gender"] = "Male",
//                        ["date_of_birth"] = "1995-01-01",
//                        ["status"] = "Active"
//                    };

//                    string createResponse = await PostAsync("/api/resource/Employee", payload);
//                    dynamic createdParsed = JsonConvert.DeserializeObject(createResponse);
//                    return (string)createdParsed.data.name;
//                }
//                catch
//                {
//                    return employeeInput;
//                }
//            }
//        }

//        public async Task EnsureEmployeeHasHolidayListAsync(string employeeId)
//        {
//            if (string.IsNullOrWhiteSpace(employeeId)) return;

//            try
//            {
//                string holidayListName = $"Standard Holiday List {DateTime.Now.Year}";
//                await EnsureLinkExistsAsync("Holiday List", holidayListName, "holiday_list_name");

//                string empJson = await GetAsync($"/api/resource/Employee/{Uri.EscapeDataString(employeeId)}");
//                dynamic parsed = JsonConvert.DeserializeObject(empJson);

//                if (parsed.data != null && (parsed.data.holiday_list == null || string.IsNullOrWhiteSpace((string)parsed.data.holiday_list)))
//                {
//                    var updatePayload = new
//                    {
//                        holiday_list = holidayListName
//                    };

//                    await PutAsync($"/api/resource/Employee/{Uri.EscapeDataString(employeeId)}", updatePayload);
//                }
//            }
//            catch
//            {
//                // Safe fallback if update fails
//            }
//        }

//        public async Task EnsureLeaveAllocationExistsAsync(string employee, string leaveType, string company)
//        {
//            if (string.IsNullOrWhiteSpace(employee) || string.IsNullOrWhiteSpace(leaveType)) return;

//            try
//            {
//                string fields = Uri.EscapeDataString("[\"name\"]");
//                string filters = Uri.EscapeDataString($"[[\"employee\",\"=\",\"{employee}\"],[\"leave_type\",\"=\",\"{leaveType}\"],[\"docstatus\",\"=\",1]]");
//                string checkUrl = $"/api/resource/Leave%20Allocation?fields={fields}&filters={filters}";

//                string response = await GetAsync(checkUrl);
//                dynamic parsed = JsonConvert.DeserializeObject(response);

//                if (parsed.data != null && parsed.data.Count > 0) return;
//            }
//            catch { }

//            try
//            {
//                var allocationPayload = new
//                {
//                    employee = employee,
//                    leave_type = leaveType,
//                    company = string.IsNullOrWhiteSpace(company) ? "Vinod Cookware India Private Limited - VCIPL" : company,
//                    from_date = new DateTime(DateTime.Now.Year, 1, 1).ToString("yyyy-MM-dd"),
//                    to_date = new DateTime(DateTime.Now.Year, 12, 31).ToString("yyyy-MM-dd"),
//                    new_leaves_allocated = 30,
//                    docstatus = 1
//                };

//                await PostAsync("/api/resource/Leave%20Allocation", allocationPayload);
//            }
//            catch (Exception ex) when (ex.Message.Contains("409") || ex.Message.Contains("DuplicateEntryError") || ex.Message.Contains("already exists"))
//            {
//                // Ignore duplicate allocation errors safely
//            }
//        }
//    }
//}





















using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using Erp_Aits.Infrastructure.ErpNext;

namespace Erp_Aits.Services
{
    public class ErpNextService
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private readonly IConfiguration _configuration;
        private readonly bool _isConfigured;
        private readonly string _erpNextCompany;
        private readonly IErpNextAuditLogger? _readAuditLogger;

        // Constructor 1: ASP.NET Core Dependency Injection / Typed HttpClient
        public ErpNextService(HttpClient httpClient, IConfiguration configuration, ErpNextConnectionResolver connectionResolver,
            IErpNextAuditLogger? readAuditLogger = null)
        {
            _configuration = configuration;
            _readAuditLogger = readAuditLogger;
            var connection = connectionResolver.Resolve();
            _baseUrl = connection.BaseUrl;
            string apiKey = connection.ApiKey;
            string apiSecret = connection.ApiSecret;
            _erpNextCompany = connection.ErpNextCompany;

            _httpClient = httpClient;
            //if (_httpClient.BaseAddress == null && !string.IsNullOrEmpty(_baseUrl))
            //{
            //    _httpClient.BaseAddress = new Uri(_baseUrl);
            //}
            _isConfigured = !string.IsNullOrWhiteSpace(_baseUrl)
                && !string.IsNullOrWhiteSpace(apiKey)
                && !string.IsNullOrWhiteSpace(apiSecret);

            // Do not throw during dependency injection.  This keeps API Config
            // reachable when a saved credential can no longer be decrypted.
            // Individual ERPNext calls are guarded by EnsureConfigured instead.
            if (!_isConfigured)
                return;

            if (_httpClient.BaseAddress == null)
            {
                _httpClient.BaseAddress = new Uri(_baseUrl);
            }

            _httpClient.Timeout = TimeSpan.FromSeconds(60);
            if (!_httpClient.DefaultRequestHeaders.Contains("Authorization"))
            {
                _httpClient.DefaultRequestHeaders.Add("Authorization", $"token {apiKey}:{apiSecret}");
            }
        }

        // Constructor 2: Fallback for manual instantiation
        public ErpNextService(IConfiguration configuration, ErpNextConnectionResolver connectionResolver)
            : this(new HttpClient(), configuration, connectionResolver)
        {
        }




        public async Task<string> PostMethodAsync(string url, object payload)
        {
            EnsureConfigured();
            url = ErpNextRequestGuard.RequireRelativeApiPath(url);
            string json = Newtonsoft.Json.JsonConvert.SerializeObject(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            try
            {
                var response = await _httpClient.PostAsync(url, content);
                string responseContent = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    throw ErpNextErrorFormatter.ToException(response.StatusCode, responseContent);
                ValidateCompany(url, responseContent);
                return responseContent;
            }
            catch (ErpNextApiException) { throw; }
            catch (TaskCanceledException ex)
            {
                throw new ErpNextApiException("ERPNext request timed out. Refresh the record to confirm its current status before retrying the action.", null, null, ex);
            }
            catch (HttpRequestException ex)
            {
                throw new ErpNextApiException("Could not connect to ERPNext. Check the ERPNext site and API connection, then refresh before retrying.", null, null, ex);
            }
        }


        //    public async Task<string> PostFormAsync(
        //string url,
        //Dictionary<string, string> formData)
        //    {
        //        var content =
        //            new FormUrlEncodedContent(formData);

        //        var response =
        //            await _httpClient.PostAsync(url, content);

        //        string responseContent =
        //            await response.Content.ReadAsStringAsync();

        //        if (!response.IsSuccessStatusCode)
        //        {
        //            throw new Exception(
        //                $"ERPNext returned {(int)response.StatusCode}: {responseContent}"
        //            );
        //        }

        //        return responseContent;
        //    }


        public async Task<string> PostFormDataAsync(
    string url,
    Dictionary<string, string> formData)
        {
            EnsureConfigured();
            url = ErpNextRequestGuard.RequireRelativeApiPath(url);
            var content = new FormUrlEncodedContent(formData);

            var response = await _httpClient.PostAsync(url, content);

            string responseContent = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw ErpNextErrorFormatter.ToException(response.StatusCode, responseContent);
            }

            ValidateCompany(url, responseContent);
            return responseContent;
        }




        public async Task<string> PostFormUrlEncodedAsync(string url, Dictionary<string, string> formData)
        {
            EnsureConfigured();
            url = ErpNextRequestGuard.RequireRelativeApiPath(url);
            using var content = new FormUrlEncodedContent(formData);

            var response = await _httpClient.PostAsync(url, content);
            string responseContent = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw ErpNextErrorFormatter.ToException(response.StatusCode, responseContent);
            }

            ValidateCompany(url, responseContent);
            return responseContent;
        }












        public async Task<string> PostFormAsync(
    string url,
    Dictionary<string, string> formData)
        {
            EnsureConfigured();
            url = ErpNextRequestGuard.RequireRelativeApiPath(url);
            var content =
                new FormUrlEncodedContent(formData);

            var response =
                await _httpClient.PostAsync(url, content);

            string responseContent =
                await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw ErpNextErrorFormatter.ToException(response.StatusCode, responseContent);
            }

            ValidateCompany(url, responseContent);
            return responseContent;
        }













        public async Task<string> GetAsync(string url)
        {
            EnsureConfigured();
            url = ErpNextRequestGuard.ScopeCompanyListRequest(url, _erpNextCompany);
            string fullUrl = BuildDebugUrl(url);

            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    var response = await _httpClient.GetAsync(url);
                    string content = await response.Content.ReadAsStringAsync();

                    if (!response.IsSuccessStatusCode)
                    {
                        throw ErpNextErrorFormatter.ToException(response.StatusCode, content);
                    }

                    ValidateCompany(url, content);
                    return content;
                }
                catch (HttpRequestException) when (attempt < 3)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt));
                }
                catch (TaskCanceledException) when (attempt < 3)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt));
                }
                catch (HttpRequestException ex)
                {
                    await AuditReadFailureAsync(fullUrl, ex);
                    throw new Exception($"Could not connect to ERPNext. URL: {fullUrl}. Details: {ex.GetBaseException().Message}", ex);
                }
                catch (TaskCanceledException ex)
                {
                    await AuditReadFailureAsync(fullUrl, ex);
                    throw new Exception($"ERPNext request timed out. URL: {fullUrl}. Details: {ex.GetBaseException().Message}", ex);
                }
                catch (Exception ex)
                {
                    await AuditReadFailureAsync(fullUrl, ex);
                    throw;
                }
            }

            throw new InvalidOperationException("ERPNext request retry limit was reached.");
        }

        private async Task AuditReadFailureAsync(string url, Exception error)
        {
            if (_readAuditLogger is null) return;
            var message = error.Message;
            try
            {
                await _readAuditLogger.LogAsync(new ErpNextAuditEntry
                {
                    CorrelationId = Guid.NewGuid().ToString("N"), Method = "GET", Url = url,
                    Status = "Failed", StatusCode = error is ErpNextApiException api ? (int?)api.StatusCode : null,
                    ErrorMessage = message.Length > 1000 ? message[..1000] : message
                });
            }
            catch { /* Diagnostics must not replace the original read failure. */ }
        }


        private string BuildDebugUrl(string url)
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var absoluteUri))
            {
                return absoluteUri.ToString();
            }

            if (_httpClient.BaseAddress == null)
            {
                return url;
            }

            return new Uri(_httpClient.BaseAddress, url).ToString();
        }

        private void EnsureConfigured()
        {
            if (!_isConfigured)
                throw new InvalidOperationException("ERPNext connection is unavailable. Open API Config and save the ERPNext site URL, API key, and API secret again.");
        }

        private void ValidateCompany(string url, string response) =>
            ErpNextRequestGuard.EnsureCompanyBoundary(url, response, _erpNextCompany);

        //public async Task<string> PostAsync(string url, object payload)
        //{
        //    string json = JsonConvert.SerializeObject(payload);
        //    var content = new StringContent(json, Encoding.UTF8, "application/json");

        //    var response = await _httpClient.PostAsync(url, content);
        //    string responseContent = await response.Content.ReadAsStringAsync();

        //    if (!response.IsSuccessStatusCode)
        //    {
        //        throw new Exception($"ERPNext returned {(int)response.StatusCode}: {responseContent}");
        //    }

        //    return responseContent;
        //}


        public async Task<string> PostAsync(string url, object payload)
        {
            EnsureConfigured();
            url = ErpNextRequestGuard.RequireRelativeApiPath(url);
            // Wrap the payload in a "data" wrapper as required by ERPNext Resource API
            var wrappedPayload = new { data = payload };
            string json = JsonConvert.SerializeObject(wrappedPayload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.PostAsync(url, content);
            string responseContent = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw ErpNextErrorFormatter.ToException(response.StatusCode, responseContent);
            }

            ValidateCompany(url, responseContent);
            return responseContent;
        }

        public async Task<byte[]> DownloadATSResumeAsync(string path)
        {
            EnsureConfigured();
            var prefix = path?.StartsWith("/private/files/", StringComparison.Ordinal) == true ? "/private/files/" : "/files/";
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith(prefix, StringComparison.Ordinal))
                throw new InvalidOperationException("Invalid resume path.");
            var name = Uri.UnescapeDataString(path[prefix.Length..]);
            if (name.Length == 0 || name.Contains('/') || name.Contains('\\') || name.Contains("..") || name.Contains('?') || name.Contains('#'))
                throw new InvalidOperationException("Invalid resume path.");
            using var response = await _httpClient.GetAsync(prefix + Uri.EscapeDataString(name), HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            const int limit = 20 * 1024 * 1024;
            if (response.Content.Headers.ContentLength > limit) throw new InvalidOperationException("Resume exceeds the size limit.");
            await using var stream = await response.Content.ReadAsStreamAsync();
            using var output = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer)) > 0)
            {
                if (output.Length + read > limit) throw new InvalidOperationException("Resume exceeds the size limit.");
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }

        public async Task<string> UploadFileAsync(IFormFile file, string doctype, string documentName, string fieldName, bool isPrivate = false)
        {
            EnsureConfigured();
            using var content = new MultipartFormDataContent();
            await using var stream = file.OpenReadStream();
            using var fileContent = new StreamContent(stream);
            fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(file.ContentType ?? "application/octet-stream");
            content.Add(fileContent, "file", file.FileName);
            if (!string.IsNullOrWhiteSpace(doctype)) content.Add(new StringContent(doctype), "doctype");
            if (!string.IsNullOrWhiteSpace(documentName)) content.Add(new StringContent(documentName), "docname");
            // `fieldname` is only applicable when the target DocType has a
            // dedicated attachment/image field.  Master records use ERPNext's
            // regular file attachment relation instead.
            if (!string.IsNullOrWhiteSpace(fieldName))
                content.Add(new StringContent(fieldName), "fieldname");
            content.Add(new StringContent(isPrivate ? "1" : "0"), "is_private");

            var response = await _httpClient.PostAsync("/api/method/upload_file", content);
            var responseContent = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw ErpNextErrorFormatter.ToException(response.StatusCode, responseContent);
            ValidateCompany("/api/method/upload_file", responseContent);
            return responseContent;
        }




       
















        public async Task<string> PostResourceAsync(string doctype, object payload)
        {
            return await SendJsonAsync(
                HttpMethod.Post,
                $"/api/resource/{Uri.EscapeDataString(doctype)}",
                payload);
        }

        public async Task<string> PutResourceAsync(string doctype, string documentName, object payload)
        {
            return await SendJsonAsync(
                HttpMethod.Put,
                $"/api/resource/{Uri.EscapeDataString(doctype)}/{Uri.EscapeDataString(documentName)}",
                payload);
        }

        private async Task<string> SendJsonAsync(HttpMethod method, string url, object payload)
        {
            EnsureConfigured();
            url = ErpNextRequestGuard.RequireRelativeApiPath(url);
            string json = payload is string rawJson ? rawJson : JsonConvert.SerializeObject(payload);
            using var request = new HttpRequestMessage(method, url)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };

            var response = await _httpClient.SendAsync(request);
            string responseContent = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw ErpNextErrorFormatter.ToException(response.StatusCode, responseContent);
            }

            ValidateCompany(url, responseContent);
            return responseContent;
        }

        public async Task<string> PutAsync(string url, object payload)
        {
            EnsureConfigured();
            url = ErpNextRequestGuard.RequireRelativeApiPath(url);
            string json = JsonConvert.SerializeObject(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");

            var response = await _httpClient.PutAsync(url, content);
            string responseContent = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw ErpNextErrorFormatter.ToException(response.StatusCode, responseContent);
            }

            ValidateCompany(url, responseContent);
            return responseContent;
        }

        public async Task<string> DeleteAsync(string url)
        {
            EnsureConfigured();
            url = ErpNextRequestGuard.RequireRelativeApiPath(url);
            var response = await _httpClient.DeleteAsync(url);
            string content = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw ErpNextErrorFormatter.ToException(response.StatusCode, content);
            }

            ValidateCompany(url, content);
            return content;
        }

        // Auto-creates missing Link master records in ERPNext
        public async Task EnsureLinkExistsAsync(string doctype, string value, string fieldName = "name")
        {
            if (string.IsNullOrWhiteSpace(value)) return;

            try
            {
                string checkUrl = $"/api/resource/{Uri.EscapeDataString(doctype)}/{Uri.EscapeDataString(value)}";
                await GetAsync(checkUrl);
            }
            catch
            {
                try
                {
                    var payload = new Dictionary<string, object>();

                    if (doctype == "Holiday List")
                    {
                        payload["holiday_list_name"] = value;
                        payload["from_date"] = new DateTime(DateTime.Now.Year, 1, 1).ToString("yyyy-MM-dd");
                        payload["to_date"] = new DateTime(DateTime.Now.Year, 12, 31).ToString("yyyy-MM-dd");
                        payload["weekly_off"] = "Sunday";

                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
                    }
                    else if (doctype == "Company")
                    {
                        string holidayListName = $"Standard Holiday List {DateTime.Now.Year}";
                        await EnsureLinkExistsAsync("Holiday List", holidayListName, "holiday_list_name");

                        payload["company_name"] = value;
                        payload["company_abbr"] = "VCIPL";
                        payload["default_currency"] = "INR";
                        payload["country"] = "India";
                        payload["default_holiday_list"] = holidayListName;

                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
                    }
                    else if (doctype == "Employee")
                    {
                        string companyName = "Vinod Cookware India Private Limited - VCIPL";
                        await EnsureLinkExistsAsync("Company", companyName, "company_name");

                        string holidayListName = $"Standard Holiday List {DateTime.Now.Year}";
                        await EnsureLinkExistsAsync("Holiday List", holidayListName, "holiday_list_name");

                        payload["first_name"] = value;
                        payload["company"] = companyName;
                        payload["date_of_joining"] = DateTime.Now.ToString("yyyy-MM-dd");
                        payload["gender"] = "Male";
                        payload["date_of_birth"] = "1995-01-01";
                        payload["status"] = "Active";
                        payload["holiday_list"] = holidayListName;

                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
                    }
                    else if (doctype == "User")
                    {
                        string userEmail = value.Contains("@") ? value : $"{value.ToLower().Replace(" ", ".")}@vcipl.in";
                        payload["email"] = userEmail;
                        payload["first_name"] = value.Contains("@") ? value.Split('@')[0] : value;
                        payload["send_welcome_email"] = 0;
                        payload["enabled"] = 1;

                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
                    }
                    //    else if (doctype == "Leave Type")
                    //    {
                    //        payload["leave_type_name"] = value;
                    //        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
                    //    }
                    //    else
                    //    {
                    //        payload[fieldName] = value;
                    //        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
                    //    }

                    //    else if (doctype == "Mode of Payment")
                    //    {
                    //        payload["mode_of_payment"] = value;
                    //        payload["type"] = "Cash"; // Default type requirement for Frappe
                    //        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
                    //    }

                    //}
                    else if (doctype == "Leave Type")
                    {
                        payload["leave_type_name"] = value;
                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
                    }
                    else if (doctype == "Mode of Payment")
                    {
                        payload["mode_of_payment"] = value;
                        payload["type"] = "Cash"; // Default type requirement for Frappe
                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
                    }
                    else
                    {
                        payload[fieldName] = value;
                        await PostAsync($"/api/resource/{Uri.EscapeDataString(doctype)}", payload);
                    }
                }
                catch
                {
                    // Ignore on-the-fly creation failures safely
                }
            }
        }
        //}

        public async Task<string> GetOrCreateEmployeeIdAsync(string employeeInput, string employeeName)
        {
            if (string.IsNullOrWhiteSpace(employeeInput)) return employeeInput;

            try
            {
                string checkUrl = $"/api/resource/Employee/{Uri.EscapeDataString(employeeInput)}";
                await GetAsync(checkUrl);
                return employeeInput;
            }
            catch
            {
                try
                {
                    string searchName = string.IsNullOrWhiteSpace(employeeName) ? employeeInput : employeeName;
                    string filters = Uri.EscapeDataString($"[[\"first_name\",\"=\",\"{searchName}\"]]");
                    string searchUrl = $"/api/resource/Employee?fields=[\"name\"]&filters={filters}";

                    string searchResponse = await GetAsync(searchUrl);
                    dynamic searchParsed = JsonConvert.DeserializeObject(searchResponse);

                    if (searchParsed.data != null && searchParsed.data.Count > 0)
                    {
                        return (string)searchParsed.data[0].name;
                    }
                }
                catch { }

                try
                {
                    string companyName = "Vinod Cookware India Private Limited - VCIPL";
                    await EnsureLinkExistsAsync("Company", companyName, "company_name");

                    var payload = new Dictionary<string, object>
                    {
                        ["first_name"] = string.IsNullOrWhiteSpace(employeeName) ? employeeInput : employeeName,
                        ["company"] = companyName,
                        ["date_of_joining"] = DateTime.Now.ToString("yyyy-MM-dd"),
                        ["gender"] = "Male",
                        ["date_of_birth"] = "1995-01-01",
                        ["status"] = "Active"
                    };

                    string createResponse = await PostAsync("/api/resource/Employee", payload);
                    dynamic createdParsed = JsonConvert.DeserializeObject(createResponse);
                    return (string)createdParsed.data.name;
                }
                catch
                {
                    return employeeInput;
                }
            }
        }

        public async Task EnsureEmployeeHasHolidayListAsync(string employeeId)
        {
            if (string.IsNullOrWhiteSpace(employeeId)) return;

            try
            {
                string holidayListName = $"Standard Holiday List {DateTime.Now.Year}";
                await EnsureLinkExistsAsync("Holiday List", holidayListName, "holiday_list_name");

                string empJson = await GetAsync($"/api/resource/Employee/{Uri.EscapeDataString(employeeId)}");
                dynamic parsed = JsonConvert.DeserializeObject(empJson);

                if (parsed.data != null && (parsed.data.holiday_list == null || string.IsNullOrWhiteSpace((string)parsed.data.holiday_list)))
                {
                    var updatePayload = new
                    {
                        holiday_list = holidayListName
                    };

                    await PutAsync($"/api/resource/Employee/{Uri.EscapeDataString(employeeId)}", updatePayload);
                }
            }
            catch
            {
                // Safe fallback if update fails
            }
        }

        public async Task EnsureLeaveAllocationExistsAsync(string employee, string leaveType, string company)
        {
            if (string.IsNullOrWhiteSpace(employee) || string.IsNullOrWhiteSpace(leaveType)) return;

            try
            {
                string fields = Uri.EscapeDataString("[\"name\"]");
                string filters = Uri.EscapeDataString($"[[\"employee\",\"=\",\"{employee}\"],[\"leave_type\",\"=\",\"{leaveType}\"],[\"docstatus\",\"=\",1]]");
                string checkUrl = $"/api/resource/Leave%20Allocation?fields={fields}&filters={filters}";

                string response = await GetAsync(checkUrl);
                dynamic parsed = JsonConvert.DeserializeObject(response);

                if (parsed.data != null && parsed.data.Count > 0) return;
            }
            catch { }

            try
            {
                var allocationPayload = new
                {
                    employee = employee,
                    leave_type = leaveType,
                    company = string.IsNullOrWhiteSpace(company) ? "Vinod Cookware India Private Limited - VCIPL" : company,
                    from_date = new DateTime(DateTime.Now.Year, 1, 1).ToString("yyyy-MM-dd"),
                    to_date = new DateTime(DateTime.Now.Year, 12, 31).ToString("yyyy-MM-dd"),
                    new_leaves_allocated = 30,
                    docstatus = 1
                };

                await PostAsync("/api/resource/Leave%20Allocation", allocationPayload);
            }
            catch (Exception ex) when (ex.Message.Contains("409") || ex.Message.Contains("DuplicateEntryError") || ex.Message.Contains("already exists"))
            {
                // Ignore duplicate allocation errors safely
            }
        }
    }
}
