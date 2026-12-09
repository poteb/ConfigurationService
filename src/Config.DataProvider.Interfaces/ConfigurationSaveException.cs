namespace pote.Config.DataProvider.Interfaces;

public enum ConfigurationSaveErrorKind
{
    /// <summary>The header's version is not the expected version.</summary>
    VersionConflict,

    /// <summary>Another live header has the name (case-insensitive).</summary>
    NameTaken,

    /// <summary>A section id belongs to another header.</summary>
    SectionNotInHeader,

    /// <summary>The header to update does not exist or is deleted.</summary>
    HeaderNotFound,

    /// <summary>The database stamp changed since the change was computed.</summary>
    StampChanged
}

/// <summary>A configuration save was refused; the save transaction was rolled back.</summary>
public class ConfigurationSaveException : Exception
{
    public ConfigurationSaveErrorKind Kind { get; }

    public ConfigurationSaveException(ConfigurationSaveErrorKind kind, string? message = null)
        : base(message ?? DefaultMessage(kind))
    {
        Kind = kind;
    }

    private static string DefaultMessage(ConfigurationSaveErrorKind kind) => kind switch
    {
        ConfigurationSaveErrorKind.VersionConflict => "Version conflict: the configuration was changed by another save.",
        ConfigurationSaveErrorKind.NameTaken => "A configuration with this name already exists.",
        ConfigurationSaveErrorKind.SectionNotInHeader => "A section id belongs to another configuration.",
        ConfigurationSaveErrorKind.HeaderNotFound => "The configuration does not exist or is deleted.",
        ConfigurationSaveErrorKind.StampChanged => "The configurations changed since the change was computed.",
        _ => "The configuration save was refused."
    };
}
