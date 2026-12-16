using System.Text.Json;

namespace Fineage.Game.Persistence;

/// <summary>A world-state snapshot that carries the on-disk schema version.</summary>
public interface IVersionedStateSnapshot
{
    int SchemaVersion { get; set; }
}

/// <summary>
/// A required world-state sidecar is missing, unreadable, malformed, or written by an unsupported schema.
/// The message always names the owning system and the exact file so an operator can act on it.
/// </summary>
public sealed class StateFileException : IOException
{
    public StateFileException(string system, string filePath, string detail, Exception? inner = null)
        : base($"World state '{system}' at '{filePath}' is unusable: {detail}", inner)
    {
        System = system;
        FilePath = filePath;
    }

    public string System { get; }

    public string FilePath { get; }
}

/// <summary>
/// Explicit operator policy for world-state sidecars.
/// <para>
/// A missing file is a fresh state directory on first boot (the documented default). Set
/// <c>FINEAGE_STATE_REQUIRE_EXISTING=1</c> once the directory has been initialised to fail loudly when a sidecar
/// disappears. A corrupt/unreadable file never falls back to an empty state unless
/// <c>FINEAGE_STATE_ALLOW_FRESH_ON_CORRUPT=1</c> is set explicitly; that override logs the ignored path.
/// </para>
/// </summary>
public static class StateFilePolicy
{
    public const string RequireExistingEnvVar = "FINEAGE_STATE_REQUIRE_EXISTING";
    public const string AllowFreshOnCorruptEnvVar = "FINEAGE_STATE_ALLOW_FRESH_ON_CORRUPT";

    public static bool RequireExisting => IsTruthy(Environment.GetEnvironmentVariable(RequireExistingEnvVar));

    public static bool AllowFreshOnCorrupt => IsTruthy(Environment.GetEnvironmentVariable(AllowFreshOnCorruptEnvVar));

    static bool IsTruthy(string? text) =>
        text is "1" or "true" or "TRUE" or "yes" or "YES" or "on" or "ON";
}

/// <summary>
/// Durable JSON world-state writer. Requires an <see cref="IDurableFileOps"/> port (production:
/// <see cref="OsDurableFileOps"/>).
/// </summary>
public sealed class AtomicJsonDurableWriter
{
    readonly IDurableFileOps _fileOps;

    public AtomicJsonDurableWriter(IDurableFileOps fileOps)
    {
        ArgumentNullException.ThrowIfNull(fileOps);
        _fileOps = fileOps;
    }

    public void Write<T>(string path, T snapshot, JsonSerializerOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(options);

        string fullPath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(fullPath)
            ?? throw new ArgumentException($"State file path '{path}' has no directory.", nameof(path));
        Directory.CreateDirectory(directory);

        string tempPath = Path.Combine(
            directory,
            Path.GetFileName(fullPath) + ".tmp-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N"));
        try
        {
            _fileOps.WriteExclusiveWithFlushToDisk(tempPath, stream => JsonSerializer.Serialize(stream, snapshot, options));
            _fileOps.AtomicReplace(tempPath, fullPath);
            _fileOps.SyncDirectory(directory);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Strict loaders for JSON world state (durable writes use <see cref="AtomicJsonDurableWriter"/>).</summary>
public static class AtomicJsonFile
{

    public static T Load<T>(
        string path,
        string system,
        int expectedSchemaVersion,
        JsonSerializerOptions options,
        Func<T> createFresh,
        bool? requireExisting = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(system);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(createFresh);

        if (!File.Exists(path))
        {
            if (requireExisting ?? StateFilePolicy.RequireExisting)
                throw new StateFileException(system, path, "required state file is missing");
            return createFresh();
        }

        try
        {
            return LoadCore<T>(path, system, expectedSchemaVersion, options);
        }
        catch (StateFileException ex) when (StateFilePolicy.AllowFreshOnCorrupt)
        {
            Console.Error.WriteLine($"[STATE] {ex.Message} (FINEAGE_STATE_ALLOW_FRESH_ON_CORRUPT=1, starting fresh)");
            return createFresh();
        }
    }

    /// <summary>
    /// Reads an existing file with no fallback of any kind: missing, unreadable, malformed or of another schema version
    /// throws <see cref="StateFileException"/> whatever <see cref="StateFilePolicy"/> says. The one-time import of a
    /// sidecar into the database (#996) uses this, so bad data stops the cutover instead of importing a default.
    /// </summary>
    public static T LoadStrict<T>(string path, string system, int expectedSchemaVersion, JsonSerializerOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new StateFileException(system, path, "file is missing");
        return LoadCore<T>(path, system, expectedSchemaVersion, options);
    }

    /// <summary>
    /// <see cref="LoadStrict"/> for a sidecar whose format never had a version key: a file without one is read as
    /// <paramref name="expectedSchemaVersion"/>; a file that carries one must match it.
    /// </summary>
    public static T LoadUnversionedStrict<T>(string path, string system, int expectedSchemaVersion, JsonSerializerOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path))
            throw new StateFileException(system, path, "file is missing");
        return LoadCore<T>(path, system, expectedSchemaVersion, options, versionOptional: true);
    }

    /// <summary>The version key the pre-#984 writers saved for snapshots without a naming policy (<c>"Version"</c>, PascalCase).</summary>
    public const string PreSchemaVersionKey = "Version";

