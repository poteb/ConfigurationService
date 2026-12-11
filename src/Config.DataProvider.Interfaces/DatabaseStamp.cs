using System.Text;

namespace pote.Config.DataProvider.Interfaces;

/// <summary>Version of one live configuration header.</summary>
public readonly record struct HeaderVersion(string HeaderId, int Version);

/// <summary>"Agents may write" flag of one environment.</summary>
public readonly record struct EnvironmentFlag(string EnvironmentId, bool AgentsMayWrite);

/// <summary>
/// A cheap fingerprint of everything an agent change check depends on: the versions of the
/// live headers, the application ids, the environment flags and <c>EncryptAllJson</c>.
/// Every writer of these changes a version, an id or a flag under the configuration write
/// lock, so an equal stamp means the data the check read is unchanged.
/// Lists are kept sorted (ordinal), so equality and <see cref="ToCanonicalString"/> do not
/// depend on the order the database returned the rows in.
/// </summary>
public sealed record DatabaseStamp
{
    public IReadOnlyList<HeaderVersion> Headers { get; }
    public IReadOnlyList<string> ApplicationIds { get; }
    public IReadOnlyList<EnvironmentFlag> Environments { get; }
    public bool EncryptAllJson { get; }

    public DatabaseStamp(IEnumerable<HeaderVersion> headers, IEnumerable<string> applicationIds, IEnumerable<EnvironmentFlag> environments, bool encryptAllJson)
    {
        Headers = headers.OrderBy(h => h.HeaderId, StringComparer.Ordinal).ThenBy(h => h.Version).ToList();
        ApplicationIds = applicationIds.OrderBy(a => a, StringComparer.Ordinal).ToList();
        Environments = environments.OrderBy(e => e.EnvironmentId, StringComparer.Ordinal).ThenBy(e => e.AgentsMayWrite).ToList();
        EncryptAllJson = encryptAllJson;
    }

    /// <summary>A stable text form of the stamp (used in fingerprints).</summary>
    public string ToCanonicalString()
    {
        var sb = new StringBuilder();
        foreach (var h in Headers) sb.Append("H\t").Append(h.HeaderId).Append('\t').Append(h.Version).Append('\n');
        foreach (var a in ApplicationIds) sb.Append("A\t").Append(a).Append('\n');
        foreach (var e in Environments) sb.Append("E\t").Append(e.EnvironmentId).Append('\t').Append(e.AgentsMayWrite ? '1' : '0').Append('\n');
        sb.Append("X\t").Append(EncryptAllJson ? '1' : '0').Append('\n');
        return sb.ToString();
    }

    public bool Equals(DatabaseStamp? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return EncryptAllJson == other.EncryptAllJson
               && Headers.SequenceEqual(other.Headers)
               && ApplicationIds.SequenceEqual(other.ApplicationIds, StringComparer.Ordinal)
               && Environments.SequenceEqual(other.Environments);
    }

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(ToCanonicalString());

    public override string ToString() => ToCanonicalString();
}
