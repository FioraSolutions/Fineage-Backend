using Fineage.Protocol;

namespace Fineage.Zone.NpcHtml;

/// <summary>aCis <c>L2SepulcherNpcInstance.open_gate</c> bypass (#1734 PR10).</summary>
public sealed class FourSepulchersBypassHandler : IBypassHandler
{
    public IReadOnlyList<string> Commands { get; } = ["open_gate"];

    public BypassReply Handle(BypassCall call)
    {
        if (!call.Command.StartsWith("open_gate", StringComparison.OrdinalIgnoreCase))
            return BypassReply.Fail("bad_request");
        return BypassReply.ServiceCall(NpcServiceIntent.FourSepulchersOpenGate);
    }
}