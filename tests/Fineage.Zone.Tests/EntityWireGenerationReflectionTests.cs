using System.Reflection;
using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Ensures every Net contract type that carries entity generation stays listed in CL-4 coverage.</summary>
public sealed class EntityWireGenerationReflectionTests
{
    static readonly HashSet<string> ExpectedGenerationTypes =
    [
        nameof(AttackStanceNetMsg),
        nameof(AttackStateMsg),
        nameof(ChangeMoveTypeNetMsg),
        nameof(ChangeWaitTypeNetMsg),
        nameof(DropItemNetMsg),
        nameof(EntityDespawnMsg),
        nameof(EntityDieMsg),
        nameof(EntitySpawnMsg),
        nameof(EtcStatusUpdateNetMsg),
        nameof(MoveStateMsg),
        nameof(PlayerStatsMsg),
        nameof(PositionCorrectionMsg),
        nameof(SocialActionNetMsg),
        nameof(StatusUpdateNetMsg),
        nameof(UserInfoNetMsg),
        nameof(ZoneAuthResultMsg),
    ];

    [Fact]
    public void Every_net_message_with_entity_generation_is_listed_for_CL4()
    {
        var assembly = typeof(EntitySpawnMsg).Assembly;
        var discovered = assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsPublic: true })
            .Where(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Any(p => p.Name is "EntityGeneration" or "AttackerGeneration" or "TargetGeneration"))
            .Select(t => t.Name)
            .ToHashSet(StringComparer.Ordinal);

        var missing = discovered.Except(ExpectedGenerationTypes).ToList();
        var stale = ExpectedGenerationTypes.Except(discovered).ToList();
        Assert.True(missing.Count == 0, $"Add to {nameof(ExpectedGenerationTypes)}: {string.Join(", ", missing)}");
        Assert.True(stale.Count == 0, $"Remove stale expected types: {string.Join(", ", stale)}");
    }
}