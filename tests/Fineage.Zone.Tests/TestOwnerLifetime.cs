using System.Reflection;
using Xunit.Sdk;

[assembly: Fineage.Zone.Tests.DisposeTestOwners]

namespace Fineage.Zone.Tests;

/// <summary>
/// One lifetime for every harness that starts world threads (<see cref="WorldBench"/>, <see cref="NetTestKit"/>,
/// <see cref="TestZoneWorld"/>): the owner
/// registers itself on construction and is disposed when the test that built it ends, so no world loop outlives its test
/// and no test has to clean up by hand (#1222).
/// <para>
/// The scope is an <see cref="AsyncLocal{T}"/> opened before the test method, so everything the test body builds,
/// however many awaits deep, lands in the same list. An owner built outside a running test (a static initialiser) has no
/// scope and is refused loudly instead of being leaked quietly.
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class DisposeTestOwnersAttribute : BeforeAfterTestAttribute
{
    static readonly AsyncLocal<List<IDisposable>?> Scope = new();

    public override void Before(MethodInfo methodUnderTest) => Scope.Value = [];

    public override void After(MethodInfo methodUnderTest)
    {
        var owners = Scope.Value;
        Scope.Value = null;
        if (owners == null)
            return;
        List<Exception>? failures = null;
        for (int i = owners.Count - 1; i >= 0; i--)
        {
            try
            {
                owners[i].Dispose();
            }
            catch (Exception ex)
            {
                (failures ??= []).Add(ex);
            }
        }

        if (failures != null)
            throw new AggregateException($"disposing {failures.Count} test owner(s) of {methodUnderTest.Name} failed", failures);
    }

    internal static void Own(IDisposable owner)
    {
        var scope = Scope.Value
            ?? throw new InvalidOperationException(
                $"{owner.GetType().Name} was built outside a running test, so nothing would ever dispose its world threads. " +
                "Build it inside the test method.");
        lock (scope)
            scope.Add(owner);
    }
}
