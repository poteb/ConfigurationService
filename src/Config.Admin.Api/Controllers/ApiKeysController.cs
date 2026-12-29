using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pote.Config.Admin.Api.Auth;
using pote.Config.Admin.Api.Helpers;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.Admin.Api.Controllers;

/// <summary>
/// The API keys of the middleware clients, one call for each key. The name goes in the body: it can hold any character, and a
/// URL goes into the web server log. No key goes into a log line, an audit row or an error text.
/// </summary>
[ApiController]
[Route("[controller]")]
[Authorize(Policy = AuthPolicies.RealUser)]
[NoStore]
public class ApiKeysController : ControllerBase
{
    private const string EntityType = "ApiKeys";
    /// <summary>As for the old rows: the column is too short for a name, so the name is in the content.</summary>
    private const string EntityId = "0";

    private static readonly JsonSerializerOptions AuditJson = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Names stay readable; the text does not go into HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly ILogger<ApiKeysController> _logger;
    private readonly IAdminDataProvider _dataProvider;
    private readonly IAuditLogHandler _auditLogHandler;

    public ApiKeysController(ILogger<ApiKeysController> logger, IAdminDataProvider dataProvider, IAuditLogHandler auditLogHandler)
    {
        _logger = logger;
        _dataProvider = dataProvider;
        _auditLogHandler = auditLogHandler;
    }

    private string CallerIp => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    private string? Username => User.Identity?.IsAuthenticated == true ? User.Identity.Name : null;

    /// <summary>Names only, never a key.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiKeysResponse>> Get(CancellationToken cancellationToken)
    {
        try
        {
            var keys = await _dataProvider.GetApiKeyInfos(cancellationToken);
            return Ok(new ApiKeysResponse { Keys = keys.Select(ToItem).ToList() });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get API keys");
            return Problem("Failed to load the API keys.");
        }
    }

    /// <summary>One key, for the "Show" button.</summary>
    [HttpPost("show")]
    public Task<ActionResult<ApiKeyValueResponse>> Show([FromBody] ApiKeyNameRequest request, CancellationToken cancellationToken) =>
        GetKey(request.Name, "Show", cancellationToken);

    /// <summary>As <see cref="Show"/>, for the "Copy" button: the audit row has another action.</summary>
    [HttpPost("copy")]
    public Task<ActionResult<ApiKeyValueResponse>> Copy([FromBody] ApiKeyNameRequest request, CancellationToken cancellationToken) =>
        GetKey(request.Name, "Copy", cancellationToken);

    private async Task<ActionResult<ApiKeyValueResponse>> GetKey(string name, string action, CancellationToken cancellationToken)
    {
        try
        {
            var value = await _dataProvider.GetApiKey(name, cancellationToken);
            if (value == null)
                return NotFound(Errors($"The API key \"{name}\" does not exist any more."));

            // Before the answer, and not with the AuditLog helper, which hides a failure: without an audit row, no key.
            await _auditLogHandler.AuditLogApiKeys(EntityId, CallerIp, Username, action, AuditContent(name));
            return Ok(new ApiKeyValueResponse { Key = value.Key, Version = value.Version });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get one API key ({Action})", action);
            return Problem("Failed to get the API key.");
        }
    }

    [HttpPost("add")]
    public Task<ActionResult<ApiKeyItem>> Add([FromBody] AddApiKeyRequest request, CancellationToken cancellationToken) =>
        Write<ApiKeyItem>("Add", "Failed to add the API key.", async () =>
            Ok(ToItem(await _dataProvider.AddApiKey(request.Name, request.Key, Audit("Add", stored => AuditContent(stored)), cancellationToken))));

    [HttpPost("change")]
    public Task<ActionResult<ApiKeyItem>> Change([FromBody] ChangeApiKeyRequest request, CancellationToken cancellationToken) =>
        Write<ApiKeyItem>("Change", "Failed to change the API key.", async () =>
            Ok(ToItem(await _dataProvider.ChangeApiKey(request.Name, request.Version, request.NewName, request.NewKey,
                Audit("Change", stored => AuditContent(request.Name, stored == request.Name ? null : stored, request.NewKey != null)),
                cancellationToken))));

    [HttpPost("delete")]
    public async Task<ActionResult> Delete([FromBody] DeleteApiKeyRequest request, CancellationToken cancellationToken) =>
        (await Write<object>("Delete", "Failed to delete the API key.", async () =>
        {
            await _dataProvider.DeleteApiKey(request.Name, request.Version, Audit("Delete", stored => AuditContent(stored)), cancellationToken);
            return Ok();
        })).Result!;

    private async Task<ActionResult<T>> Write<T>(string action, string failed, Func<Task<ActionResult>> write)
    {
        try
        {
            var result = await write();
            _logger.LogInformation("API key write done: {Action}", action);
            return result;
        }
        catch (EntityNameException ex)
        {
            _logger.LogInformation("API key write refused: {Action}, name {Reason}", action, ex.Kind);
            return this.NameRefused(ex);
        }
        catch (ApiKeyException ex)
        {
            _logger.LogInformation("API key write refused: {Action}, {Reason}", action, ex.Kind);
            return ex.Kind == ApiKeyErrorKind.Changed ? Conflict(Errors(ex.Message)) : BadRequest(Errors(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "API key write failed: {Action}", action);
            // A fixed text: the exception message can hold database details.
            return Problem(failed);
        }
    }

    /// <summary>The audit row is in the transaction of the write: both commit or neither.</summary>
    private ApiKeyAudit Audit(string action, Func<string, string> content) => (connection, transaction, storedName) =>
        _auditLogHandler.AuditLogInTransaction(connection, transaction, EntityType, EntityId, CallerIp, Username, null, action, content(storedName));

    /// <summary>Names only, never a key.</summary>
    private static string AuditContent(string name, string? newName = null, bool? keyChanged = null) =>
        JsonSerializer.Serialize(new { name, newName, keyChanged }, AuditJson);

    private static ApiKeyItem ToItem(ApiKeyInfo info) => new() { Name = info.Name, Version = info.Version };

    private static object Errors(string message) => new { errors = new[] { message } };
}
