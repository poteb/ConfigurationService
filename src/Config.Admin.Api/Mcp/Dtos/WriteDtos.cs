using System.ComponentModel;
using System.Text.Json;

namespace pote.Config.Admin.Api.Mcp.Dtos;

/// <summary>One section in the <c>sections</c> argument of <c>preview_change</c>.</summary>
public sealed class SectionArgument
{
    [Description("Id of an existing section of this configuration (from get_configuration); omit for a new section.")]
    public string? Id { get; set; }

    [Description("Whether the section is active.")]
    public bool? IsActive { get; set; }

    [Description("Application names (case-insensitive) or ids; at least one.")]
    public List<string>? Applications { get; set; }

    [Description("Environment names (case-insensitive) or ids; at least one.")]
    public List<string>? Environments { get; set; }

    [Description("The section content: a JSON object, given as an object or as a string that holds one.")]
    public JsonElement? Json { get; set; }
}
