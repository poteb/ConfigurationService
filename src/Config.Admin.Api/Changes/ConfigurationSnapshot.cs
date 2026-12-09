using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;
using Environment = pote.Config.DbModel.Environment;

namespace pote.Config.Admin.Api.Changes;

/// <summary>
/// One consistent, in-memory state of the configuration data that the <see cref="AffectedSetCalculator"/> works on
/// (spec: Computing the affected set, step 1): the live headers with their non-deleted sections (section JSON
/// already <b>decrypted</b>), the applications, the environments (with "Agents may write"), <c>EncryptAllJson</c> and
/// the <see cref="DatabaseStamp"/> the content belongs to. Built by <see cref="SnapshotLoader"/>; tests build it in
/// memory. Holds decrypted content: never return it to an agent.
/// </summary>
public sealed class ConfigurationSnapshot
{
    public ConfigurationSnapshot(IEnumerable<ConfigurationHeader> headers, IEnumerable<Application> applications,
        IEnumerable<Environment> environments, bool encryptAllJson, DatabaseStamp stamp)
    {
        Headers = headers.Where(h => !h.Deleted).Select(LiveCopy).ToList();
        Applications = applications.ToList();
        Environments = environments.ToList();
        EncryptAllJson = encryptAllJson;
        Stamp = stamp;
    }

    /// <summary>The live headers; each holds only its non-deleted sections.</summary>
    public IReadOnlyList<ConfigurationHeader> Headers { get; }

    public IReadOnlyList<Application> Applications { get; }

    public IReadOnlyList<Environment> Environments { get; }

    public bool EncryptAllJson { get; }

    public DatabaseStamp Stamp { get; }

    /// <summary>The live header with the id (ordinal-ignore-case, as SQL Server compares), or <c>null</c>.</summary>
    public ConfigurationHeader? FindHeader(string id) =>
        Headers.FirstOrDefault(h => string.Equals(h.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A shallow copy of the header with only its non-deleted sections (none when the header itself is deleted).
    /// The sections are shared, not copied; nothing here changes them.
    /// </summary>
    public static ConfigurationHeader LiveCopy(ConfigurationHeader header) => new()
    {
        Id = header.Id,
        Name = header.Name,
        CreatedUtc = header.CreatedUtc,
        UpdateUtc = header.UpdateUtc,
        Deleted = header.Deleted,
        IsActive = header.IsActive,
        IsJsonEncrypted = header.IsJsonEncrypted,
        Version = header.Version,
        UpdatedBy = header.UpdatedBy,
        UpdatedByToken = header.UpdatedByToken,
        ChangeNote = header.ChangeNote,
        Configurations = header.Deleted ? new List<Configuration>() : header.Configurations.Where(c => !c.Deleted).ToList()
    };
}
