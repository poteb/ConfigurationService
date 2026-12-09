using pote.Config.DbModel;

namespace pote.Config.DataProvider.Interfaces;

public interface ISecretDataAccess
{
    Task<Secret> GetSecret(string name, string applicationId, string environmentId, CancellationToken cancellationToken);
    /// <summary>Names of the live (not deleted) secret headers, sorted. Decrypts nothing.</summary>
    Task<List<string>> GetSecretNames(CancellationToken cancellationToken);
}
