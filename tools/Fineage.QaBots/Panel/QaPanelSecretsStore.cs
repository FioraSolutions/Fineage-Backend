using System.Text.Json;

namespace Fineage.QaBots.Panel;

public sealed class QaPanelSecretsStore
{
    public const string ApiKeyEnvironmentVariable = "FINEAGE_QA_SECRETS_FILE";

    static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    readonly string _path;
    readonly object _gate = new();

    public QaPanelSecretsStore(string path) => _path = path;

    public static string ResolveDefaultPath()
    {
        string? configured = Environment.GetEnvironmentVariable(ApiKeyEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();

        string stateRoot = Environment.GetEnvironmentVariable("XDG_STATE_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
        return Path.Combine(stateRoot, "fineage", "qa-panel-secrets.json");
    }

    public QaPanelSecretsSnapshot Read()
    {
        lock (_gate)
        {
            if (!File.Exists(_path))
                return new QaPanelSecretsSnapshot(false, null);

            string json = File.ReadAllText(_path);
            QaPanelSecretsFile? file = JsonSerializer.Deserialize<QaPanelSecretsFile>(json, JsonOptions);
            string? key = file?.ApiKey;
            if (string.IsNullOrWhiteSpace(key))
                return new QaPanelSecretsSnapshot(false, null);

            return new QaPanelSecretsSnapshot(true, MaskApiKey(key));
        }
    }

    public string? ReadApiKey()
    {
        lock (_gate)
        {
            if (!File.Exists(_path))
                return null;

            string json = File.ReadAllText(_path);
            QaPanelSecretsFile? file = JsonSerializer.Deserialize<QaPanelSecretsFile>(json, JsonOptions);
            return string.IsNullOrWhiteSpace(file?.ApiKey) ? null : file.ApiKey;
        }
    }

    public void WriteApiKey(string apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("api key is required.", nameof(apiKey));

        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var file = new QaPanelSecretsFile { ApiKey = apiKey.Trim() };
            string json = JsonSerializer.Serialize(file, JsonOptions);
            File.WriteAllText(_path, json);
            TryRestrictPermissions(_path);
        }
    }

    public void ClearApiKey()
    {
        lock (_gate)
        {
            if (File.Exists(_path))
                File.Delete(_path);
        }
    }

    public static void TryRestrictPermissions(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return;

            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            /* best effort */
        }
    }

    public static string MaskApiKey(string key)
    {
        if (key.Length <= 8)
            return "****";
        return $"{key[..4]}...{key[^4..]}";
    }

    sealed class QaPanelSecretsFile
    {
        public string? ApiKey { get; set; }
    }
}

public sealed record QaPanelSecretsSnapshot(bool ApiKeyConfigured, string? ApiKeyHint);