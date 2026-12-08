namespace Onyx.App.Web.Services;

/// <summary>Settings for running your own Onyx server (section <c>Onyx</c>, e.g. <c>Onyx__AllowRegistration</c>).</summary>
public sealed class OnyxServerOptions
{
    public const string Section = "Onyx";

    /// <summary>
    /// Whether new accounts can be created, with a password or through an external login. Turn it off once your
    /// own accounts exist; existing users can still sign in.
    /// </summary>
    public bool AllowRegistration { get; set; } = true;

    /// <summary>Who runs this server (name and postal address), shown in the privacy policy.</summary>
    public string? Operator { get; set; }

    /// <summary>Contact address for privacy questions and data requests, shown in the privacy policy.</summary>
    public string? ContactEmail { get; set; }

    /// <summary>Where the server runs (country, or hosting provider and country), shown in the privacy policy.</summary>
    public string? HostingLocation { get; set; }

    /// <summary>The service that delivers emails, if any (e.g. "SMTP2GO, Australia"), shown in the privacy policy.</summary>
    public string? EmailProvider { get; set; }

    /// <summary>
    /// Email addresses of the accounts that run the community page: they create, edit and delete events
    /// (<c>Onyx__Admins__0=you@example.com</c>, <c>Onyx__Admins__1=...</c>).
    /// </summary>
    public List<string> Admins { get; set; } = [];

    public bool IsAdmin(string? email) =>
        email is not null && Admins.Any(a => string.Equals(a.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase));

    public const string RegistrationClosedMessage = "Registration is disabled on this server.";
}
