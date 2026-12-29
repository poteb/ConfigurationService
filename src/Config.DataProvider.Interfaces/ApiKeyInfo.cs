using System.Data.Common;

namespace pote.Config.DataProvider.Interfaces;

/// <summary>A stored API key without the key. <paramref name="Version"/> changes when the name or the key changes.</summary>
public record ApiKeyInfo(string Name, string Version);

/// <summary>One API key, decrypted.</summary>
public record ApiKeyValue(string Key, string Version)
{
    /// <summary>Without the key: the generated text of a record holds every value, and it can end up in a log.</summary>
    public override string ToString() => nameof(ApiKeyValue);
}

/// <summary>
/// Writes the audit row of an API key write. Called after the write and before the commit, on the same connection and
/// transaction, with the name as it is stored now (for a delete: the deleted name). When it throws, nothing is written.
/// </summary>
public delegate Task ApiKeyAudit(DbConnection connection, DbTransaction transaction, string storedName);
