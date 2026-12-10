using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using pote.Config.Admin.Api.Auth;
using pote.Config.DataProvider.Interfaces;
using pote.Config.DbModel;

namespace pote.Config.UnitTests.Mcp;

/// <summary>
/// In-memory user store for the Admin API test host: users, sessions, Personal Access Tokens, invites and
/// resets, with the same live-user rules as the SqlServer provider. Thread-safe. The helpers set up state
/// directly (no audit, no rules); <see cref="GetTokenUserCalls"/> counts token lookups.
/// </summary>
public class FakeUserDataAccess : IUserDataAccess
{
    private readonly object _lock = new();
    private readonly List<User> _users = new();
    private readonly List<Session> _sessions = new();
    private readonly List<PersonalAccessToken> _tokens = new();
    private readonly List<UserInvite> _invites = new();
    private readonly List<PasswordReset> _resets = new();
    private int _getTokenUserCalls;

    /// <summary>How many times <see cref="GetTokenUser"/> ran.</summary>
    public int GetTokenUserCalls => Volatile.Read(ref _getTokenUserCalls);

    // ---- Test helpers -------------------------------------------------------------------------

    public User AddUser(string username, string role = UserRoles.User, bool guest = false)
    {
        var user = new User { Username = username, Role = role, IsGuest = guest, PasswordHash = "not-used" };
        lock (_lock) _users.Add(user);
        return user;
    }

    /// <summary>Adds a Session for the user and returns its token (valid for one hour).</summary>
    public string AddSession(User user)
    {
        var session = new Session { Token = TokenGenerator.NewToken(), UserId = user.Id, ExpiresUtc = DateTime.UtcNow.AddHours(1) };
        lock (_lock) _sessions.Add(session);
        return session.Token;
    }

    /// <summary>Adds a token row and returns the raw value (only the hash is stored).</summary>
    public string AddToken(User user, string scope = TokenScopes.ReadWrite, DateTime? expiresUtc = null, string? name = null)
        => AddTokenRow(user, scope, expiresUtc, name).Value;

    /// <summary>Adds a token row and returns the row and the raw value.</summary>
    public (PersonalAccessToken Token, string Value) AddTokenRow(User user, string scope = TokenScopes.ReadWrite, DateTime? expiresUtc = null, string? name = null)
    {
        var value = TokenFormat.Create();
        var token = new PersonalAccessToken
        {
            UserId = user.Id,
            Name = name ?? "token-" + Guid.NewGuid().ToString("N")[..8],
            TokenHash = TokenFormat.Hash(value),
            Scope = scope,
            ExpiresUtc = expiresUtc ?? DateTime.UtcNow.AddDays(30)
        };
        lock (_lock) _tokens.Add(token);
        return (token, value);
    }

    /// <summary>New value on the same row (same Id); the old value stops working. Returns the new raw value.</summary>
    public string Regenerate(Guid tokenId, DateTime? expiresUtc = null)
    {
        var value = TokenFormat.Create();
        lock (_lock)
        {
            var token = _tokens.Single(t => t.Id == tokenId);
            token.TokenHash = TokenFormat.Hash(value);
            token.ExpiresUtc = expiresUtc ?? DateTime.UtcNow.AddDays(30);
            token.LastUsedUtc = null;
        }
        return value;
    }

    /// <summary>Marks the user row deleted and keeps its tokens, so the live-user check is what refuses them.</summary>
    public void SoftDelete(User user)
    {
        lock (_lock) Find(user.Id)!.Deleted = true;
    }

    public PersonalAccessToken? FindToken(Guid id)
    {
        lock (_lock) return _tokens.FirstOrDefault(t => t.Id == id);
    }

    private User? Find(Guid id) => _users.FirstOrDefault(u => u.Id == id);

    private bool IsLive(Guid userId) => Find(userId) is { Deleted: false, IsGuest: false };

    // ---- Users --------------------------------------------------------------------------------

