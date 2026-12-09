namespace pote.Config.Admin.Api.Auth;

/// <summary>
/// Token lifecycle notifications (singleton). <see cref="TokenInvalidated"/> fires when a token's value
/// stops working (regenerate or revoke), so state bound to the token (pending Proposed Changes) can be dropped.
/// </summary>
public interface ITokenEvents
{
    event Action<Guid>? TokenInvalidated;
    void RaiseTokenInvalidated(Guid tokenId);
}

public class TokenEvents : ITokenEvents
{
    private readonly ILogger<TokenEvents> _logger;

    public TokenEvents(ILogger<TokenEvents> logger)
    {
        _logger = logger;
    }

    public event Action<Guid>? TokenInvalidated;

    /// <summary>Calls every subscriber; a failing subscriber is logged and does not stop the others.</summary>
    public void RaiseTokenInvalidated(Guid tokenId)
    {
        var handlers = TokenInvalidated;
        if (handlers == null)
            return;
        foreach (var handler in handlers.GetInvocationList().Cast<Action<Guid>>())
        {
            try
            {
                handler(tokenId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "A TokenInvalidated subscriber failed for token {TokenId}", tokenId);
            }
        }
    }
}
