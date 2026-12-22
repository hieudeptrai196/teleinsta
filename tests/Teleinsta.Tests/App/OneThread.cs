using System.Collections.Concurrent;

namespace Teleinsta.Tests.App;

/// <summary>Runs a test the way the app runs: everything the view models do happens on one thread.</summary>
internal static class OneThread
{
    public static Task RunAsync(Func<Task> test)
    {
        var result = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            using var context = new Context();
            SynchronizationContext.SetSynchronizationContext(context);
            var running = test();
            running.ContinueWith(_ => context.Finish(), TaskScheduler.Default);
            context.Loop();
            result.SetFromTask(running);
        })
        { IsBackground = true };
        thread.Start();
        return result.Task;
    }

    private static void SetFromTask(this TaskCompletionSource result, Task task)
    {
        if (task.IsFaulted)
        {
            result.SetException(task.Exception.InnerExceptions);
        }
        else if (task.IsCanceled)
        {
            result.SetCanceled();
        }
        else
        {
            result.SetResult();
        }
    }

    private sealed class Context : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

        public override void Post(SendOrPostCallback d, object? state)
        {
            try
            {
                _queue.Add((d, state));
            }
            catch (InvalidOperationException)
            {
                // The test is over.
            }
        }

        public void Finish() => _queue.CompleteAdding();

        public void Loop()
        {
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
            {
                callback(state);
            }
        }

        public void Dispose() => _queue.Dispose();
    }
}
