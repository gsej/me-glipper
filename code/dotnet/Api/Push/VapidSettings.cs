namespace Api.Push;

/// <summary>
/// The server's VAPID identity for Web Push, from the <c>Vapid</c> config section. The key pair
/// is P-256, base64url-encoded (the public key uncompressed, 65 bytes; the private key 32
/// bytes). Changing the key pair invalidates every existing subscription. Validated once at
/// startup so a missing or bad config fails the deploy rather than the first push.
/// </summary>
public class VapidSettings
{
    public const string Section = "Vapid";

    public string PublicKey { get; }
    public string PrivateKey { get; }

    /// <summary>A contact for the push services, e.g. <c>mailto:someone@example.com</c>.</summary>
    public string Subject { get; }

    public VapidSettings(IConfiguration configuration)
    {
        var section = configuration.GetSection(Section);
        PublicKey = Required(section, "PublicKey");
        PrivateKey = Required(section, "PrivateKey");
        Subject = Required(section, "Subject");

        if (!Subject.StartsWith("mailto:", StringComparison.Ordinal)
            && !Subject.StartsWith("https://", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Vapid:Subject must be a mailto: or https: URL.");
        }
    }

    private static string Required(IConfigurationSection section, string key) =>
        section[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"{Section}:{key} configuration is missing.");
}
