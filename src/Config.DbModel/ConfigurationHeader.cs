namespace pote.Config.DbModel;

public class ConfigurationHeader
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdateUtc { get; set; } = DateTime.UtcNow;
    public bool Deleted { get; set; }
    public bool IsActive { get; set; }
    public List<Configuration> Configurations { get; set; } = new();
    public bool IsJsonEncrypted { get; set; }
    public int Version { get; set; }
    public string? UpdatedBy { get; set; }
    public string? UpdatedByToken { get; set; }
    public string? ChangeNote { get; set; }
}