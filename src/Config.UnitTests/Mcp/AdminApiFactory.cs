using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DataProvider.SqlServer;
using pote.Config.UnitTests.SqlServer;
using Serilog.Core;
using Serilog.Events;

namespace pote.Config.UnitTests.Mcp;

/// <summary>
/// The Admin API test host (spec: Testing → Integration tests). The user store is the in-memory
/// <see cref="FakeUserDataAccess"/> (<see cref="Users"/>); the configuration data providers and the audit handler are
/// the real SqlServer classes on in-memory SQLite (<see cref="Database"/>), with <see cref="SqliteAdminDataProvider"/>
/// for the write lock SQLite lacks. Settings go through <c>UseSetting</c> so the reads before <c>Build()</c> see them.
/// </summary>
public class AdminApiFactory : WebApplicationFactory<Program>
{
    public const string EncryptionKey = "TestOnlyEncryptionKey_32_Bytes!!";

    private readonly bool _mcpEnabled;
    private readonly int _requestsPerMinute;
    private readonly string _dataProvider;
    private readonly string _logFile = Path.Combine(Path.GetTempPath(), "config-admin-api-tests", Guid.NewGuid().ToString("N") + ".log");

    public AdminApiFactory(bool mcpEnabled = true, int requestsPerMinute = 100000, string dataProvider = "SqlServer")
    {
        _mcpEnabled = mcpEnabled;
        _requestsPerMinute = requestsPerMinute;
        _dataProvider = dataProvider;
    }

    public FakeUserDataAccess Users { get; } = new();
    public InMemorySqlConnectionFactory Database { get; } = new();
    /// <summary>What the host logged: each message with its values and its exception.</summary>
    public ConcurrentQueue<string> LogLines { get; } = new();

    private sealed class QueueSink(ConcurrentQueue<string> lines) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) =>
            lines.Enqueue($"{logEvent.RenderMessage()} {string.Join(" ", logEvent.Properties)} {logEvent.Exception}");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Mcp:Enabled", _mcpEnabled ? "true" : "false");
        builder.UseSetting("Mcp:RequestsPerMinute", _requestsPerMinute.ToString());
        builder.UseSetting("Auth:Provider", "Local");
        builder.UseSetting("DataProvider", _dataProvider);
        builder.UseSetting("EncryptionSettings:JsonEncryptionKey", EncryptionKey);
        // appsettings.json logs to a fixed file on D:; tests log to a temp file of their own.
        builder.UseSetting("Serilog:WriteTo:0:Args:path", _logFile);

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILogEventSink>(new QueueSink(LogLines));
            services.RemoveAll<IUserDataAccess>();
            services.AddSingleton<IUserDataAccess>(Users);
            services.RemoveAll<SqlConnectionFactory>();
            services.AddSingleton<SqlConnectionFactory>(Database);
            services.RemoveAll<IAdminDataProvider>();
            services.AddScoped<IAdminDataProvider, SqliteAdminDataProvider>();
        });
    }

    /// <summary>An HttpClient on the test server, with <c>Authorization: Bearer &lt;bearer&gt;</c> when given.</summary>
    public HttpClient CreateClient(string? bearer)
    {
        var client = CreateClient();
        if (bearer != null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
            return;
        Database.Dispose();
        try
        {
            File.Delete(_logFile);
        }
        catch (IOException)
        {
            // Best effort: the logger may still hold the file.
        }
    }
}
