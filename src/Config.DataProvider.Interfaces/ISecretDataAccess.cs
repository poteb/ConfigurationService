using pote.Config.DbModel;

namespace pote.Config.DataProvider.Interfaces;

public interface ISecretDataAccess
{
    Task<Secret> GetSecret(string name, string applicationId, string environmentId, CancellationToken cancellationToken);
    /// <summary>Names of the live (not deleted) secret headers, sorted. Decrypts nothing.</summary>
    Task<List<string>> GetSecretNames(CancellationToken cancellationToken);
    /// <summary>Ids and names of the live (not deleted) secret headers, sorted by name. Decrypts nothing.</summary>
    Task<List<SecretName>> GetSecretIdsAndNames(CancellationToken cancellationToken);
}

/// <summary>A secret header without its values.</summary>
public record SecretName(string Id, string Name);
