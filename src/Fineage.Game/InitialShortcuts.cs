namespace Fineage.Game;

/// <summary>Mobius shortcut type ids (same as <c>StoredShortcut</c> in Accounts).</summary>
public static class InitialShortcutTypes
{
    public const int Item = 1;
    public const int Skill = 2;
    public const int Action = 3;
}

/// <summary>One row from <c>data/initial-shortcuts.json</c> before Mobius skip rules are applied.</summary>
public sealed record InitialShortcutSpec(int Slot, int Page, int Type, int Id, int Level);

/// <summary>Default hotbar rows for new characters (Mobius <c>InitialShortcutData</c>).</summary>
public sealed class InitialShortcuts
{
    public static readonly InitialShortcuts Empty = new([], sourcePath: "memory");

    readonly IReadOnlyList<InitialShortcutSpec> _global;
    readonly Dictionary<int, IReadOnlyList<InitialShortcutSpec>> _byClass;

    public InitialShortcuts(
        IReadOnlyList<InitialShortcutSpec> global,
        IEnumerable<(int ClassId, IReadOnlyList<InitialShortcutSpec> Shortcuts)>? classShortcuts = null,
        string sourcePath = "initial-shortcuts.json")
    {
        ArgumentNullException.ThrowIfNull(global);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        SourcePath = sourcePath;
        _global = global;
        _byClass = new Dictionary<int, IReadOnlyList<InitialShortcutSpec>>();
        foreach (var (classId, shortcuts) in classShortcuts ?? [])
        {
            ArgumentNullException.ThrowIfNull(shortcuts);
            if (!_byClass.TryAdd(classId, shortcuts))
                throw new ArgumentException($"Duplicate initial shortcuts for class {classId} in {sourcePath}.");
        }
    }

    public string SourcePath { get; }

    public IReadOnlyList<InitialShortcutSpec> Global => _global;

    public IReadOnlyList<InitialShortcutSpec> ForClass(int classId)
    {
        var list = new List<InitialShortcutSpec>(_global);
        if (_byClass.TryGetValue(classId, out var extra))
            list.AddRange(extra);
        return list;
    }
}