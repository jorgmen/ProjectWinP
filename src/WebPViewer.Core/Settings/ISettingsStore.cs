namespace WebPViewer.Core.Settings;

/// <summary>
/// Abstraction for persistent application settings.
/// </summary>
public interface ISettingsStore
{
    /// <summary>
    /// Retrieves a setting value by key. Returns <paramref name="defaultValue"/>
    /// if the key does not exist.
    /// </summary>
    /// <typeparam name="T">Type of the setting value.</typeparam>
    /// <param name="key">The setting key.</param>
    /// <param name="defaultValue">Default value to return if key is not found.</param>
    /// <returns>The setting value or default.</returns>
    T Get<T>(string key, T defaultValue);

    /// <summary>
    /// Sets a setting value by key.
    /// </summary>
    /// <typeparam name="T">Type of the setting value.</typeparam>
    /// <param name="key">The setting key.</param>
    /// <param name="value">The value to store.</param>
    void Set<T>(string key, T value);

    /// <summary>
    /// Persists all pending settings changes to storage before returning,
    /// so it can be used while the application is closing.
    /// </summary>
    void Save();
}
