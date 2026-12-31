using System.Globalization;
using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>
/// aCis <c>GameTimeTaskManager</c> day/night Shadow Sense (skill 294) system messages
/// (<see cref="SysMsgNightShadowSenseApplies"/> / <see cref="SysMsgDayShadowSenseDisappears"/>).
/// Enter-world notify: aCis <c>EnterWorld</c> (dark elf + skill 294).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>aCis <c>L2Skill.SKILL_SHADOW_SENSE</c>.</summary>
    public const int ShadowSenseSkillId = 294;

    /// <summary>aCis <c>SystemMessageId.NIGHT_S1_EFFECT_APPLIES</c>.</summary>
    public const int SysMsgNightShadowSenseApplies = 1131;

    /// <summary>aCis <c>SystemMessageId.DAY_S1_EFFECT_DISAPPEARS</c>.</summary>
    public const int SysMsgDayShadowSenseDisappears = 1132;

    /// <summary>aCis <c>ClassRace.DARK_ELF</c>.</summary>
    const int AcisRaceDarkElf = 2;

    /// <summary>aCis <c>Player.hasSkill(SKILL_SHADOW_SENSE)</c> — known skill book, not night-gated fold cache.</summary>
    bool PlayerHasShadowSenseSkill(ZoneEntity player) =>
        PassiveSkillLevels(player).ContainsKey(ShadowSenseSkillId);

    bool PlayerIsDarkElf(ZoneEntity player) =>
        PlayerClasses.TryGet(player.ClassId, out var template) && template != null && template.Race == AcisRaceDarkElf;

    void FanoutShadowSenseDayNightMessage(ZoneEntity player, bool isNight)
    {
        if (player.Session is not { InWorld: true } || NetBridge == null)
            return;
        string skillName = _game.Skills.Require(ShadowSenseSkillId).Name;
        int id = isNight ? SysMsgNightShadowSenseApplies : SysMsgDayShadowSenseDisappears;
        string text = string.Format(
            CultureInfo.InvariantCulture,
            isNight
                ? "It is now midnight and the effect of {0} can be felt."
                : "It is now dawn and the effect of {0} will now disappear.",
            skillName);
        NetBridge.FanoutSystemMessage(
            [player.Session.ObjectId],
            new SystemMessageMsg { Id = id, Text = text, Params = [skillName] });
    }

    /// <summary>aCis <c>EnterWorld</c>: dark elf with Shadow Sense hears night/dawn notice on login.</summary>
    internal void NetEnterWorldShadowSense(ZoneSession session)
    {
        if (!TryPlayer(session, out var player))
            return;
        if (!PlayerIsDarkElf(player) || !PlayerHasShadowSenseSkill(player))
            return;
        FanoutShadowSenseDayNightMessage(player, IsNight);
    }
}