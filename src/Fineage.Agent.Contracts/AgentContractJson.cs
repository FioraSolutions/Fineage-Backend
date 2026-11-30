using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fineage.Agent.Contracts;

/// <summary>
/// Official JSON encoding for Agent contract documents. This is the contract wire,
/// not Agent Runtime behaviour and not the player <c>PacketEnvelope</c> protocol.
/// </summary>
public static class AgentContractJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
        };
        return options;
    }

    public static string Serialize<T>(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return JsonSerializer.Serialize(value, Options);
    }

    public static byte[] SerializeToUtf8<T>(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return JsonSerializer.SerializeToUtf8Bytes(value, Options);
    }

    /// <summary>
    /// Byte count of the official encoding without keeping the encoded bytes. Payload-limit checks run
    /// on every document the projector builds while it searches for the largest page that fits, so
    /// measuring through a fresh <c>byte[]</c> turned each check into tens of kilobytes of garbage.
    /// One writer per thread, reset between calls, writing into a sink that only counts.
    /// </summary>
    public static int MeasureUtf8<T>(T value)
    {
        ArgumentNullException.ThrowIfNull(value);
        CountingSink sink = t_sink ??= new CountingSink();
        Utf8JsonWriter writer = t_writer ??= new Utf8JsonWriter(sink);
        try
        {
            JsonSerializer.Serialize(writer, value, Options);
            return sink.Count;
        }
        finally
        {
            writer.Reset(sink);
            sink.Reset();
        }
    }

    [ThreadStatic] static CountingSink? t_sink;
    [ThreadStatic] static Utf8JsonWriter? t_writer;

    /// <summary>An <see cref="IBufferWriter{T}"/> that counts the bytes it is handed and discards them.</summary>
    sealed class CountingSink : IBufferWriter<byte>
    {
        byte[] _scratch = new byte[4096];
        int _offset;

        public int Count { get; private set; }

        public void Reset()
        {
            Count = 0;
            _offset = 0;
        }

        public void Advance(int count)
        {
            Count += count;
            _offset += count;
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            int offset = EnsureOffset(sizeHint);
            return _scratch.AsMemory(offset);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            int offset = EnsureOffset(sizeHint);
            return _scratch.AsSpan(offset);
        }

        // Hand out only what is still unused in the scratch buffer; when it is full, start over.
        // The bytes are never read back, so reusing the front of the buffer is safe.
        int EnsureOffset(int sizeHint)
        {
            int needed = sizeHint <= 0 ? 256 : sizeHint;
            if (needed > _scratch.Length)
                _scratch = new byte[needed];
            if (_scratch.Length - _offset < needed)
                _offset = 0;
            return _offset;
        }
    }

    public static T Deserialize<T>(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return Deserialize<T>(Encoding.UTF8.GetBytes(json));
    }

    public static T Deserialize<T>(ReadOnlySpan<byte> utf8)
    {
        using var document = JsonDocument.Parse(utf8.ToArray(), new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
        });
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new AgentContractException(AgentRefusalCodes.InvalidContract, "A contract document must be a JSON object.");
        if (!root.TryGetProperty("schemaVersion", out JsonElement versionElement) &&
            !root.TryGetProperty("SchemaVersion", out versionElement))
        {
            throw new AgentContractException(
                AgentRefusalCodes.UnsupportedSchema,
                "schemaVersion is required.");
        }

        if (versionElement.ValueKind != JsonValueKind.Number || !versionElement.TryGetInt32(out int version))
        {
            throw new AgentContractException(
                AgentRefusalCodes.UnsupportedSchema,
                "schemaVersion must be an integer.");
        }

        if (!AgentContractSchema.IsSupported(version))
        {
            throw new AgentContractException(
                AgentRefusalCodes.UnsupportedSchema,
                $"schemaVersion {version} is not supported (current {AgentContractSchema.Current}).");
        }

        T? value;
        try
        {
            value = JsonSerializer.Deserialize<T>(root.GetRawText(), Options);
        }
        catch (AgentContractException)
        {
            throw;
        }
        catch (JsonException ex) when (ex.InnerException is AgentContractException inner)
        {
            throw inner;
        }
        catch (JsonException ex)
        {
            throw new AgentContractException(AgentRefusalCodes.InvalidContract, ex.Message);
        }

        if (value is null)
            throw new AgentContractException(AgentRefusalCodes.InvalidContract, "Contract document deserialized to null.");
        return value;
    }
}
