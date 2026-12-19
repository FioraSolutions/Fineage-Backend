using System.Runtime.CompilerServices;
using Fineage.Testing;

namespace Fineage.Net.Tests;

static file class TestHostModule
{
    [ModuleInitializer]
    internal static void Bootstrap() => TestHostEnvironment.EnsureFineageEnvForTests();
}