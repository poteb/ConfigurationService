using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pote.Config.Admin.Api.Auth;
using pote.Config.Admin.Api.Changes;
using pote.Config.Admin.Api.Model.RequestResponse;

namespace pote.Config.Admin.Api.Controllers;

/// <summary>
/// The admin UI's header-level history and Revert (spec: Revert → Admin UI, UI endpoints). Session auth, RealUser
/// policy. The owner of a previewed revert is the Session user (any Session of that user can apply it); the preview
/// runs in human mode (unredacted, no environment limit, no encryption refusals, a truncated preview can still be
/// applied); version check, fingerprint and new-problem rule apply. The apply writes the audit row (<c>Action</c>
/// <c>Revert</c>, no token name, the change note) in the save transaction.
/// </summary>
[ApiController]
[Route("Configurations")]
[Authorize(Policy = AuthPolicies.RealUser)]
public class ConfigurationRevertController : ControllerBase
{
    public const int MaxPageSize = 50;

    private readonly ILogger<ConfigurationRevertController> _logger;
    private readonly IConfigurationRevertService _revert;

    public ConfigurationRevertController(ILogger<ConfigurationRevertController> logger, IConfigurationRevertService revert)
    {
        _logger = logger;
        _revert = revert;
    }

    private ChangeOwner CurrentOwner => ChangeOwner.User(Guid.Parse(User.FindFirstValue(AuthPolicies.UserIdClaim)!));
    private string CallerIp => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>The current state first, then one page of history entries (newest first). 404 for an unknown or deleted header.</summary>
    [HttpGet("{id}/revisions")]
    public async Task<ActionResult<ConfigurationRevisionsResponse>> GetRevisions(string id, [FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        if (page < 1 || pageSize < 1 || pageSize > MaxPageSize)
            return BadRequest(new { errors = new[] { $"page must be 1 or more and pageSize between 1 and {MaxPageSize}" } });
        try
        {
            var revisions = await _revert.GetRevisions(id, page, pageSize, cancellationToken);
            return revisions == null ? NotFound() : Ok(revisions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting revisions of configuration header {Id}", id);
            return Problem("Failed to load the revisions.");
        }
    }

    /// <summary>
    /// Previews the revert (human mode). 200 with the preview result (<c>canApply</c> false with <c>refusals</c> when it
    /// cannot be applied); 409 with the preview result on a version conflict; 404 with the preview result when the
    /// header is not live or the history entry is not one of its entries.
    /// </summary>
    [HttpPost("{id}/revert/preview")]
    public async Task<ActionResult<PreviewResult>> Preview(string id, [FromBody] RevertPreviewRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var preview = await _revert.Preview(CurrentOwner, id, request.HistoryId, request.ExpectedVersion, CalculatorMode.Human, cancellationToken);
            if (preview.RefusalDetails.Any(r => r.Code == ChangeRefusalCode.NotFound))
                return NotFound(preview);
            if (preview.RefusalDetails.Any(r => r.Code == ChangeRefusalCode.VersionConflict))
                return Conflict(preview);
            return Ok(preview);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error previewing the revert of configuration header {Id} to history entry {HistoryId}", id, request.HistoryId);
            return Problem("Failed to preview the revert.");
        }
    }

    /// <summary>
    /// Applies a previewed revert of the caller. 200 <c>{version}</c>; 404 when the change is not found (unknown,
    /// expired, used, or previewed by another user); 409 on a version conflict; 422 with the refusals otherwise.
    /// </summary>
    [HttpPost("revert/apply")]
    public async Task<ActionResult<RevertApplyResponse>> Apply([FromBody] RevertApplyRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var actor = new ChangeActor(User.Identity!.Name!, null, CallerIp, CalculatorMode.Human);
            var result = await _revert.Apply(CurrentOwner, request.ChangeId, actor, cancellationToken);
            if (result.Succeeded)
            {
                _logger.LogInformation("Configuration header {HeaderId} reverted to version {Version}", result.Applied!.Id, result.Applied.Version);
                return Ok(new RevertApplyResponse { Version = result.Applied.Version });
            }

            var body = new RevertRefusalResponse { Refusals = result.Refusals.Select(r => r.Message).ToList() };
            if (result.Refusals.Any(r => r.Code == ChangeRefusalCode.NotFound))
                return NotFound(body);
            if (result.Refusals.Any(r => r.Code == ChangeRefusalCode.VersionConflict))
                return Conflict(body);
            return UnprocessableEntity(body);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying a revert");
            return Problem("Failed to apply the revert.");
        }
    }
}
