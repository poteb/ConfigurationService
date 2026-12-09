namespace pote.Config.Admin.Api.Model.RequestResponse;

/// <summary>
/// <c>GET Configurations/{id}/revisions</c>: the header's current state first, then its history entries (newest
/// first, paged). Each entry is the state of the header before a save; <see cref="RevisionEntry.HistoryId"/> is the
/// handle for a Revert.
/// </summary>
public class ConfigurationRevisionsResponse
{
    public RevisionCurrent Current { get; set; } = new();
    public List<RevisionEntry> Entries { get; set; } = new();
}

/// <summary>The current state of the header: its version (the <c>expectedVersion</c> of a revert preview), time and author.</summary>
public class RevisionCurrent
{
    public int Version { get; set; }
    public DateTime UpdatedUtc { get; set; }

    /// <summary><c>&lt;user&gt;</c>, <c>&lt;user&gt; (token: &lt;name&gt;)</c> for an agent change, or <c>unknown</c>.</summary>
    public string UpdatedBy { get; set; } = string.Empty;
    public string? ChangeNote { get; set; }
}

/// <summary>One history entry: the state that a save replaced at <see cref="ReplacedUtc"/>, with the author of that state.</summary>
public class RevisionEntry
{
    public int HistoryId { get; set; }
    public DateTime ReplacedUtc { get; set; }

    /// <summary><c>&lt;user&gt;</c>, <c>&lt;user&gt; (token: &lt;name&gt;)</c> for an agent change, or <c>unknown</c>.</summary>
    public string UpdatedBy { get; set; } = string.Empty;
    public string? ChangeNote { get; set; }
}

/// <summary><c>POST Configurations/{id}/revert/preview</c>.</summary>
public class RevertPreviewRequest
{
    public int HistoryId { get; set; }

    /// <summary>The header's current version (<see cref="RevisionCurrent.Version"/>).</summary>
    public int ExpectedVersion { get; set; }
}

/// <summary><c>POST Configurations/revert/apply</c>.</summary>
public class RevertApplyRequest
{
    public string ChangeId { get; set; } = string.Empty;
}

/// <summary>The header's version after the revert.</summary>
public class RevertApplyResponse
{
    public int Version { get; set; }
}

/// <summary>The refusal messages of a revert apply that was refused (404, 409, 422).</summary>
public class RevertRefusalResponse
{
    public List<string> Refusals { get; set; } = new();
}
