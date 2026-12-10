using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.Admin.Api.Auth;

public enum TokenResultStatus
{
    Ok,
    /// <summary>A rule error (name, scope, expiry) or the owner is not active; see <see cref="TokenResult.Error"/>.</summary>
    Invalid,
    NameTaken,
    LimitReached,
    /// <summary>No such token, or the caller may not act on it.</summary>
    NotFound,
    /// <summary>The Session that asked no longer exists (for example a password reset revoked it).</summary>
    Unauthorized
}

/// <summary>
/// Outcome of create or regenerate. <see cref="Value"/> is set only on success and is the only
/// place the token value ever appears; it is never stored, logged or audited.
/// </summary>
public class TokenResult
{
    public TokenResultStatus Status { get; init; }
    public string? Error { get; init; }
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Scope { get; init; } = string.Empty;
    public DateTime ExpiresUtc { get; init; }
    public string? Value { get; init; }

    public static TokenResult Failed(TokenResultStatus status, string error) => new() { Status = status, Error = error };
}

/// <summary>
/// Personal Access Token lifecycle for the Local provider (spec: Personal Access Tokens, ADR-0006):
/// create, regenerate, revoke, list. Tokens are stored as SHA-256 hashes only.
/// </summary>
public class TokenService
{
    public const int MaxTokensPerUser = 10;
    public const int DefaultExpiresInDays = 30;
    public const int MaxExpiresInDays = 90;
    /// <summary>Expired tokens stay in the owner's list this long, then cleanup deletes them.</summary>
    public static readonly TimeSpan ExpiredRetention = TimeSpan.FromDays(30);

    private readonly IUserDataAccess _users;
    private readonly IAuditLogHandler _audit;
    private readonly ITokenEvents _events;
    private readonly ILogger<TokenService> _logger;

    public TokenService(IUserDataAccess users, IAuditLogHandler audit, ITokenEvents events, ILogger<TokenService> logger)
    {
        _users = users;
        _audit = audit;
        _events = events;
        _logger = logger;
    }

    /// <param name="sessionToken">The Session that asks; the token is inserted only while it still exists.</param>
    public async Task<TokenResult> Create(Guid userId, string username, string sessionToken, string? name, string? scope, int? expiresInDays, string callerIp, CancellationToken cancellationToken)
    {
        var nameError = TokenNameRules.Validate(name, out var trimmedName);
        if (nameError != null)
            return TokenResult.Failed(TokenResultStatus.Invalid, nameError);
        if (scope == null || !TokenScopes.IsValid(scope))
            return TokenResult.Failed(TokenResultStatus.Invalid, $"Scope must be {TokenScopes.Read} or {TokenScopes.ReadWrite}.");
        var daysError = ValidateDays(expiresInDays, out var days);
        if (daysError != null)
            return TokenResult.Failed(TokenResultStatus.Invalid, daysError);

        await CleanupBestEffort(cancellationToken);

        var now = DateTime.UtcNow;
        var value = TokenFormat.Create();
        var token = new PersonalAccessToken
        {
            UserId = userId,
            Name = trimmedName,
            TokenHash = TokenFormat.Hash(value),
            Scope = scope,
            CreatedUtc = now,
            ExpiresUtc = now.AddDays(days)
        };

        switch (await _users.InsertToken(token, MaxTokensPerUser, sessionToken, cancellationToken))
        {
            case TokenInsertResult.Created:
                break;
            case TokenInsertResult.NameTaken:
                return TokenResult.Failed(TokenResultStatus.NameTaken, "You already have a token with that name.");
            case TokenInsertResult.LimitReached:
                return TokenResult.Failed(TokenResultStatus.LimitReached, $"You can have at most {MaxTokensPerUser} tokens. Revoke one first.");
            case TokenInsertResult.SessionNotFound:
                return TokenResult.Failed(TokenResultStatus.Unauthorized, "Your session has ended. Log in again.");
            default:
                return TokenResult.Failed(TokenResultStatus.Invalid, "Your user is not active.");
        }

        await AuditBestEffort(token.Id, callerIp, username, "TokenCreated", $"{token.Name} ({token.Scope}, expires {token.ExpiresUtc:O})");
        return new TokenResult
        {
            Status = TokenResultStatus.Ok,
            Id = token.Id,
            Name = token.Name,
            Scope = token.Scope,
            ExpiresUtc = token.ExpiresUtc,
            Value = value
        };
    }

