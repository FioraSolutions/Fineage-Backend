namespace Fineage.Zone.Npcs;

/// <summary>
/// Mobius <c>Npc.hasRandomAnimation</c> / <c>NpcTemplate.isRandomAnimationEnabled</c> (<c>set.getBoolean("randomAnimation", true)</c>)
/// plus instance overrides (<c>Chest</c>, <c>Defender</c>, <c>FestivalMonster</c>, <c>GrandBoss</c>).
/// </summary>
public static class NpcRandomAnimationCatalog
{
    /// <summary>Mobius types whose <c>hasRandomAnimation()</c> is hard-coded false regardless of the template flag.</summary>
    public static bool TypeAllowsRandomAnimation(string npcType) =>
        npcType is not ("Door" or "GrandBoss" or "Chest" or "Defender" or "FestivalMonster");
}