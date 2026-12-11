using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace pote.Config.UnitTests.Mcp;

/// <summary>
/// An MCP client over Streamable HTTP on the test server (<c>HttpClientTransport</c> with the factory's
/// <see cref="HttpClient"/>), sending <c>Authorization: Bearer &lt;bearer&gt;</c> when given. Call
/// <see cref="Initialize"/> first. <see cref="RawPost"/> sends one JSON-RPC request without the SDK, for
/// status-code tests (401, 403, 404, 429).
/// </summary>
public sealed class McpTestClient : IAsyncDisposable
{
    /// <summary>A protocol revision with the <c>initialize</c> handshake (what current agent clients use).</summary>
    public const string InitializeProtocolVersion = "2025-11-25";

    private readonly HttpClient _http;
    private McpClient? _client;

    public McpTestClient(AdminApiFactory factory, string? bearer)
    {
        _http = factory.CreateClient(bearer);
    }

    private McpClient Client => _client ?? throw new InvalidOperationException("Call Initialize first.");

    /// <summary>
    /// Connects. <paramref name="protocolVersion"/> defaults to a revision with the <c>initialize</c> handshake;
    /// null lets the SDK prefer the latest revision (no handshake, falls back when the server lacks it).
    /// </summary>
    public async Task Initialize(string? protocolVersion = InitializeProtocolVersion)
    {
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(_http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp
        }, _http, NullLoggerFactory.Instance, ownsHttpClient: false);
        _client = await McpClient.CreateAsync(transport, new McpClientOptions { ProtocolVersion = protocolVersion });
    }

    public async Task Ping() => await Client.PingAsync();

    public async Task<IList<McpClientTool>> ListTools() => await Client.ListToolsAsync();

    /// <summary>Calls a tool; returns the text content (the tool's JSON) and <c>isError</c>.</summary>
    public async Task<(string Json, bool IsError)> CallTool(string name, IReadOnlyDictionary<string, object?>? args = null)
    {
        var result = await Client.CallToolAsync(name, args);
        var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
        return (text, result.IsError == true);
    }

    /// <summary>Posts one JSON-RPC <c>ping</c> to <c>/mcp</c> without the SDK and returns the response.</summary>
    public Task<HttpResponseMessage> RawPost(string? origin = null) => RawPost(_http, origin);

    /// <inheritdoc cref="RawPost(string?)"/>
    public static Task<HttpResponseMessage> RawPost(HttpClient http, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        if (origin != null)
            request.Headers.Add("Origin", origin);
        return http.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        if (_client != null)
            await _client.DisposeAsync();
        _http.Dispose();
    }
}