    /// <summary>
    /// <see cref="LoadStrict"/> that also reads the format written before #984 (Seven Signs, olympiad, lottery, monster
    /// race, fishing championship, punishments): a top-level <c>"Version": 1</c> in PascalCase and no
    /// <c>schemaVersion</c>. A file is taken as that legacy format only when it is a JSON object with no
    /// <c>schemaVersion</c>, an integer <c>Version</c> equal to <paramref name="expectedSchemaVersion"/>, and no
    /// top-level key the snapshot does not know (<paramref name="createFresh"/> lists the known ones). Any other
    /// unversioned file throws <see cref="StateFileException"/> naming the system and the file; nothing is defaulted.
    /// A file that carries <c>schemaVersion</c> is read exactly as <see cref="LoadStrict"/> reads it.
    /// </summary>
    public static T LoadStrictOrPreSchema<T>(
        string path,
        string system,
        int expectedSchemaVersion,
        JsonSerializerOptions options,
        Func<T> createFresh)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(createFresh);
        if (!File.Exists(path))
            throw new StateFileException(system, path, "file is missing");

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StateFileException(system, path, "could not read the file: " + ex.Message, ex);
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.TryGetProperty("schemaVersion", out _)
                || !root.TryGetProperty(PreSchemaVersionKey, out var versionElement))
                return LoadCore<T>(path, system, expectedSchemaVersion, options);

            if (versionElement.ValueKind != JsonValueKind.Number
                || !versionElement.TryGetInt32(out int version)
                || version != expectedSchemaVersion)
            {
                throw new StateFileException(
                    system,
                    path,
                    $"missing schemaVersion, and the pre-#984 '{PreSchemaVersionKey}' key is {versionElement.GetRawText()}; "
                    + $"only {PreSchemaVersionKey} {expectedSchemaVersion} is a known legacy layout");
            }

            var known = KnownKeys(createFresh(), options);
            var unknown = root.EnumerateObject()
                .Select(p => p.Name)
                .Where(name => name != PreSchemaVersionKey && !known.Contains(name))
                .ToArray();
            if (unknown.Length > 0)
            {
                throw new StateFileException(
                    system,
                    path,
                    $"missing schemaVersion, and the file does not match the pre-#984 layout (unexpected key(s): {string.Join(", ", unknown)}; "
                    + $"known: {PreSchemaVersionKey}, {string.Join(", ", known.Order(StringComparer.Ordinal))})");
            }

            Console.WriteLine(
                $"[STATE] World state '{system}': '{path}' is in the pre-#984 layout ({PreSchemaVersionKey}={version}, no schemaVersion); reading it as schemaVersion {expectedSchemaVersion}");
            T data;
            try
            {
                data = JsonSerializer.Deserialize<T>(json, options)
                    ?? throw new StateFileException(system, path, "deserialized to null");
            }
            catch (JsonException ex)
            {
                throw new StateFileException(system, path, "does not match the snapshot schema: " + ex.Message, ex);
            }

            return data;
        }
        catch (JsonException ex)
        {
            throw new StateFileException(system, path, "invalid JSON: " + ex.Message, ex);
        }
    }

    /// <summary>The top-level keys a snapshot serializes under <paramref name="options"/>, without <c>schemaVersion</c>.</summary>
    static HashSet<string> KnownKeys<T>(T fresh, JsonSerializerOptions options)
    {
        using var element = JsonSerializer.SerializeToDocument(fresh, options);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.RootElement.EnumerateObject())
            if (property.Name != "schemaVersion")
                keys.Add(property.Name);
        return keys;
    }

    static T LoadCore<T>(string path, string system, int expectedSchemaVersion, JsonSerializerOptions options, bool versionOptional = false)
    {
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new StateFileException(system, path, "could not read the file: " + ex.Message, ex);
        }

        int schemaVersion;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new StateFileException(system, path, "root JSON value must be an object");
            schemaVersion = versionOptional && !HasSchemaVersion(document.RootElement)
                ? expectedSchemaVersion
                : ReadSchemaVersion(document.RootElement, system, path);
        }
        catch (JsonException ex)
        {
            throw new StateFileException(system, path, "invalid JSON: " + ex.Message, ex);
        }

        if (schemaVersion != expectedSchemaVersion)
        {
            throw new StateFileException(
                system,
                path,
                $"unsupported schemaVersion {schemaVersion}; this build supports {expectedSchemaVersion}");
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, options)
                ?? throw new StateFileException(system, path, "deserialized to null");
        }
        catch (JsonException ex)
        {
            throw new StateFileException(system, path, "does not match the snapshot schema: " + ex.Message, ex);
        }
    }

    static bool HasSchemaVersion(JsonElement root) =>
        root.TryGetProperty("schemaVersion", out _) || root.TryGetProperty("version", out _);

    static int ReadSchemaVersion(JsonElement root, string system, string path)
    {
        // New files write "schemaVersion"; files from before issue #984 wrote "version".
        if (root.TryGetProperty("schemaVersion", out var current) &&
            current.ValueKind == JsonValueKind.Number &&
            current.TryGetInt32(out int value))
            return value;
        if (root.TryGetProperty("version", out var legacy) &&
            legacy.ValueKind == JsonValueKind.Number &&
            legacy.TryGetInt32(out value))
            return value;
        throw new StateFileException(system, path, "missing schemaVersion");
    }

}
