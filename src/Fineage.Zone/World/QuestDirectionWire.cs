using Fineage.Net.Contract;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius / aCis <c>RadarControl(int showRadar, int type, int x, int y, int z)</c> semantics mapped to
/// <see cref="QuestDirectionNetMsg"/> for the shared Fineage client contract (unchanged in
/// <c>Fineage.Net.Contract</c>: <c>Show = true</c> encodes as wire byte <c>1</c>, <c>false</c> as <c>0</c>).
/// </summary>
static class QuestDirectionWire
{
    /// <summary>Mobius add / replace marker (<c>Radar.addMarker</c>, <c>Quest.addRadar</c>).</summary>
    public const int MobiusShowRadarAdd = 0;

    /// <summary>Mobius delete at <c>(x, y, z)</c> or full clear at origin (<c>Radar.removeMarker</c>, <c>Quest.removeRadar</c>).</summary>
    public const int MobiusShowRadarDelete = 1;

    public static bool ShowFromMobiusShowRadar(int mobiusShowRadar) => mobiusShowRadar switch
    {
        MobiusShowRadarAdd => true,
        MobiusShowRadarDelete => false,
        _ => throw new ArgumentOutOfRangeException(nameof(mobiusShowRadar), mobiusShowRadar,
            "Mobius RadarControl showRadar must be 0 (add) or 1 (delete).")
    };

    public static QuestDirectionNetMsg FromMobiusRadarControl(int mobiusShowRadar, int questId, int x, int y, int z) =>
        new()
        {
            QuestId = questId,
            Show = ShowFromMobiusShowRadar(mobiusShowRadar),
            X = x,
            Y = y,
            Z = z
        };
}