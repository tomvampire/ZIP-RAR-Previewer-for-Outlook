using System;
using System.Threading;
using ZipRar.Previewer.COM;

// No COM, no Outlook, no registry and no file registration.
namespace ZipRar.Previewer.COM { internal static class TraceLog { internal static void Write(string s) { Console.Error.WriteLine(s); } } }
internal static class Program
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static int Main()
    {
        try
        {
            var owner = new PreviewCancellation();
            var child = new PreviewCancellation(owner.Token);
            int caller = Thread.CurrentThread.ManagedThreadId, callbackThread = 0;
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            using (var ended = new ManualResetEventSlim(false))
            using (child.Token.Register(() =>
            {
                callbackThread = Thread.CurrentThread.ManagedThreadId;
                started.Set();
                release.Wait(5000);
                ended.Set();
            }))
            {
                try
                {
                    owner.Cancel();
                    Check(started.Wait(5000), "Parent cancellation did not reach child.");
                    Check(callbackThread != caller, "Cancellation callback ran on caller.");
                    child.Finish(); // resource release must not race the running cancel
                    child.Cancel(); owner.Cancel();
                }
                finally { release.Set(); }
                Check(ended.Wait(5000), "Cancellation callback did not finish.");
            }
            owner.Finish();
            // Finish before cancel and repeated calls must remain harmless.
            for (int i = 0; i < 100; ++i)
            {
                var job = new PreviewCancellation();
                job.Finish(); job.Cancel(); job.Finish();
            }
            var stopped = new PreviewCancellation();
            var parentToken = stopped.Token;
            stopped.Cancel();
            Check(SpinWait.SpinUntil(() => parentToken.IsCancellationRequested, 5000), "Cancellation never signaled.");
            var late = new PreviewCancellation(parentToken);
            var lateToken = late.Token;
            Check(SpinWait.SpinUntil(() => lateToken.IsCancellationRequested, 5000), "Late child missed cancellation.");
            late.Finish(); stopped.Finish();
            Console.WriteLine("LIFECYCLE CANCELLATION SMOKE PASSED."); return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
