using System.Runtime.CompilerServices;

namespace Fineage.Zone.Tests;

/// <summary>
/// The stand boots production defaults and nothing else: <c>FINEAGE_TRAINER_SP_LEARN</c> is left unset, so
/// <see cref="Fineage.Zone.World.ZoneWorld"/> resolves the same Mobius SP-learn mode a real Zone boots with (#1049).
/// A test that needs the pre-parity free-grant mode passes <c>trainerSpLearn: false</c> to
/// <see cref="WorldBench"/>/<see cref="NetTestKit"/> — the same explicit seam production config uses — instead of
/// writing the world's state or the process environment.
/// </summary>
internal static class TestHostDefaults
{
    [ModuleInitializer]
    internal static void BootProductionTrainerMode()
    {
        // Cleared rather than set: a developer shell or CI runner that exported the variable must not leak a
        // non-production trainer mode into the suite. Unset resolves to the production default (SP learn ON).
        Environment.SetEnvironmentVariable("FINEAGE_TRAINER_SP_LEARN", null);
    }
}
