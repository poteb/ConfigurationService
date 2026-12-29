namespace pote.Config.DataProvider.Interfaces;

public enum EntityNameErrorKind
{
    /// <summary>The name is empty.</summary>
    Empty,

    /// <summary>Another row has the same name (see <see cref="EntityNames"/>).</summary>
    Taken,

    /// <summary>The name does not fit in the column. Only checked for API keys.</summary>
    TooLong
}

/// <summary>A save of an application, environment or API key was refused because of its name; nothing was written. The message is for the user.</summary>
public class EntityNameException : Exception
{
    public EntityNameErrorKind Kind { get; }

    public EntityNameException(EntityNameErrorKind kind, string message) : base(message)
    {
        Kind = kind;
    }
}
