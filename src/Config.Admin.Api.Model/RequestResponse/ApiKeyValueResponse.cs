namespace pote.Config.Admin.Api.Model.RequestResponse;

/// <summary>Answer of <c>POST ApiKeys/show</c> and <c>POST ApiKeys/copy</c>.</summary>
public class ApiKeyValueResponse
{
    public string Key { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
}
