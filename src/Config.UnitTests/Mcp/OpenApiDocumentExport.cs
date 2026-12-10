using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;

namespace pote.Config.UnitTests.Mcp;

/// <summary>
/// Writes the Admin API OpenAPI document from the integration test host, for <c>openapi-typescript</c> when no SQL
/// Server is available for <c>npm run gen:api</c>. Run it by hand:
/// <c>dotnet test src/Config.UnitTests/Config.UnitTests.csproj --filter "FullyQualifiedName~OpenApiDocumentExport"</c>,
/// then in <c>src/Config.Admin.WebClient</c>: <c>npx openapi-typescript &lt;file&gt; -o src/lib/api/generated.d.ts</c>.
/// The file is <c>CONFIG_OPENAPI_OUT</c> when set, else <c>config-admin-api-swagger.json</c> in the temp folder.
/// </summary>
[TestFixture]
[Explicit("Writes the OpenAPI document to a file for the WebClient type generation; run by hand.")]
public class OpenApiDocumentExport
{
    [Test]
    public async Task WriteSwaggerJson()
    {
        using var factory = new AdminApiFactory(mcpEnabled: true);
        using var http = factory.CreateClient();
        var json = await http.GetStringAsync("/swagger/v1/swagger.json");

        var path = Environment.GetEnvironmentVariable("CONFIG_OPENAPI_OUT");
        if (string.IsNullOrWhiteSpace(path))
            path = Path.Combine(Path.GetTempPath(), "config-admin-api-swagger.json");
        await File.WriteAllTextAsync(path, json);
        TestContext.Out.WriteLine($"OpenAPI document written to {path}");
        Assert.That(json, Does.Contain("\"openapi\""));
    }
}
