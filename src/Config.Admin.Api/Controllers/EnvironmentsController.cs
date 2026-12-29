using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using pote.Config.Admin.Api.Helpers;
using pote.Config.Admin.Api.Mappers;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using pote.Config.Admin.Api.Auth;
using pote.Config.DataProvider.Interfaces;
using pote.Config.Shared;

namespace pote.Config.Admin.Api.Controllers;

[ApiController]
[Route("[controller]")]
[Authorize(Policy = AuthPolicies.RealUser)]
public class EnvironmentsController : ControllerBase
{
    private readonly ILogger<EnvironmentsController> _logger;
    private readonly IAdminDataProvider _dataProvider;
    private readonly IMemoryCache _memoryCache;
    private readonly IAuditLogHandler _auditLogHandler;

    public EnvironmentsController(ILogger<EnvironmentsController> logger, IAdminDataProvider dataProvider, IMemoryCache memoryCache, IAuditLogHandler auditLogHandler)
    {
        _logger = logger;
        _dataProvider = dataProvider;
        _memoryCache = memoryCache;
        _auditLogHandler = auditLogHandler;
    }

    [HttpGet]
    public async Task<ActionResult<EnvironmentsResponse>> GetAll(CancellationToken cancellationToken)
    {
        try
        {
            var environments = EnvironmentMapper.ToApi(await _dataProvider.GetEnvironments(cancellationToken));
            var colorGroups = await GetColorGroups(cancellationToken);
            foreach (var environment in environments)
                if (colorGroups.TryGetValue(environment.Id, out var colorGroup))
                    environment.ColorGroup = colorGroup;
            return Ok(new EnvironmentsResponse { Environments = environments });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get environments");
            return Problem(ex.Message);
        }
    }

    /// <summary>A color is display only: when it cannot be read (e.g. the column is missing), the list is returned without it.</summary>
    private async Task<Dictionary<string, string>> GetColorGroups(CancellationToken cancellationToken)
    {
        try
        {
            return await _dataProvider.GetEnvironmentColorGroups(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Failed to get the environment color groups; every environment is returned without one");
            return new Dictionary<string, string>();
        }
    }

    [HttpPost]
    public async Task<ActionResult> Insert([FromBody] Model.Environment environment, CancellationToken cancellationToken)
    {
        try
        {
            await _dataProvider.UpsertEnvironment(EnvironmentMapper.ToDb(environment), cancellationToken);
            _memoryCache.Remove(DependencyGraphService.CacheName);
            await this.AuditLog(environment.Id, "Insert", _auditLogHandler.AuditLogEnvironment);
            _logger.LogInformation("Environment {EnvironmentId} inserted", environment.Id);
            return Ok();
        }
        catch (EntityNameException ex)
        {
            _logger.LogInformation("Environment {EnvironmentId} refused: name {Reason}", environment.Id, ex.Kind);
            return this.NameRefused(ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to insert environment");
            return Problem(ex.Message);
        }
    }

    [HttpPut("{id}/agents-may-write")]
    [Authorize(Policy = AuthPolicies.AdminOnly)]
    public async Task<ActionResult> SetAgentsMayWrite(string id, [FromBody] AgentsMayWriteRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var callerIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var username = User.Identity?.IsAuthenticated == true ? User.Identity.Name : null;
            var content = request.Value ? "on" : "off";

            // The audit row is written in the same transaction as the flag: both commit or neither.
            var found = await _dataProvider.SetAgentsMayWrite(id, request.Value,
                (conn, tx, _) => _auditLogHandler.AuditLogInTransaction(conn, tx, "Environment", id, callerIp, username, null, "AgentsMayWriteChanged", content),
                cancellationToken);
            if (!found) return NotFound();

            _logger.LogInformation("Environment {EnvironmentId} \"Agents may write\" set {Value}", id, content);
            return Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set \"Agents may write\" on environment {EnvironmentId}", id);
            // A fixed text: the exception message can hold database details.
            return Problem("Failed to change \"Agents may write\".");
        }
    }

    /// <summary>Any real user, as for a rename: the group is display only.</summary>
    [HttpPut("{id}/color-group")]
    public async Task<ActionResult> SetColorGroup(string id, [FromBody] ColorGroupRequest request, CancellationToken cancellationToken)
    {
        if (!Model.EnvironmentColorGroups.IsValid(request.Value))
            return BadRequest(new { errors = new[] { $"The color group must be one of: {string.Join(", ", Model.EnvironmentColorGroups.All)}." } });

        try
        {
            var callerIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var username = User.Identity?.IsAuthenticated == true ? User.Identity.Name : null;
            var found = await _dataProvider.SetEnvironmentColorGroup(id, request.Value,
                (conn, tx, _) => _auditLogHandler.AuditLogInTransaction(conn, tx, "Environment", id, callerIp, username, null, "ColorGroupChanged", request.Value),
                cancellationToken);
            if (!found) return NotFound();

            _logger.LogInformation("Environment {EnvironmentId} color group set to {Value}", id, request.Value);
            return Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set the color group of environment {EnvironmentId}", id);
            // A fixed text: the exception message can hold database details.
            return Problem("Failed to change the color group.");
        }
    }

    [HttpDelete]
    public async Task<ActionResult> Delete(string id, CancellationToken cancellationToken)
    {
        try
        {
            await _dataProvider.DeleteEnvironment(id, cancellationToken);
            _memoryCache.Remove(DependencyGraphService.CacheName);
            await this.AuditLog(id, "Delete", _auditLogHandler.AuditLogEnvironment);
            _logger.LogInformation("Environment {EnvironmentId} deleted", id);
            return Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete environment");
            return Problem(ex.Message);
        }
    }
}