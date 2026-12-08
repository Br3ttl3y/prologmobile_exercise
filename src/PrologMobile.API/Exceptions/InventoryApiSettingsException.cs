namespace PrologMobile.API.Exceptions;

/// <summary>
/// Raised when an <see cref="PrologMobile.API.Configuration.InventoryApiSettings"/> object cannot be constructed: a missing
/// API key, a page size outside the upstream's accepted range, and so on. A configuration
/// problem is not an upstream failure — it gets its own type so callers can tell "our config
/// is wrong" from "their server misbehaved".
/// </summary>
internal sealed class InventoryApiSettingsException : Exception
{
    internal InventoryApiSettingsException(string message) : base(message) { }
}
