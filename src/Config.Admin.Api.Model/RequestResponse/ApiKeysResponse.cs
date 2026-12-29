namespace pote.Config.Admin.Api.Model.RequestResponse;

/// <summary>Answer of <c>GET ApiKeys</c>: no key and no part of a key.</summary>
public class ApiKeysResponse
{
    public List<ApiKeyItem> Keys { get; set; } = new();
}

/// <summary>A stored API key without the key. A change or a delete sends the version back.</summary>
public class ApiKeyItem
{
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
}
