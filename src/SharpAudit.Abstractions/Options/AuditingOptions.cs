namespace SharpAudit.Abstractions.Options;

/// <summary>
/// Configures global behavior, filtering, truncation limits, and redaction rules for audit logging.
/// </summary>
public sealed class AuditingOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether audit logging is globally enabled. Defaults to <see langword="true"/>.
    /// </summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the application name recorded on generated audit logs.
    /// </summary>
    public string? ApplicationName { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether HTTP GET requests are audited by default. Defaults to <see langword="false"/>.
    /// </summary>
    public bool IsEnabledForGetRequests { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether scopes containing exceptions are always logged regardless of other filters. Defaults to <see langword="true"/>.
    /// </summary>
    public bool AlwaysLogOnException { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether non-HTTP scopes with no actions, entity changes, or exceptions are saved. Defaults to <see langword="false"/>.
    /// </summary>
    public bool SaveEmptyLogs { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether exceptions thrown while saving an audit log should be rethrown. Defaults to <see langword="false"/>.
    /// </summary>
    public bool ThrowOnSaveError { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether service methods without explicit auditing attributes are audited by default. Defaults to <see langword="true"/>.
    /// </summary>
    public bool DefaultAuditServiceMethods { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether HTTP query string parameters are included in logged URLs. Defaults to <see langword="false"/>.
    /// </summary>
    public bool IncludeQueryString { get; set; } = false;

    /// <summary>
    /// Gets or sets the maximum length for logged URLs before truncation. Defaults to 2048.
    /// </summary>
    public int MaxUrlLength { get; set; } = 2048;

    /// <summary>
    /// Gets or sets the maximum length for logged browser user-agent strings before truncation. Defaults to 512.
    /// </summary>
    public int MaxBrowserInfoLength { get; set; } = 512;

    /// <summary>
    /// Gets or sets the maximum length for serialized method parameters before truncation. Defaults to 4096.
    /// </summary>
    public int MaxParametersLength { get; set; } = 4096;

    /// <summary>
    /// Gets or sets the maximum length for serialized entity property values before truncation. Defaults to 2048.
    /// </summary>
    public int MaxPropertyValueLength { get; set; } = 2048;

    /// <summary>
    /// Gets or sets the maximum length for formatted exception entries before truncation. Defaults to 4096.
    /// </summary>
    public int MaxExceptionsLength { get; set; } = 4096;

    /// <summary>
    /// Gets the set of CLR types excluded from parameter and property serialization.
    /// </summary>
    public HashSet<Type> IgnoredTypes { get; } =
    [
        typeof(CancellationToken),
        typeof(Stream),
        typeof(byte[]),
        typeof(Delegate)
    ];

    /// <summary>
    /// Gets the case-insensitive set of property and parameter name substrings whose values are redacted.
    /// </summary>
    public HashSet<string> SensitivePropertyNames { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        "password",
        "secret",
        "token",
        "apikey",
        "authorization",
        "privatekey",
        "connectionstring",
        "cookie"
    };

    /// <summary>
    /// Gets the list of predicate selectors used to determine which entity types are audited when no explicit attribute is present.
    /// </summary>
    public List<Func<Type, bool>> EntityHistorySelectors { get; } = [];
}
