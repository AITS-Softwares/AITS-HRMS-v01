using System;
using System.Collections.Generic;

namespace Erp_Aits.Models
{
    public class BulkAttendanceRequest
    {
        public string EmployeeCode { get; set; } = string.Empty;
        public string Status { get; set; } = "Present";
        public bool ExcludeHolidays { get; set; }
        public List<DateTime> SelectedDates { get; set; } = new();
    }
}
