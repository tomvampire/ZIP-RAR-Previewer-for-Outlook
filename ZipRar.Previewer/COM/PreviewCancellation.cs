using System;
using System.Threading;

namespace ZipRar.Previewer.COM
{
    // Cancel on a pool thread: callbacks can terminate our private worker process.
    // Never run those callbacks or wait for a worker from the COM/UI thread.
    internal sealed class PreviewCancellation
    {
        private readonly object _gate = new object();
        private readonly CancellationTokenSource _source = new CancellationTokenSource();
        private readonly CancellationTokenRegistration _parent;
        private bool _cancelQueued, _cancelRunning, _finished, _disposed;
        internal CancellationToken Token { get; private set; }
        internal PreviewCancellation(CancellationToken parent = default(CancellationToken))
        {
            Token = _source.Token;
            if (parent.CanBeCanceled) _parent = parent.Register(Cancel);
        }
        internal void Cancel()
        {
            lock (_gate)
            {
                if (_finished || _cancelQueued) return;
                _cancelQueued = _cancelRunning = true;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { _source.Cancel(); }
                catch (Exception ex) { TraceLog.Write("Cancel callback failed: " + ex.GetType().Name); }
                finally
                {
                    bool dispose;
                    lock (_gate) { _cancelRunning = false; dispose = ClaimDispose(); }
                    if (dispose) Release();
                }
            });
        }
        // Called when a task has actually returned (not just when the UI is closed).
        internal void Finish()
        {
            bool dispose;
            lock (_gate) { _finished = true; dispose = ClaimDispose(); }
            if (dispose) Release();
        }
        private bool ClaimDispose()
        {
            if (!_finished || _cancelRunning || _disposed) return false;
            _disposed = true;
            return true;
        }
        private void Release()
        {
            _parent.Dispose();
            _source.Dispose();
        }
    }
}