    public Task<int> CountUsers(CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_users.Count);
    }

    public Task<List<User>> GetUsers(CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_users.ToList());
    }

    public Task<User?> GetUserByUsername(string username, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_users.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase)));
    }

    public Task<User?> GetUserById(Guid id, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(Find(id));
    }

    public Task InsertUser(User user, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (_users.Any(u => string.Equals(u.Username, user.Username, StringComparison.OrdinalIgnoreCase)))
            {
                if (user.IsGuest)
                    return Task.CompletedTask;
                throw new InvalidOperationException("Username taken");
            }
            _users.Add(user);
        }
        return Task.CompletedTask;
    }

    public Task<bool> SoftDeleteUser(Guid id, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var user = Find(id);
            if (user == null)
                return Task.FromResult(false);
            if (user.Role == UserRoles.Admin && !user.IsGuest &&
                !_users.Any(u => u.Id != id && u.Role == UserRoles.Admin && !u.Deleted && !u.IsGuest))
                return Task.FromResult(false);
            user.Deleted = true;
            _sessions.RemoveAll(s => s.UserId == id);
            _resets.RemoveAll(r => r.UserId == id);
            _tokens.RemoveAll(t => t.UserId == id);
            return Task.FromResult(true);
        }
    }

    public Task RestoreUser(Guid id, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var user = Find(id);
            if (user != null) user.Deleted = false;
        }
        return Task.CompletedTask;
    }

    public Task PermanentlyDeleteUser(Guid id, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _users.RemoveAll(u => u.Id == id && u.Deleted);
            RemoveOrphans();
        }
        return Task.CompletedTask;
    }

    public Task HardDeleteGuest(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _users.RemoveAll(u => u.IsGuest);
            RemoveOrphans();
        }
        return Task.CompletedTask;
    }

    private void RemoveOrphans()
    {
        _sessions.RemoveAll(s => Find(s.UserId) == null);
        _resets.RemoveAll(r => Find(r.UserId) == null);
        _tokens.RemoveAll(t => Find(t.UserId) == null);
    }

    public Task<bool> UpdateRole(Guid id, string role, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var user = Find(id);
            if (user == null)
                return Task.FromResult(false);
            if (user.Role == UserRoles.Admin && role != UserRoles.Admin &&
                !_users.Any(u => u.Id != id && u.Role == UserRoles.Admin && !u.Deleted && !u.IsGuest))
                return Task.FromResult(false);
            user.Role = role;
            return Task.FromResult(true);
        }
    }

    public Task UpdateLastLogin(Guid id, DateTime utc, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var user = Find(id);
            if (user != null) user.LastLoginUtc = utc;
        }
        return Task.CompletedTask;
    }

    public Task<bool> UpdatePasswordHash(Guid id, string newHash, string? expectedOldHash, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var user = Find(id);
            if (user == null || (expectedOldHash != null && user.PasswordHash != expectedOldHash))
                return Task.FromResult(false);
            user.PasswordHash = newHash;
            return Task.FromResult(true);
        }
    }

    // ---- Invites and resets -------------------------------------------------------------------

    public Task<List<UserInvite>> GetInvites(CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_invites.ToList());
    }

    public Task UpsertInvite(UserInvite invite, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _invites.RemoveAll(i => string.Equals(i.Username, invite.Username, StringComparison.OrdinalIgnoreCase));
            _invites.Add(invite);
        }
        return Task.CompletedTask;
    }

    public Task<Guid?> DeleteInvite(string username, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var invite = _invites.FirstOrDefault(i => string.Equals(i.Username, username, StringComparison.OrdinalIgnoreCase));
            if (invite == null)
                return Task.FromResult<Guid?>(null);
            _invites.Remove(invite);
            return Task.FromResult<Guid?>(invite.Id);
        }
    }

    public Task<UserInvite?> ConsumeInvite(string token, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var invite = _invites.FirstOrDefault(i => i.Token == token);
            if (invite == null)
                return Task.FromResult<UserInvite?>(null);
            _invites.Remove(invite);
            return Task.FromResult(invite.ExpiresUtc > DateTime.UtcNow ? invite : null);
        }
    }

    public Task UpsertReset(PasswordReset reset, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _resets.RemoveAll(r => r.UserId == reset.UserId);
            _resets.Add(reset);
        }
        return Task.CompletedTask;
    }

    public Task<PasswordReset?> ConsumeReset(string token, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var reset = _resets.FirstOrDefault(r => r.Token == token);
            if (reset == null)
                return Task.FromResult<PasswordReset?>(null);
            _resets.Remove(reset);
            return Task.FromResult(reset.ExpiresUtc > DateTime.UtcNow ? reset : null);
        }
    }

    public Task DeleteResetsForUser(Guid userId, CancellationToken cancellationToken)
    {
        lock (_lock) _resets.RemoveAll(r => r.UserId == userId);
        return Task.CompletedTask;
    }

    // ---- Sessions -----------------------------------------------------------------------------

    public Task InsertSession(Session session, CancellationToken cancellationToken)
    {
        lock (_lock) _sessions.Add(session);
        return Task.CompletedTask;
    }

    public Task<SessionUser?> GetSessionUser(string token, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var session = _sessions.FirstOrDefault(s => s.Token == token && s.ExpiresUtc > DateTime.UtcNow);
            var user = session == null ? null : Find(session.UserId);
            if (session == null || user == null || user.Deleted)
                return Task.FromResult<SessionUser?>(null);
            return Task.FromResult<SessionUser?>(new SessionUser
            {
                UserId = user.Id, Username = user.Username, Role = user.Role, IsGuest = user.IsGuest, ExpiresUtc = session.ExpiresUtc
            });
        }
    }

    public Task DeleteSession(string token, CancellationToken cancellationToken)
    {
        lock (_lock) _sessions.RemoveAll(s => s.Token == token);
        return Task.CompletedTask;
    }

    public Task DeleteSessionsForUser(Guid userId, CancellationToken cancellationToken)
    {
        lock (_lock) _sessions.RemoveAll(s => s.UserId == userId);
        return Task.CompletedTask;
    }

    public Task DeleteOtherSessionsForUser(Guid userId, string keepToken, CancellationToken cancellationToken)
    {
        lock (_lock) _sessions.RemoveAll(s => s.UserId == userId && s.Token != keepToken);
        return Task.CompletedTask;
    }

    public Task CleanupExpired(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            _sessions.RemoveAll(s => s.ExpiresUtc <= now);
            _invites.RemoveAll(i => i.ExpiresUtc <= now);
            _resets.RemoveAll(r => r.ExpiresUtc <= now);
        }
        return Task.CompletedTask;
    }

    public Task<bool> ResetPasswordAndRevokeCredentials(Guid userId, string newHash, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var user = _users.FirstOrDefault(u => u.Id == userId);
            if (user == null)
                return Task.FromResult(false);
            user.PasswordHash = newHash;
            _sessions.RemoveAll(s => s.UserId == userId);
            _tokens.RemoveAll(t => t.UserId == userId);
        }
        return Task.FromResult(true);
    }

    // ---- Personal Access Tokens ---------------------------------------------------------------

    public Task<TokenInsertResult> InsertToken(PersonalAccessToken token, int maxPerUser, string sessionToken, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!IsLive(token.UserId))
                return Task.FromResult(TokenInsertResult.UserNotLive);
            if (!_sessions.Any(s => s.Token == sessionToken && s.UserId == token.UserId))
                return Task.FromResult(TokenInsertResult.SessionNotFound);
            var own = _tokens.Where(t => t.UserId == token.UserId).ToList();
            if (own.Count >= maxPerUser)
                return Task.FromResult(TokenInsertResult.LimitReached);
            if (own.Any(t => string.Equals(t.Name, token.Name, StringComparison.OrdinalIgnoreCase)))
                return Task.FromResult(TokenInsertResult.NameTaken);
            _tokens.Add(token);
            return Task.FromResult(TokenInsertResult.Created);
        }
    }

    public Task<bool> RegenerateToken(Guid tokenId, Guid ownerId, byte[] newHash, DateTime expiresUtc, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var token = _tokens.FirstOrDefault(t => t.Id == tokenId && t.UserId == ownerId);
            if (token == null || !IsLive(ownerId))
                return Task.FromResult(false);
            token.TokenHash = newHash;
            token.ExpiresUtc = expiresUtc;
            token.LastUsedUtc = null;
            return Task.FromResult(true);
        }
    }

    public Task<TokenUser?> GetTokenUser(byte[] tokenHash, DateTime now, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _getTokenUserCalls);
        lock (_lock)
        {
            var token = _tokens.FirstOrDefault(t => t.TokenHash.AsSpan().SequenceEqual(tokenHash));
            if (token == null || token.ExpiresUtc <= now || !IsLive(token.UserId))
                return Task.FromResult<TokenUser?>(null);
            var user = Find(token.UserId)!;
            return Task.FromResult<TokenUser?>(new TokenUser
            {
                TokenId = token.Id,
                TokenName = token.Name,
                Scope = token.Scope,
                TokenHash = token.TokenHash.ToArray(),
                UserId = user.Id,
                Username = user.Username,
                Role = user.Role,
                ExpiresUtc = token.ExpiresUtc
            });
        }
    }

    public Task<List<PersonalAccessToken>> GetTokensForUser(Guid userId, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_tokens.Where(t => t.UserId == userId).ToList());
    }

    public Task<List<TokenWithOwner>> GetAllTokens(CancellationToken cancellationToken)
    {
        lock (_lock)
            return Task.FromResult(_tokens.Select(t => new TokenWithOwner
            {
                Id = t.Id, Name = t.Name, UserId = t.UserId, Owner = Find(t.UserId)?.Username ?? string.Empty, LastUsedUtc = t.LastUsedUtc
            }).ToList());
    }

    public Task<PersonalAccessToken?> GetToken(Guid id, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_tokens.FirstOrDefault(t => t.Id == id));
    }

    public Task<bool> DeleteToken(Guid id, CancellationToken cancellationToken)
    {
        lock (_lock) return Task.FromResult(_tokens.RemoveAll(t => t.Id == id) > 0);
    }

    public Task DeleteTokensForUser(Guid userId, CancellationToken cancellationToken)
    {
        lock (_lock) _tokens.RemoveAll(t => t.UserId == userId);
        return Task.CompletedTask;
    }

    public Task TouchTokenLastUsed(Guid id, DateTime now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var token = _tokens.FirstOrDefault(t => t.Id == id);
            if (token != null && (token.LastUsedUtc == null || token.LastUsedUtc < now.AddMinutes(-1)))
                token.LastUsedUtc = now;
        }
        return Task.CompletedTask;
    }

    public Task CleanupExpiredTokens(DateTime cutoff, CancellationToken cancellationToken)
    {
        lock (_lock) _tokens.RemoveAll(t => t.ExpiresUtc < cutoff);
        return Task.CompletedTask;
    }
}
