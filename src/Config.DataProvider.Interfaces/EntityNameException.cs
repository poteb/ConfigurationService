namespace pote.Config.DataProvider.Interfaces;

public enum EntityNameErrorKind
{
    /// <summary>The name is empty.</summary>
    Empty,

    /// <summary>Another row has the same name (see <see cref="EntityNames"/>).</summary>
    Taken
}

/// <summary>A save of an application or environment was refused because of its name; nothing was written. The message is for the user.</summary>
public class EntityNameException : Exception
{
    public EntityNameErrorKind Kind { get; }

    public EntityNameException(EntityNameErrorKind kind, string message) : base(message)
    {
        Kind = kind;
    }
}
