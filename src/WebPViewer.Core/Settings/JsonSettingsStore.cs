using System.Collections.Concurrent;
using System.Text.Json;

namespace WebPViewer.Core.Settings;

/// <summary>
/// File-based settings store using JSON serialization.
/// Settings are stored in a JSON file in the application data directory.
/// </summary>
public class JsonSettingsStore : ISettingsStore
{
    private readonly string _filePath;
    private readonly ConcurrentDictionary<string, JsonElement> _settings = new();
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    /// <summary>
    /// Creates a new JSON settings store.
    /// </summary>
    /// <param name="filePath">Path to the JSON settings file.</param>
    public JsonSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;

        LoadFromDisk();
    }

    /// <inheritdoc />
    public T Get<T>(string key, T defaultValue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (!_settings.TryGetValue(key, out var element))
        {
            return defaultValue;
        }

        try
        {
            return element.Deserialize<T>() ?? defaultValue;
        }
        catch (JsonException)
        {
            return defaultValue;
        }
    }

    /// <inheritdoc />
    public void Set<T>(string key, T value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var json = JsonSerializer.SerializeToElement(value);
        _settings[key] = json;
    }

    /// <inheritdoc />
    public async Task SaveAsync()
    {
        await _saveLock.WaitAsync();
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
            };

            var json = JsonSerializer.Serialize(_settings, options);
            await File.WriteAllTextAsync(_filePath, json);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private void LoadFromDisk()
    {
        if (!File.Exists(_filePath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_filePath);
            var dictionary = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);

            if (dictionary is not null)
            {
                foreach (var kvp in dictionary)
                {
                    _settings[kvp.Key] = kvp.Value;
                }
            }
        }
        catch (JsonException)
        {
            // Corrupted settings file — start fresh
        }
    }
}
