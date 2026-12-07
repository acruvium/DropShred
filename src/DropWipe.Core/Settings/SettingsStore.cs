using System.Text.Json;
using DropWipe.Core.Jobs;

namespace DropWipe.Core.Settings;

public sealed class SettingsStore
{
    private readonly string _filePath;
    private readonly string _logPath;

    public SettingsStore(string? customDirectory = null)
    {
        string dir = customDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "DropWipe");
        _filePath = Path.Combine(dir, "settings.json");
        _logPath = Path.Combine(dir, "history.log");
    }

    public string SettingsFilePath => _filePath;
    public string LogFilePath => _logPath;

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
                return new AppSettings();

            string json = File.ReadAllText(_filePath);
            var settings = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings);
            if (settings is null)
                return new AppSettings();

            settings.Normalize();
            return settings;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();

        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        string json = JsonSerializer.Serialize(settings, AppSettingsJsonContext.Default.AppSettings);
        string tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _filePath, overwrite: true);
    }

    /// <summary>
    /// Appends an anonymized operation summary without any file or folder names (spec section 7).
    /// </summary>
    public void AppendOperationLog(WipeMode mode, string algorithmId, WipeResult result)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_logPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string reasons = result.Issues.Count == 0
                ? "None"
                : string.Join(",", result.Issues
                    .GroupBy(i => i.Reason)
                    .Select(g => $"{g.Key}:{g.Count()}"));

            string line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}\tMode={mode}\tAlg={algorithmId}\tOK={result.SucceededCount}\tFailed={result.FailedCount}\tNotices={result.NoticeCount}\tBytes={result.TotalBytesProcessed}\tElapsed={result.Elapsed.TotalSeconds:F1}s\tCancelled={result.WasCancelled}\tReasons=[{reasons}]{Environment.NewLine}";
            File.AppendAllText(_logPath, line);
        }
        catch
        {
            // Logging errors must never interrupt wiping.
        }
    }
}

