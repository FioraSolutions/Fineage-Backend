using System.Text.Json;
using System.Text.Json.Serialization;
using Fineage.Game;
using Fineage.Game.Quests;

namespace Fineage.Accounts;

public sealed partial class MemoryAccountStore
{
    public CharacterRecord? FindByCharacterId(int characterId)
    {
        if (characterId < 1)
            return null;
        using (EnterStore())
        {
            foreach (var account in _data.Accounts)
            {
                var character = account.Characters.FirstOrDefault(c => c.Id == characterId);
                if (character != null)
                    return ToRecord(account.Name, character);
            }
            return null;
        }
    }

    public CharacterRecord? FindByCharacterName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        string key = name.Trim();
        using (EnterStore())
        {
            foreach (var account in _data.Accounts)
            {
                var character = account.Characters.FirstOrDefault(c =>
                    string.Equals(c.Name, key, StringComparison.OrdinalIgnoreCase));
                if (character != null)
                    return ToRecord(account.Name, character);
            }
            return null;
        }
    }

    static bool ValidateSocialList(IReadOnlyList<StoredSocial> rows)
    {
        var seen = new HashSet<int>();
        foreach (var row in rows)
        {
            if (row == null || row.ObjectId < 1 || string.IsNullOrWhiteSpace(row.Name) || !seen.Add(row.ObjectId))
                return false;
        }
        return true;
    }

    static StoredMacroDto CopyMacroDto(StoredMacro m) => new()
    {
        Id = m.Id,
        Icon = m.Icon,
        Name = m.Name ?? "",
        Descr = m.Descr ?? "",
        Acronym = m.Acronym ?? "",
        Commands = (m.Commands ?? []).Select(c => new StoredMacroCmdDto
        {
            Entry = c.Entry,
            Type = c.Type,
            D1 = c.D1,
            D2 = c.D2,
            Cmd = c.Cmd ?? ""
        }).ToList()
    };

    static bool ValidQuests(IReadOnlyList<QuestSaveRow> quests)
    {
        var ids = new HashSet<int>();
        foreach (var quest in quests)
        {
            if (quest.QuestId <= 0 || !ids.Add(quest.QuestId))
                return false;
            if (quest.State is not ((int)QuestPhase.Created or (int)QuestPhase.Started or (int)QuestPhase.Completed))
                return false;
            if (quest.Vars == null)
                return false;
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var variable in quest.Vars)
            {
                if (!QuestJournal.IsStoredVar(variable.Key, variable.Value) || !keys.Add(variable.Key))
                    return false;
            }
        }

        return true;
    }

    static StoredQuestDto CopyQuest(QuestSaveRow quest) => new()
    {
        QuestId = quest.QuestId,
        State = quest.State,
        Vars = quest.Vars.Select(variable => new StoredQuestVarDto { Key = variable.Key, Value = variable.Value }).ToList()
    };

    public bool TrySetLastAccess(string account, int characterId, DateTimeOffset when)
    {
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            character.LastAccess = when;
            Save();
            return true;
        }
    }

    public bool TrySetDeleteAt(string account, int characterId, DateTimeOffset deleteAt)
    {
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            character.DeleteAt = deleteAt;
            Save();
            return true;
        }
    }

    public bool TryClearDeletion(string account, int characterId)
    {
        using (EnterStore())
        {
            var character = FindCharacter(account, characterId);
            if (character == null)
                return false;
            character.DeleteAt = null;
            Save();
            return true;
        }
    }
}
