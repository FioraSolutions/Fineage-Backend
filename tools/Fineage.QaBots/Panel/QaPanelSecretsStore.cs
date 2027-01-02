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

    public bool HasBotCredentials() => ReadBotCredentials().Count > 0;

    public IReadOnlyList<QaPanelBotCredential> ReadBotCredentials()
    {
        lock (_gate)
        {
            QaPanelSecretsFile file = ReadFileUnlocked();
            if (file.Bots is null || file.Bots.Count == 0)
                return [];

            var list = new List<QaPanelBotCredential>();
            for (int i = 0; i < file.Bots.Count; i++)
            {
                QaPanelSecretsBotEntry? entry = file.Bots[i];
                if (entry is null
                    || string.IsNullOrWhiteSpace(entry.Account)
                    || string.IsNullOrWhiteSpace(entry.Password))
                {
                    continue;
                }

                list.Add(new QaPanelBotCredential(
                    i,
                    entry.Account.Trim(),
                    entry.Password,
                    string.IsNullOrWhiteSpace(entry.CharacterName) ? null : entry.CharacterName.Trim()));
            }

            return list;
        }
    }

    public IReadOnlyList<QaPanelBotAccountSnapshot> ReadBotAccountSnapshots()
    {
        return ReadBotCredentials()
            .Select(c => new QaPanelBotAccountSnapshot(c.BotId, c.Account, MaskAccount(c.Account)))
            .ToList();
    }

    public QaPanelSecretsSnapshot Read()
    {
        lock (_gate)
        {
            QaPanelSecretsFile file = ReadFileUnlocked();
            IReadOnlyList<QaPanelBotAccountSnapshot> bots = SnapshotBotsFromFile(file);
            string? key = file.ApiKey;
            if (string.IsNullOrWhiteSpace(key))
                return new QaPanelSecretsSnapshot(false, null, bots);

            return new QaPanelSecretsSnapshot(true, MaskApiKey(key), bots);
        }
    }

    static IReadOnlyList<QaPanelBotAccountSnapshot> SnapshotBotsFromFile(QaPanelSecretsFile file)
    {
        if (file.Bots is null || file.Bots.Count == 0)
            return [];

        var list = new List<QaPanelBotAccountSnapshot>();
        for (int i = 0; i < file.Bots.Count; i++)
        {
            QaPanelSecretsBotEntry? entry = file.Bots[i];
            if (entry is null || string.IsNullOrWhiteSpace(entry.Account))
                continue;
            list.Add(new QaPanelBotAccountSnapshot(i, entry.Account.Trim(), MaskAccount(entry.Account.Trim())));
        }

        return list;
    }

    public string? ReadApiKey()
    {
        lock (_gate)
        {
            QaPanelSecretsFile file = ReadFileUnlocked();
            return string.IsNullOrWhiteSpace(file.ApiKey) ? null : file.ApiKey;
        }
    }

    public string? ReadDirectorApiKey(string? providerBaseUrl = null)
    {
        lock (_gate)
        {
            QaPanelSecretsFile file = ReadFileUnlocked();
            if (TryReadDirectorApiKeyFromFile(file, providerBaseUrl, out string? keyed))
                return keyed;
            return null;
        }
    }

    public IReadOnlyDictionary<string, string> CopyDirectorApiKeysByHost()
    {
        lock (_gate)
        {
            QaPanelSecretsFile file = ReadFileUnlocked();
            if (file.DirectorApiKeys is null || file.DirectorApiKeys.Count == 0)
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            return new Dictionary<string, string>(file.DirectorApiKeys, StringComparer.OrdinalIgnoreCase);
        }
    }

    static bool TryReadDirectorApiKeyFromFile(QaPanelSecretsFile file, string? providerBaseUrl, out string? apiKey)
    {
        apiKey = null;
        if (file.DirectorApiKeys is null || file.DirectorApiKeys.Count == 0)
            return false;

        if (string.IsNullOrWhiteSpace(providerBaseUrl))
            return false;

        string host = NormalizeProviderHost(providerBaseUrl);
        if (!file.DirectorApiKeys.TryGetValue(host, out string? value) || string.IsNullOrWhiteSpace(value))
            return false;

        apiKey = value.Trim();
        return true;
    }

    public static string NormalizeProviderHost(string providerBaseUrl)
    {
        var uri = new Uri(providerBaseUrl.Trim(), UriKind.Absolute);
        return uri.Host.ToLowerInvariant();
    }

    public void WriteDirectorApiKey(string providerBaseUrl, string apiKey)
    {
        if (string.IsNullOrWhiteSpace(providerBaseUrl))
            throw new ArgumentException("provider base URL is required.", nameof(providerBaseUrl));
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("api key is required.", nameof(apiKey));

        string host = NormalizeProviderHost(providerBaseUrl);
        lock (_gate)
        {
            QaPanelSecretsFile file = ReadFileUnlocked();
            file.DirectorApiKeys ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            file.DirectorApiKeys[host] = apiKey.Trim();
            WriteFileUnlocked(file);
        }
    }

    public void ClearDirectorApiKey(string? providerBaseUrl = null)
    {
        lock (_gate)
        {
            QaPanelSecretsFile file = ReadFileUnlocked();
            if (providerBaseUrl is not null)
            {
                string host = NormalizeProviderHost(providerBaseUrl);
                if (file.DirectorApiKeys is not null)
                    file.DirectorApiKeys.Remove(host);
            }
            else
                file.DirectorApiKeys = null;

            WriteFileUnlocked(file);
        }
    }

    public void WriteApiKey(string apiKey)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("api key is required.", nameof(apiKey));

        lock (_gate)
        {
            QaPanelSecretsFile file = ReadFileUnlocked();
            file.ApiKey = apiKey.Trim();
            WriteFileUnlocked(file);
        }
    }

    public void ClearApiKey()
    {
        lock (_gate)
        {
            QaPanelSecretsFile file = ReadFileUnlocked();
            file.ApiKey = null;
            if ((file.Bots is null || file.Bots.Count == 0) && string.IsNullOrWhiteSpace(file.ApiKey))
            {
                if (File.Exists(_path))
                    File.Delete(_path);
                return;
            }

            WriteFileUnlocked(file);
        }
    }

    QaPanelSecretsFile ReadFileUnlocked()
    {
        if (!File.Exists(_path))
            return new QaPanelSecretsFile();

        string json = File.ReadAllText(_path);
        return JsonSerializer.Deserialize<QaPanelSecretsFile>(json, JsonOptions) ?? new QaPanelSecretsFile();
    }

    void WriteFileUnlocked(QaPanelSecretsFile file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string json = JsonSerializer.Serialize(file, JsonOptions);
        File.WriteAllText(_path, json);
        TryRestrictPermissions(_path);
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

    public static string MaskAccount(string account)
    {
        if (account.Length <= 4)
            return "****";
        return $"{account[..2]}...{account[^2..]}";
    }

    sealed class QaPanelSecretsFile
    {
        public string? ApiKey { get; set; }
        public Dictionary<string, string>? DirectorApiKeys { get; set; }
        public List<QaPanelSecretsBotEntry>? Bots { get; set; }
    }

    sealed class QaPanelSecretsBotEntry
    {
        public string? Account { get; set; }
        public string? Password { get; set; }
        public string? CharacterName { get; set; }
    }
}

public sealed record QaPanelBotAccountSnapshot(int BotId, string Account, string AccountHint);

public sealed record QaPanelSecretsSnapshot(
    bool ApiKeyConfigured,
    string? ApiKeyHint,
    IReadOnlyList<QaPanelBotAccountSnapshot> Bots);