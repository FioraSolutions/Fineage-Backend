namespace Fineage.Net.Contract
{
    public sealed class AuthMsg
    {
        public string Account { get; set; } = "";
        public string Password { get; set; } = "";
        public bool RegisterIfMissing { get; set; }

        /// <summary>
        /// Player language tag. Null when the client omitted the tail (older clients).
        /// A sent value, including empty, is stored; the server normalizes unknown tags to <c>en</c>.
        /// </summary>
        public string? Language { get; set; }
    }

    public sealed class AuthResultMsg
    {
        public bool Ok { get; set; }
        public string Code { get; set; } = "";
        public string Message { get; set; } = "";
        public string Account { get; set; } = "";
    }

    public sealed class ListCharactersMsg
    {
    }

    /// <summary>
    /// CharSelect row (Mobius CharSelectionInfo shape). Matches V2 <c>CharacterSummaryMsg</c> fields
    /// used by the lobby UI: vitals, CP, paperdoll[17], position, delete timer, last-played.
    /// </summary>
    public sealed class CharacterSummaryNet
    {
        public int CharacterId { get; set; }
        public int Slot { get; set; }
        public string Name { get; set; } = "";
        public int ClassId { get; set; }
        public int Race { get; set; }
        public int Sex { get; set; }
        public int Level { get; set; }
        public int Hp { get; set; }
        public int MaxHp { get; set; }
        public int Mp { get; set; }
        public int MaxMp { get; set; }
        public int HairStyle { get; set; }
        public int HairColor { get; set; }
        public int Face { get; set; }
        public bool PendingDelete { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
        public int DeleteSecondsLeft { get; set; }
        public bool IsLastPlayed { get; set; }
        public int CurCp { get; set; }
        public int MaxCp { get; set; }
        public long Exp { get; set; }
        public int Sp { get; set; }
        public int Karma { get; set; }
        public int WeaponItemId { get; set; }
        /// <summary>Equipped item ids by paperdoll slot (length 17). Empty slot = 0.</summary>
        public int[] Paperdoll { get; set; } = System.Array.Empty<int>();
        /// <summary>Equipped right-hand weapon enchant level (Mobius CharSelectionInfo enchantEffect).</summary>
        public int WeaponEnchant { get; set; }
    }

    public sealed class CharacterRosterMsg
    {
        public CharacterSummaryNet[] Characters { get; set; } = System.Array.Empty<CharacterSummaryNet>();
    }

    public sealed class CreateCharacterMsg
    {
        public string Name { get; set; } = "";
        public int ClassId { get; set; }
        public int Race { get; set; }
        public int Sex { get; set; }
        public int HairStyle { get; set; }
        public int HairColor { get; set; }
        public int Face { get; set; }
    }

    public sealed class CreateResultMsg
    {
        public bool Ok { get; set; }
        public string Code { get; set; } = "";
        public string Message { get; set; } = "";
        public CharacterSummaryNet? Character { get; set; }
    }

    public sealed class SelectCharacterMsg
    {
        public int CharacterId { get; set; }
        public int Slot { get; set; } = -1;
        public string Name { get; set; } = "";
    }

    /// <summary>
    /// Opcode <c>DeleteCharacter</c>. Delete by id (client has the id) or by slot (the roster row index);
    /// the service resolves whichever is given. Mirrors the V2 <c>DeleteCharacterMsg</c> contract.
    /// </summary>
    public sealed class DeleteCharacterMsg
    {
        /// <summary>−1 when the client is deleting by id.</summary>
        public int Slot { get; set; } = -1;
        /// <summary>0 when the client is deleting by slot.</summary>
        public int CharacterId { get; set; }
    }

    /// <summary>Opcode <c>RestoreCharacter</c>. Same keys as <see cref="DeleteCharacterMsg"/>.</summary>
    public sealed class RestoreCharacterMsg
    {
        public int Slot { get; set; } = -1;
        public int CharacterId { get; set; }
    }

    /// <summary>
    /// Reply to <c>DeleteCharacter</c> and <c>RestoreCharacter</c>. On success the server also sends a
    /// fresh <c>CharacterRoster</c>, so the client redraws from server truth rather than patching locally.
    /// </summary>
    public sealed class DeleteResultMsg
    {
        public bool Ok { get; set; }
        public string Code { get; set; } = "";
        public string Message { get; set; } = "";
        public int Slot { get; set; } = -1;
        public int CharacterId { get; set; }
    }

    /// <summary>Retail <c>RestartResponse</c>. <see cref="Ok"/> is false when a restart gate refused.</summary>
    public sealed class RestartResponseMsg
    {
        public bool Ok { get; set; }
        public string Code { get; set; } = "";
    }

    /// <summary>Opcode <c>ListServers</c>. Empty body, like <see cref="ListCharactersMsg"/>.</summary>
    public sealed class ListServersMsg
    {
    }

    /// <summary>
    /// Interlude Server Select row: name, traffic, type, and dial target for client-side ping (#3037).
    /// </summary>
    public sealed class GameServerEntryNet
    {
        public int ServerId { get; set; }
        public string Name { get; set; } = "";
        public string Host { get; set; } = "";
        public int Port { get; set; }
        /// <summary><c>online</c>, <c>offline</c>, <c>traffic</c>, or <c>unknown</c> — never invented.</summary>
        public string Status { get; set; } = "unknown";
        /// <summary>Retail traffic column: <c>good</c>, <c>normal</c>, <c>busy</c>, <c>full</c>, or <c>unknown</c>.</summary>
        public string Traffic { get; set; } = "unknown";
        /// <summary>Retail type column (e.g. <c>normal</c>).</summary>
        public string Type { get; set; } = "normal";
    }

    public sealed class ServerListMsg
    {
        /// <summary>Last chosen <see cref="GameServerEntryNet.ServerId"/> for this account (0 when never chosen).</summary>
        public int LastServerId { get; set; }
        public GameServerEntryNet[] Servers { get; set; } = System.Array.Empty<GameServerEntryNet>();
    }

    public sealed class SelectServerMsg
    {
        public int ServerId { get; set; }
    }

    public sealed class SelectServerResultMsg
    {
        public bool Ok { get; set; }
        public string Code { get; set; } = "";
        public string Message { get; set; } = "";
        public int ServerId { get; set; }
    }

    public sealed class HandoffMsg
    {
        public string Account { get; set; } = "";
        public int CharacterId { get; set; }
        public string CharacterName { get; set; } = "";
        public int ClassId { get; set; }
        public int Race { get; set; }
        public int Sex { get; set; }
        public string Token { get; set; } = "";
        public long ExpiresUnixSeconds { get; set; }
        public string ZoneHost { get; set; } = "";
        public int ZonePort { get; set; }
    }
}
