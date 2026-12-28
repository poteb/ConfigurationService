namespace pote.Config.Admin.Api.Model.RequestResponse;

/// <summary>Body of <c>PUT Environments/{id}/color-group</c>. The value is one of <see cref="EnvironmentColorGroups.All"/>.</summary>
public class ColorGroupRequest
{
    public string Value { get; set; } = string.Empty;
}
