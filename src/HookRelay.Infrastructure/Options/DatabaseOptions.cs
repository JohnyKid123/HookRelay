namespace HookRelay.Infrastructure.Options;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Sqlite (default) or PostgreSQL.</summary>
    public string Provider { get; set; } = "Sqlite";
}
