#nullable enable
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace RetroBar.Utilities.Superbar
{
    // Keep shell extensions and their COM objects on one background STA.
    internal static class ShellWorker
    {
        private static readonly Lazy<Task<Dispatcher>> Worker = new(StartWorker);

        internal static async Task<T> InvokeAsync<T>(Func<T> read, DispatcherPriority priority = DispatcherPriority.Normal)
        {
            var dispatcher = await Worker.Value.ConfigureAwait(false);
            return await dispatcher.InvokeAsync(read, priority).Task.ConfigureAwait(false);
        }

        internal static bool Local(string path) => Path.IsPathFullyQualified(path) &&
            !path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith("//", StringComparison.Ordinal);

        private static Task<Dispatcher> StartWorker()
        {
            var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                ready.SetResult(Dispatcher.CurrentDispatcher);
                Dispatcher.Run();
            }) { IsBackground = true, Name = "RetroBar application metadata" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return ready.Task;
        }
    }
}
