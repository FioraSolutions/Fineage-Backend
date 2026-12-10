namespace Fineage.Protocol;

/// <summary>
/// Wire id carried by the Interlude <c>SocialAction</c> packet (objectId, actionId). This is NOT the ActionWnd /
/// <c>RequestActionUse</c> id: the panel id is translated by <see cref="InterludeSocialTable"/> before it goes out.
/// Values follow L2J Mobius CT_0_Interlude (<c>network/serverpackets/SocialAction.java</c>, <c>RequestActionUse.java</c>
/// lines 529–598) and the emitters listed on each constant.
/// </summary>
public readonly record struct SocialActionId(int Value)
{
    /// <summary>Mobius <c>RequestActionUse</c> 12 → 2.</summary>
    public static readonly SocialActionId Greeting = new(2);
    /// <summary>Mobius 13 → 3. Also Possessor of a Precious Soul 4 (noblesse) and a successful <c>OpenChest</c>.</summary>
    public static readonly SocialActionId Victory = new(3);
    /// <summary>Mobius 14 → 4.</summary>
    public static readonly SocialActionId Advance = new(4);
    /// <summary>Mobius 25 → 5.</summary>
    public static readonly SocialActionId No = new(5);
    /// <summary>Mobius 24 → 6.</summary>
    public static readonly SocialActionId Yes = new(6);
    /// <summary>Mobius 26 → 7. Also <c>Duel.playKneelAnimation</c> for every loser.</summary>
    public static readonly SocialActionId Bow = new(7);
    /// <summary>Mobius 29 → 8.</summary>
    public static readonly SocialActionId Unaware = new(8);
    /// <summary>Mobius 30 → 9.</summary>
    public static readonly SocialActionId SocialWaiting = new(9);
    /// <summary>Mobius 31 → 10.</summary>
    public static readonly SocialActionId Laugh = new(10);
    /// <summary>Mobius 33 → 11.</summary>
    public static readonly SocialActionId Applaud = new(11);
    /// <summary>Mobius 34 → 12.</summary>
    public static readonly SocialActionId Dance = new(12);
    /// <summary>Mobius 35 → 13. Also a failed / mimic <c>OpenChest</c>.</summary>
    public static readonly SocialActionId Sorrow = new(13);
    /// <summary>Mobius 62 → 14.</summary>
    public static readonly SocialActionId Charm = new(14);
    /// <summary>Mobius 66 → 15 (same wire id as <see cref="LevelUp"/>).</summary>
    public static readonly SocialActionId Shyness = new(15);
    /// <summary>Mobius <c>SocialAction.LEVEL_UP</c> = 15 (player <c>PlayerStat.addLevel</c>, pet <c>PetStat</c> line 95).</summary>
    public static readonly SocialActionId LevelUp = new(15);
    /// <summary>Mobius <c>Hero.claimHero</c> (<c>mechanics/olympiad/Hero.java</c> line 940): <c>20016</c> "Hero Animation".</summary>
    public static readonly SocialActionId HeroClaim = new(20016);

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>ActionWnd / hotkey id the client sends in <c>RequestActionUse</c> (0 sit/stand, 1 walk/run, 12+ social …).</summary>
public readonly record struct RequestActionUseId(int Value)
{
    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// The one panel → wire translation for social gestures: Mobius CT_0_Interlude <c>RequestActionUse.runImpl</c>
/// ("Social Packets", lines 529–598), each case calling <c>tryBroadcastSocial(player, wireId)</c>.
/// </summary>
public static class InterludeSocialTable
{
    static readonly (int Panel, SocialActionId Wire)[] Rows =
    [
        (12, SocialActionId.Greeting),
        (13, SocialActionId.Victory),
        (14, SocialActionId.Advance),
        (24, SocialActionId.Yes),
        (25, SocialActionId.No),
        (26, SocialActionId.Bow),
        (29, SocialActionId.Unaware),
        (30, SocialActionId.SocialWaiting),
        (31, SocialActionId.Laugh),
        (33, SocialActionId.Applaud),
        (34, SocialActionId.Dance),
        (35, SocialActionId.Sorrow),
        (62, SocialActionId.Charm),
        (66, SocialActionId.Shyness),
    ];

    public static IReadOnlyList<(int Panel, SocialActionId Wire)> All => Rows;

    public static bool TryMap(RequestActionUseId panel, out SocialActionId wire)
    {
        foreach (var row in Rows)
        {
            if (row.Panel == panel.Value)
            {
                wire = row.Wire;
                return true;
            }
        }

        wire = default;
        return false;
    }

    public static bool IsPanelSocial(RequestActionUseId panel) => TryMap(panel, out _);
}
