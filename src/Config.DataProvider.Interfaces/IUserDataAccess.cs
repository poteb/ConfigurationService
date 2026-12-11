using pote.Config.DbModel;

namespace pote.Config.DataProvider.Interfaces;

/// <summary>Result of validating a session token: the session joined with its live user row.</summary>
public class SessionUser
{
    public Guid UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public bool IsGuest { get; set; }
    public DateTime ExpiresUtc { get; set; }
}

/// <summary>Result of a token lookup by hash: the token joined with its live (not deleted, not guest) user row.</summary>
public class TokenUser
{
    public Guid TokenId { get; set; }
    public string TokenName { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public byte[] TokenHash { get; set; } = [];
    public Guid UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public DateTime ExpiresUtc { get; set; }
}

/// <summary>A token with its owner's username, for the Admin "All users" list.</summary>
public class TokenWithOwner
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public Guid UserId { get; set; }
    public string Owner { get; set; } = string.Empty;
    public DateTime? LastUsedUtc { get; set; }
}

public enum TokenInsertResult
{
    Created,
    /// <summary>The owner is soft-deleted, missing or the guest.</summary>
    UserNotLive,
    LimitReached,
    /// <summary>The owner already has a token with this name (case-insensitive).</summary>
    NameTaken,
    /// <summary>The Session that asked for the token no longer exists (for example a password reset revoked it).</summary>
    SessionNotFound
}

public interface IUserDataAccess
{
    // Users
    /// <summary>All rows including soft-deleted (guest resurrection triggers only on zero).</summary>
    Task<int> CountUsers(CancellationToken cancellationToken);
    /// <summary>All users including soft-deleted ones.</summary>
    Task<List<User>> GetUsers(CancellationToken cancellationToken);
    /// <summary>Case-insensitive lookup, including soft-deleted users.</summary>
    Task<User?> GetUserByUsername(string username, CancellationToken cancellationToken);
    Task<User?> GetUserById(Guid id, CancellationToken cancellationToken);
    /// <summary>For guest rows the insert is idempotent: losing a duplicate-key race counts as success.</summary>
    Task InsertUser(User user, CancellationToken cancellationToken);
    /// <summary>Soft delete plus session/reset/token revocation. Returns false when blocked (last active admin).</summary>
    Task<bool> SoftDeleteUser(Guid id, CancellationToken cancellationToken);
    Task RestoreUser(Guid id, CancellationToken cancellationToken);
    /// <summary>Only valid on an already soft-deleted row; FKs cascade sessions/resets.</summary>
    Task PermanentlyDeleteUser(Guid id, CancellationToken cancellationToken);
    /// <summary>Hard-deletes the guest row; FK cascade revokes guest sessions.</summary>
    Task HardDeleteGuest(CancellationToken cancellationToken);
    /// <summary>Returns false when blocked (demoting the last active admin).</summary>
    Task<bool> UpdateRole(Guid id, string role, CancellationToken cancellationToken);
    Task UpdateLastLogin(Guid id, DateTime utc, CancellationToken cancellationToken);
    /// <summary>When expectedOldHash is set, only updates if the stored hash still matches (concurrent-change guard). Returns whether a row was updated.</summary>
    Task<bool> UpdatePasswordHash(Guid id, string newHash, string? expectedOldHash, CancellationToken cancellationToken);

    // Invites
    Task<List<UserInvite>> GetInvites(CancellationToken cancellationToken);
    /// <summary>Replaces any existing invite for the same username.</summary>
    Task UpsertInvite(UserInvite invite, CancellationToken cancellationToken);
    /// <summary>Returns the deleted invite's Id, or null when no invite existed (used for audit).</summary>
    Task<Guid?> DeleteInvite(string username, CancellationToken cancellationToken);
    /// <summary>Atomically consumes (deletes and returns) an unexpired invite. Null when missing or expired.</summary>
    Task<UserInvite?> ConsumeInvite(string token, CancellationToken cancellationToken);

