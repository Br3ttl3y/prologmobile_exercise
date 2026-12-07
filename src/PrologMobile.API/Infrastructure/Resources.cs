using System.Globalization;
using System.Resources;

namespace PrologMobile.API.Infrastructure;

/// <summary>
/// Localizable messages for the SDK. The single source of truth is <c>Resources.resx</c>;
/// this class only provides typed access, so a message can be translated by adding a
/// satellite resource file (e.g. Resources.fr.resx) without touching any code.
/// </summary>
internal static class Resources
{
    private static readonly ResourceManager Catalog = new("PrologMobile.API.Infrastructure.Resources", typeof(Resources).Assembly);

    private static string Get(string key) =>
        Catalog.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new MissingManifestResourceException(key);

    // ---- InventoryApiSettings validation (thrown at settings construction) ----

    internal static string SettingsBaseUrlInvalid => Get("SettingsBaseUrlInvalid");

    internal static string SettingsApiKeyRequired => Get("SettingsApiKeyRequired");

    internal static string SettingsPageSizeOutOfRange => Get("SettingsPageSizeOutOfRange");

    internal static string SettingsMaxPagesOutOfRange => Get("SettingsMaxPagesOutOfRange");

    internal static string SettingsMaxRetriesOutOfRange => Get("SettingsMaxRetriesOutOfRange");

    // ---- Fetch warnings (surfaced in InventoryDataset.Warnings) ----

    internal static string EmptyPageWarning => Get("EmptyPageWarning");

    internal static string ReportedTotalReachedWarning => Get("ReportedTotalReachedWarning");

    internal static string SafetyCapWarning => Get("SafetyCapWarning");

    internal static string CompletenessCheckWarning => Get("CompletenessCheckWarning");

    internal static string DuplicateIdsWarning => Get("DuplicateIdsWarning");

    // ---- Failure messages (surfaced in InventoryApiException) ----

    internal static string RequestTimedOut => Get("RequestTimedOut");

    internal static string UpstreamReturnedStatus => Get("UpstreamReturnedStatus");

    internal static string RetriesExhausted => Get("RetriesExhausted");

    // ---- RequestAdapter messages ----

    internal static string BodyDeserializedToNull => Get("BodyDeserializedToNull");

    internal static string MalformedJsonBody => Get("MalformedJsonBody");
}
