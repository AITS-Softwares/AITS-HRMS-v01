namespace Erp_Aits.Models
{
    public class ErpNextApiConfigurationViewModel
    {
        public string ConnectionName { get; set; } = "Primary ERPNext";
        public string SiteUrl { get; set; } = string.Empty;
        public string ErpNextCompany { get; set; } = string.Empty;
        public string ApiKey { get; set; } = string.Empty;
        public string ApiSecret { get; set; } = string.Empty;
        public bool HasSavedApiKey { get; set; }
        public bool HasSavedApiSecret { get; set; }
        public bool IsVerified { get; set; }
        public DateTime? LastTestedAt { get; set; }
        public string? LastTestedUser { get; set; }
    }
}
