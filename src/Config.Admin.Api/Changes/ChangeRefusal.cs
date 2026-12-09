using pote.Config.Admin.Api.Mcp;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Changes;

/// <summary>Why a preview or an apply was refused (REST callers map it to a status code; task 09).</summary>
public enum ChangeRefusalCode
{
    /// <summary>
    /// The change id is unknown, expired, already used or owned by someone else; or (Revert) the header is not live
    /// or the history entry is not one of its entries.
    /// </summary>
    NotFound,

    /// <summary>The header's version is not the expected version.</summary>
    VersionConflict,

    /// <summary>The configurations changed since the preview (fingerprint or database stamp); preview again.</summary>
    Stale,

    /// <summary>The input breaks a rule (unknown application, section id of another header, …).</summary>
    Invalid,

    /// <summary>Another live header has the name.</summary>
    NameTaken,

    /// <summary>Agent mode: the target header (or the history entry) is encrypted.</summary>
    Encrypted,

    /// <summary>Agent mode: <c>Settings.EncryptAllJson</c> is on.</summary>
    EncryptAllJson,

    /// <summary>Agent mode: an affected environment does not have "Agents may write" on.</summary>
    EnvironmentLimit,

    /// <summary>The change adds a problem to a pair (new-problem rule).</summary>
    NewProblem,

    /// <summary>More resolutions than <see cref="AffectedSetCalculator.MaxResolutions"/>.</summary>
    TooLarge,

    /// <summary>Agent mode: the preview's changes did not fit the size cap, so it cannot be applied.</summary>
    Truncated,

    /// <summary>The configuration data could not be loaded consistently (<see cref="SnapshotException"/>).</summary>
    Unavailable
}

/// <summary>One refusal: a code and a plain message that tells the agent or the user what to do next.</summary>
public sealed record ChangeRefusal(ChangeRefusalCode Code, string Message)
{
    public const string NotFoundMessage = "change not found or expired";
    public const string StaleMessage = "the configurations changed since the preview; preview again";
    public const string ConfigurationNotFoundMessage = "configuration not found";

    public static ChangeRefusal NotFound() => new(ChangeRefusalCode.NotFound, NotFoundMessage);

    public static ChangeRefusal Stale() => new(ChangeRefusalCode.Stale, StaleMessage);

    public static ChangeRefusal Invalid(string message) => new(ChangeRefusalCode.Invalid, message);

    /// <summary>"version conflict: the configuration was changed by &lt;author&gt; at &lt;time&gt;; read it and preview again".</summary>
    public static ChangeRefusal VersionConflict(ConfigurationHeader current) => new(ChangeRefusalCode.VersionConflict,
        $"version conflict: the configuration was changed by {AgentReadService.UpdatedByDisplay(current.UpdatedBy, current.UpdatedByToken)} " +
        $"at {current.UpdateUtc:yyyy-MM-ddTHH:mm:ssZ}; read it and preview again");

    public static ChangeRefusal NameTaken(string name) =>
        new(ChangeRefusalCode.NameTaken, $"a configuration named '{name}' already exists");

    public static ChangeRefusal Encrypted(string name) => new(ChangeRefusalCode.Encrypted,
        $"configuration '{name}' is encrypted; agents cannot change encrypted configurations, use the admin UI");

    public static ChangeRefusal EncryptAllJson() => new(ChangeRefusalCode.EncryptAllJson,
        "the setting EncryptAllJson is on, so a save would encrypt the configuration; agents cannot write while it is on");

    public static ChangeRefusal EnvironmentLimit(string environmentName) => new(ChangeRefusalCode.EnvironmentLimit,
        $"environment '{environmentName}' does not allow agent writes");

    public static ChangeRefusal Truncated() => new(ChangeRefusalCode.Truncated,
        "the change is too large to show in full, so it cannot be applied by an agent; split the change or use the admin UI");
}
