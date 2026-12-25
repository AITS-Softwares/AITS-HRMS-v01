namespace Erp_Aits.Models;

public sealed record ErpConnectionsContext(
    string Doctype,
    string Name,
    string Controller,
    string Action,
    string Session,
    DateTime ExpiresUtc,
    int CompanyId,
    long AuthorizationRevision,
    long ConfigurationRevision,
    string ErpNextCompany);
public sealed record ErpConnectionsTarget(string Token, string Doctype, string Name, bool BaselineConnections);
public sealed class ErpConnectionsDefinition
{
    public string Doctype { get; set; } = "";
    public string[] Aliases { get; set; } = [];
    public string? Table { get; set; }
    public bool BaselineConnections { get; set; }
    public string Source { get; set; } = "";
}
public sealed record ErpConnectionPage(ErpConnectionsDefinition Definition, string Controller, string ListAction,
    string? DetailsAction, string? DetailsParameter, bool IntegerId, string? CreateAction, string[] ListParameters);
public sealed record ConnectedRecords(ErpConnectionsContext Source, ErpConnectionPage Page, Newtonsoft.Json.Linq.JArray Rows);
