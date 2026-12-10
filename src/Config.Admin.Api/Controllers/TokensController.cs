using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using pote.Config.Admin.Api.Auth;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Controllers;

/// <summary>
/// Personal Access Tokens (Session auth, Real Users only). Part of the Local provider feature:
/// McpGateMiddleware answers 404 for api/tokens* when MCP is off.
/// </summary>
[ApiController]
[Route("api/tokens")]
[Authorize(Policy = AuthPolicies.RealUser)]
public class TokensController : ControllerBase
{
    private readonly ILogger<TokensController> _logger;
    private readonly TokenService _tokens;

    public TokensController(ILogger<TokensController> logger, TokenService tokens)
    {
        _logger = logger;
        _tokens = tokens;
    }

    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(AuthPolicies.UserIdClaim)!);
    private string CurrentUsername => User.Identity!.Name!;
    private string CurrentSessionToken => User.FindFirstValue(AuthPolicies.SessionTokenClaim) ?? string.Empty;
    private string CallerIp => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>The caller's own tokens, expired ones included.</summary>
    [HttpGet]
    public async Task<ActionResult<List<TokenInfo>>> GetOwn(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _tokens.ListOwn(CurrentUserId, cancellationToken));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list tokens");
            return Problem("Failed to load the tokens.");
        }
    }

    /// <summary>Every user's tokens: name, owner and last use only.</summary>
    [HttpGet("all")]
    [Authorize(Policy = AuthPolicies.AdminOnly)]
    public async Task<ActionResult<List<TokenOwnerInfo>>> GetAll(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _tokens.ListAll(cancellationToken));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to list all tokens");
            return Problem("Failed to load the tokens.");
        }
    }

    /// <summary>Creates a token. The value is in this response only.</summary>
    [HttpPost]
    public async Task<ActionResult<CreateTokenResponse>> Create([FromBody] CreateTokenRequest request, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        try
        {
            var result = await _tokens.Create(CurrentUserId, CurrentUsername, CurrentSessionToken, request.Name, request.Scope, request.ExpiresInDays, CallerIp, cancellationToken);
            return result.Status switch
            {
                TokenResultStatus.Ok => Ok(new CreateTokenResponse
                {
                    Id = result.Id,
                    Name = result.Name,
                    Scope = result.Scope,
                    ExpiresUtc = result.ExpiresUtc,
                    Token = result.Value!
                }),
                TokenResultStatus.NameTaken => Conflict(new { errors = new[] { result.Error } }),
                TokenResultStatus.Unauthorized => Unauthorized(),
                _ => BadRequest(new { errors = new[] { result.Error } })
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create token");
            return Problem("Failed to create the token.");
        }
    }

    /// <summary>Owner only: new value under the same name and scope; the old value stops at once.</summary>
    [HttpPost("{id:guid}/regenerate")]
    public async Task<ActionResult<TokenResponse>> Regenerate(Guid id, [FromBody] RegenerateTokenRequest? request, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        try
        {
            var result = await _tokens.Regenerate(id, CurrentUserId, CurrentUsername, request?.ExpiresInDays, CallerIp, cancellationToken);
            return result.Status switch
            {
                TokenResultStatus.Ok => Ok(new TokenResponse { Token = result.Value!, ExpiresUtc = result.ExpiresUtc }),
                TokenResultStatus.NotFound => NotFound(),
                _ => BadRequest(new { errors = new[] { result.Error } })
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to regenerate token");
            return Problem("Failed to regenerate the token.");
        }
    }

    /// <summary>Revokes a token: the owner, or an Admin for any token.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var isAdmin = User.IsInRole(UserRoles.Admin);
            if (!await _tokens.Revoke(id, CurrentUserId, CurrentUsername, isAdmin, CallerIp, cancellationToken))
                return NotFound();
            return Ok();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to revoke token");
            return Problem("Failed to revoke the token.");
        }
    }
}
