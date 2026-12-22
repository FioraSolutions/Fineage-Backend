namespace Fineage.Net.Host;

static class TimeProviderAwait
{
    public static Task Delay(TimeProvider time, TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay <= TimeSpan.Zero)
            return Task.CompletedTask;
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled(cancellationToken);

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var state = new DelayState(tcs, cancellationToken);
        state.Timer = time.CreateTimer(static s => ((DelayState)s!).Complete(), state, delay, Timeout.InfiniteTimeSpan);

        if (cancellationToken.CanBeCanceled)
        {
            CancellationTokenRegistration registration = cancellationToken.Register(static s =>
            {
                var typed = (DelayState)s!;
                typed.Cancel();
            }, state);
            return tcs.Task.ContinueWith(
                t =>
                {
                    registration.Dispose();
                    return t;
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default).Unwrap();
        }

        return tcs.Task;
    }

    sealed class DelayState
    {
        readonly TaskCompletionSource _completion;
        readonly CancellationToken _cancellationToken;
        public ITimer Timer = null!;

        public DelayState(TaskCompletionSource completion, CancellationToken cancellationToken)
        {
            _completion = completion;
            _cancellationToken = cancellationToken;
        }

        public void Complete()
        {
            Timer.Dispose();
            _completion.TrySetResult();
        }

        public void Cancel()
        {
            Timer.Dispose();
            _completion.TrySetCanceled(_cancellationToken);
        }
    }
}