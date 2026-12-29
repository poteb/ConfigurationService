namespace pote.Config.DataProvider.Interfaces;

public enum ApiKeyErrorKind
{
    /// <summary>The stored key is not the one that the client loaded, or it is deleted.</summary>
    Changed,

    /// <summary>The new key cannot be stored, or there is nothing to change.</summary>
    Invalid
}

/// <summary>A write of an API key was refused; nothing was written. The message is for the user and never holds a key.</summary>
public class ApiKeyException : Exception
{
    public ApiKeyErrorKind Kind { get; }

    public ApiKeyException(ApiKeyErrorKind kind, string message) : base(message)
    {
        Kind = kind;
    }
}