    /// <summary>Owner only: new value and expiry on the same row; the old value stops at once. Works on an expired token.</summary>
    public async Task<TokenResult> Regenerate(Guid tokenId, Guid ownerId, string ownerUsername, int? expiresInDays, string callerIp, CancellationToken cancellationToken)
    {
        var daysError = ValidateDays(expiresInDays, out var days);
        if (daysError != null)
            return TokenResult.Failed(TokenResultStatus.Invalid, daysError);

        var token = await _users.GetToken(tokenId, cancellationToken);
        if (token == null || token.UserId != ownerId)
            return TokenResult.Failed(TokenResultStatus.NotFound, "Token not found.");

        var value = TokenFormat.Create();
        var expiresUtc = DateTime.UtcNow.AddDays(days);
        if (!await _users.RegenerateToken(tokenId, ownerId, TokenFormat.Hash(value), expiresUtc, cancellationToken))
            return TokenResult.Failed(TokenResultStatus.NotFound, "Token not found.");

        _events.RaiseTokenInvalidated(tokenId);
        await AuditBestEffort(tokenId, callerIp, ownerUsername, "TokenRegenerated", $"{token.Name} (expires {expiresUtc:O})");
        return new TokenResult
        {
            Status = TokenResultStatus.Ok,
            Id = tokenId,
            Name = token.Name,
            Scope = token.Scope,
            ExpiresUtc = expiresUtc,
            Value = value
        };
    }

    /// <summary>The owner revokes own tokens; an Admin revokes any token. False when not found or not allowed.</summary>
    public async Task<bool> Revoke(Guid tokenId, Guid actingUserId, string actingUsername, bool isAdmin, string callerIp, CancellationToken cancellationToken)
    {
        var token = await _users.GetToken(tokenId, cancellationToken);
        if (token == null)
            return false;
        var byOwner = token.UserId == actingUserId;
        if (!byOwner && !isAdmin)
            return false;

        if (!await _users.DeleteToken(tokenId, cancellationToken))
            return false;

        _events.RaiseTokenInvalidated(tokenId);
        await AuditBestEffort(tokenId, callerIp, actingUsername, "TokenRevoked", byOwner ? "by owner" : $"by admin {actingUsername}");
        return true;
    }

    public async Task<List<TokenInfo>> ListOwn(Guid userId, CancellationToken cancellationToken)
    {
        var tokens = await _users.GetTokensForUser(userId, cancellationToken);
        return tokens.Select(t => new TokenInfo
        {
            Id = t.Id,
            Name = t.Name,
            Scope = t.Scope,
            CreatedUtc = t.CreatedUtc,
            ExpiresUtc = t.ExpiresUtc,
            LastUsedUtc = t.LastUsedUtc
        }).ToList();
    }

    /// <summary>Admin view: name, owner and last use only (no scope, no expiry).</summary>
    public async Task<List<TokenOwnerInfo>> ListAll(CancellationToken cancellationToken)
    {
        var tokens = await _users.GetAllTokens(cancellationToken);
        return tokens.Select(t => new TokenOwnerInfo
        {
            Id = t.Id,
            Name = t.Name,
            Owner = t.Owner,
            LastUsedUtc = t.LastUsedUtc
        }).ToList();
    }

    private static string? ValidateDays(int? expiresInDays, out int days)
    {
        days = expiresInDays ?? DefaultExpiresInDays;
        return days is < 1 or > MaxExpiresInDays
            ? $"Expiry must be between 1 and {MaxExpiresInDays} days."
            : null;
    }

    private async Task CleanupBestEffort(CancellationToken cancellationToken)
    {
        try
        {
            await _users.CleanupExpiredTokens(DateTime.UtcNow - ExpiredRetention, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Cleanup of expired Personal Access Tokens failed");
        }
    }

    /// <summary>An audit failure is logged but never turns a completed operation into an error (as AuditLogger does).</summary>
    private async Task AuditBestEffort(Guid tokenId, string callerIp, string username, string action, string content)
    {
        try
        {
            await _audit.AuditLogToken(tokenId.ToString(), callerIp, username, action, content);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Audit write failed for action {Action} on token {TokenId}", action, tokenId);
        }
    }
}
