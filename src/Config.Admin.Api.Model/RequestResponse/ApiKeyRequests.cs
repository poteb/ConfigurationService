namespace pote.Config.Admin.Api.Model.RequestResponse;

/// <summary>Body of <c>POST ApiKeys/show</c> and <c>POST ApiKeys/copy</c>.</summary>
public class ApiKeyNameRequest
{
    public string Name { get; set; } = string.Empty;
}

/// <summary>Body of <c>POST ApiKeys/add</c>.</summary>
public class AddApiKeyRequest
{
    public string Name { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
}

/// <summary>Body of <c>POST ApiKeys/change</c>. The name and the version are those of the load.</summary>
public class ChangeApiKeyRequest
{
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    /// <summary>Null: the name stays.</summary>
    public string? NewName { get; set; }
    /// <summary>Null: the key stays.</summary>
    public string? NewKey { get; set; }
}

/// <summary>Body of <c>POST ApiKeys/delete</c>. The name and the version are those of the load.</summary>
public class DeleteApiKeyRequest
{
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
}
