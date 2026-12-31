using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Fineage.Accounts;

namespace Fineage.Zone.World;

/// <summary>
/// <see cref="DispatchProxy"/> over <see cref="IAccountStore"/> that times sync calls on the simulation thread.
/// </summary>
static class SimulationGuardedAccountStore
{
    public static IAccountStore Wrap(IAccountStore inner, SimulationSyncIoGuard guard, bool forbidSyncIoOnSimulationThread)
    {
        var proxy = DispatchProxy.Create<IAccountStore, GuardedAccountStoreProxy>()!;
        ((GuardedAccountStoreProxy)(object)proxy).Initialize(inner, guard, forbidSyncIoOnSimulationThread);
        return proxy;
    }

    class GuardedAccountStoreProxy : DispatchProxy
    {
        IAccountStore _inner = null!;
        SimulationSyncIoGuard _guard = null!;
        bool _forbidSyncIoOnSimulationThread;

        internal void Initialize(IAccountStore inner, SimulationSyncIoGuard guard, bool forbidSyncIoOnSimulationThread)
        {
            _inner = inner;
            _guard = guard;
            _forbidSyncIoOnSimulationThread = forbidSyncIoOnSimulationThread;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            if (_forbidSyncIoOnSimulationThread
                && SimulationThreadMarker.Active
                && _guard.IsRecording)
            {
                throw new InvalidOperationException(
                    $"synchronous account store I/O on the simulation thread is forbidden ({targetMethod.Name})");
            }

            long started = Stopwatch.GetTimestamp();
            try
            {
                return targetMethod.Invoke(_inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                return null;
            }
            finally
            {
                double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                _guard.Record($"IAccountStore.{targetMethod.Name}", ms);
            }
        }
    }
}
