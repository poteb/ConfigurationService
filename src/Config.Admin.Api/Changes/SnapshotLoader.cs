using pote.Config.DataProvider.Interfaces;

namespace pote.Config.Admin.Api.Changes;

/// <summary>
/// Builds a consistent <see cref="ConfigurationSnapshot"/> (spec: Computing the affected set, step 1): read the
/// database stamp, then the settings, applications, environments and headers, then the stamp again. Equal stamps
/// mean the content belongs to that stamp (every writer of these tables changes a version, an id or a flag under the
/// write lock). Different stamps: try again, at most <see cref="MaxAttempts"/> times. A live header that
/// <see cref="IAdminDataProvider.GetAllConfigurationHeaders"/> skipped (its content cannot be decrypted) refuses the
/// load: it could be a referencing header, and missing it would hide an affected environment.
/// </summary>
public sealed class SnapshotLoader
{
    public const int MaxAttempts = 3;
    public const string ChangingMessage = "configuration is changing, try again";

    private readonly IAdminDataProvider _data;

    public SnapshotLoader(IAdminDataProvider data)
    {
        _data = data;
    }

    /// <exception cref="SnapshotException">The data kept changing, or a live header cannot be read.</exception>
    public async Task<ConfigurationSnapshot> Load(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var stamp = await _data.ReadStamp(cancellationToken);
            var settings = await _data.GetSettings(cancellationToken);
            var applications = await _data.GetApplications(cancellationToken);
            var environments = await _data.GetEnvironments(cancellationToken);
            var headers = (await _data.GetAllConfigurationHeaders(cancellationToken)).Where(h => !h.Deleted).ToList();
            var liveIds = await _data.GetLiveHeaderIds(cancellationToken);
            var stampAfter = await _data.ReadStamp(cancellationToken);

            if (!stamp.Equals(stampAfter))
                continue;

            var loaded = headers.Select(h => h.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unreadable = liveIds.Where(id => !loaded.Contains(id)).OrderBy(id => id, StringComparer.Ordinal).ToList();
            if (unreadable.Count > 0)
                throw new SnapshotException($"configuration header {string.Join(", ", unreadable)} cannot be read; fix it in the admin UI first");

            return new ConfigurationSnapshot(headers, applications, environments, settings.EncryptAllJson, stamp);
        }

        throw new SnapshotException(ChangingMessage);
    }
}

/// <summary>A consistent <see cref="ConfigurationSnapshot"/> could not be loaded; the message is safe to show to an agent.</summary>
public sealed class SnapshotException : Exception
{
    public SnapshotException(string message) : base(message)
    {
    }
}
