using Fineage.QaBots.Oracle;

namespace Fineage.QaBots.Motors;

public readonly record struct QaHuntSliceContext(
    HuntingGround Ground,
    int PlayerLevel,
    int? PreferredMobTemplateId,
    (int X, int Y, int Z) ApproachAnchor);