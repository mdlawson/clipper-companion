using System.Collections.Concurrent;

namespace Clipper.ViewModels.Tests;

/// <summary>Runs a test on one thread that also gets everything that is posted to it, as the window's thread does.</summary>
internal static class UiThread
{
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(60);

    public static void Run(Func<Task> test)
    {
        using var context = new Context();
        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            Task task = test();
            task.ContinueWith(_ => context.Post(_ => { }, null), TaskScheduler.Default);
            DateTime end = DateTime.UtcNow + Longest;
            while (!task.IsCompleted)
            {
                TimeSpan left = end - DateTime.UtcNow;
                Assert.True(left > TimeSpan.Zero && context.RunNext(left), "The test took too long.");
            }

            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }

    private sealed class Context : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Call, object? State)> _calls = [];

        public override void Post(SendOrPostCallback call, object? state)
        {
            try
            {
                _calls.Add((call, state));
            }
            catch (ObjectDisposedException)
            {
                // Something that a finished test had started.
            }
        }

        public bool RunNext(TimeSpan wait)
        {
            if (!_calls.TryTake(out (SendOrPostCallback Call, object? State) next, wait))
            {
                return false;
            }

            next.Call(next.State);
            return true;
        }

        public void Dispose() => _calls.Dispose();
    }
}
