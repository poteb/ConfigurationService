using Newtonsoft.Json;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.DataProvider.File;

public class SecretDataAccess : ISecretDataAccess
{
    private readonly IFileHandler _fileHandler;

    public SecretDataAccess(IFileHandler fileHandler)
    {
        _fileHandler = fileHandler;
    }

    public async Task<Secret> GetSecret(string name, string applicationId, string environmentId, CancellationToken cancellationToken)
    {
        foreach (var file in _fileHandler.GetSecretFiles())
        {
            var header = JsonConvert.DeserializeObject<SecretHeader>(await System.IO.File.ReadAllTextAsync(file, cancellationToken));
            if (header == null) continue;
            if (!header.Name.Equals(name, StringComparison.InvariantCultureIgnoreCase)) continue;
            foreach (var secret in header.Secrets)
            {
                if (secret.Applications.All(a => !string.Equals(a, applicationId, StringComparison.InvariantCultureIgnoreCase))) continue;
                if (secret.Environments.All(e => !string.Equals(e, environmentId, StringComparison.InvariantCultureIgnoreCase))) continue;

                return secret;
            }
        }

        return new Secret { Id = string.Empty };
    }

    public async Task<List<string>> GetSecretNames(CancellationToken cancellationToken) =>
        (await GetSecretIdsAndNames(cancellationToken)).Select(s => s.Name).ToList();

    public async Task<List<SecretName>> GetSecretIdsAndNames(CancellationToken cancellationToken)
    {
        var secrets = new List<SecretName>();
        foreach (var file in _fileHandler.GetSecretFiles())
        {
            try
            {
                // Only the header is read; the (encrypted) values are never decrypted.
                var header = JsonConvert.DeserializeObject<SecretHeader>(await System.IO.File.ReadAllTextAsync(file, cancellationToken));
                if (header == null || header.Deleted || string.IsNullOrEmpty(header.Name)) continue;
                secrets.Add(new SecretName(header.Id, header.Name));
            }
            catch (JsonException)
            {
                /* skip a file that is not valid JSON, as GetAllSecretHeaders does */
            }
        }

        return secrets.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}