    // Password resets
    /// <summary>Replaces any existing reset for the same user.</summary>
    Task UpsertReset(PasswordReset reset, CancellationToken cancellationToken);
    /// <summary>Atomically consumes (deletes and returns) an unexpired reset. Null when missing or expired.</summary>
    Task<PasswordReset?> ConsumeReset(string token, CancellationToken cancellationToken);
    Task DeleteResetsForUser(Guid userId, CancellationToken cancellationToken);

    // Sessions
    Task InsertSession(Session session, CancellationToken cancellationToken);
    /// <summary>Joins session to user; null when missing, expired, or the user is soft-deleted.</summary>
    Task<SessionUser?> GetSessionUser(string token, CancellationToken cancellationToken);
    Task DeleteSession(string token, CancellationToken cancellationToken);
    Task DeleteSessionsForUser(Guid userId, CancellationToken cancellationToken);
    Task DeleteOtherSessionsForUser(Guid userId, string keepToken, CancellationToken cancellationToken);

    /// <summary>Removes expired sessions/invites/resets in bounded batches. Expiry stays authoritative at validation regardless.</summary>
    Task CleanupExpired(CancellationToken cancellationToken);

    /// <summary>
    /// Password reset redemption, in one transaction: sets the new password hash (this locks the user row) and
    /// deletes the user's Sessions and Personal Access Tokens. Either all of it commits or none of it. False when
    /// the user row does not exist.
    /// </summary>
    Task<bool> ResetPasswordAndRevokeCredentials(Guid userId, string newHash, CancellationToken cancellationToken);

    // Personal Access Tokens (only hashes are stored)
    /// <summary>
    /// In one transaction: locks the owner row and checks it is live (not deleted, not guest), checks that the
    /// issuing Session (<paramref name="sessionToken"/>, of the owner) still exists, checks the per-user limit and
    /// the name (case-insensitive), then inserts. The Session check runs under the owner-row lock that
    /// <see cref="ResetPasswordAndRevokeCredentials"/> also takes, so a token cannot be inserted after a reset
    /// revoked the Session that asked for it.
    /// </summary>
    Task<TokenInsertResult> InsertToken(PersonalAccessToken token, int maxPerUser, string sessionToken, CancellationToken cancellationToken);
    /// <summary>
    /// New hash and expiry on the same row (same Id), LastUsedUtc cleared. False when the token does not
    /// exist, belongs to another user, or the owner is not live. Works on an expired token.
    /// </summary>
    Task<bool> RegenerateToken(Guid tokenId, Guid ownerId, byte[] newHash, DateTime expiresUtc, CancellationToken cancellationToken);
    /// <summary>Null when missing, expired at <paramref name="now"/>, or the owner is soft-deleted or the guest.</summary>
    Task<TokenUser?> GetTokenUser(byte[] tokenHash, DateTime now, CancellationToken cancellationToken);
    /// <summary>All the user's tokens, expired ones included.</summary>
    Task<List<PersonalAccessToken>> GetTokensForUser(Guid userId, CancellationToken cancellationToken);
    Task<List<TokenWithOwner>> GetAllTokens(CancellationToken cancellationToken);
    Task<PersonalAccessToken?> GetToken(Guid id, CancellationToken cancellationToken);
    Task<bool> DeleteToken(Guid id, CancellationToken cancellationToken);
    Task DeleteTokensForUser(Guid userId, CancellationToken cancellationToken);
    /// <summary>Sets LastUsedUtc = now, at most once per minute per token (guarded update).</summary>
    Task TouchTokenLastUsed(Guid id, DateTime now, CancellationToken cancellationToken);
    /// <summary>Deletes tokens that expired before <paramref name="cutoff"/>, in a bounded batch.</summary>
    Task CleanupExpiredTokens(DateTime cutoff, CancellationToken cancellationToken);
}
