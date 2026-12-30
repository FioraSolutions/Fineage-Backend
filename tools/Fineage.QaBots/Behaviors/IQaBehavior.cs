using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public interface IQaBehavior
{
    string Name { get; }
    Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct);
}