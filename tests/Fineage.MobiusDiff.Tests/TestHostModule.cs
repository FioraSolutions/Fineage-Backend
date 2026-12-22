using System.Runtime.CompilerServices;
using Fineage.Testing;

namespace Fineage.MobiusDiff.Tests;

static file class TestHostModule
{
    [ModuleInitializer]
    internal static void Bootstrap() => TestHostEnvironment.EnsureFineageEnvForTests();
}