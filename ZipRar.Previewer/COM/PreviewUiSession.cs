using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using ZipRar.Previewer.UI;

namespace ZipRar.Previewer.COM
{
    // Each session owns its HWND and STA. No blocking Invoke/Join from COM callbacks.
    internal sealed class PreviewUiSession
    {
        private static int _nextId;
        private readonly int _id = Interlocked.Increment(ref _nextId);
        private readonly object _gate = new object();
        private readonly PreviewCancellation _lifetime = new PreviewCancellation();
        private Func<CancellationToken, byte[]> _read;
        private IntPtr _parent, _child;
        private NativeRect _rect;
        private uint _threadId;
        private Control _dispatcher;
        private ApplicationContext _context;
        private ArchivePreviewControl _control;
        private volatile bool _stopping;
        private bool _boundsPosted, _focusPosted;
        private long _stopTicks;

        internal PreviewUiSession(IntPtr parent, NativeRect rect, Func<CancellationToken, byte[]> read)
        { _parent = parent; _rect = rect; _read = read; }

        private void Log(string message) { TraceLog.Write("Session " + _id + ": " + message); }
        internal void Start()
        {
            var thread = new Thread(Run) { IsBackground = true, Name = "ZIP/RAR Preview STA" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        private void Run()
        {
            Control dispatcher = null;
            ApplicationContext context = null;
            try
            {
                Log("STA started; " + TraceLog.Resources());
                if (_stopping) return;
                context = new ApplicationContext();
                dispatcher = new Control();
                var handle = dispatcher.Handle;
                lock (_gate)
                {
                    _dispatcher = dispatcher;
                    _context = context;
                    _threadId = NativeMethods.GetCurrentThreadId();
                }
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_stopping) { context.ExitThread(); return; }
                    try
                    {
                        _control = new ArchivePreviewControl(_lifetime.Token, () => _stopping);
                        _control.CreateControl();
                        IntPtr child = _control.Handle;
                        lock (_gate) { _child = child; }
                        _control.HandleDestroyed += (s, e) => { if (!_stopping && !_control.IsRecreatingHandle) Stop(); };
                        if (_stopping) { context.ExitThread(); return; }
                        ApplyBounds();
                        if (_stopping) { context.ExitThread(); return; }
                        _control.Show();
                        Func<CancellationToken, byte[]> read;
                        lock (_gate) { read = _read; _read = null; }
                        if (!_stopping && read != null) _control.LoadArchiveAsync(read);
                        Log("shown");
                    }
                    catch (Exception ex) { Log("startup failed " + ex.GetType().Name); Stop(); context.ExitThread(); }
                }));
                Log("Application.Run starting");
                Application.Run(context);
                Log("Application.Run returned");
            }
            catch (Exception ex) { Log("STA failed " + ex.GetType().Name); }
            finally
            {
                MarkStopping();
                lock (_gate) { _dispatcher = null; _context = null; _child = IntPtr.Zero; _threadId = 0; _read = null; }
                // Fallback for startup failure or an unexpected message-loop exit.
                CleanupControl(dispatcher);
                try { if (dispatcher != null) dispatcher.Dispose(); }
                catch (Exception ex) { Log("dispatcher dispose failed " + ex.GetType().Name); }
                try { if (context != null) context.Dispose(); }
                catch (Exception ex) { Log("context dispose failed " + ex.GetType().Name); }
                _lifetime.Finish();
                long ticks = Interlocked.Read(ref _stopTicks);
                double ms = ticks == 0 ? 0 : (Stopwatch.GetTimestamp() - ticks) * 1000.0 / Stopwatch.Frequency;
                Log("STA cleanup complete; unload ms=" + ms.ToString("F0") + "; " + TraceLog.Resources());
            }
        }

        private void CleanupControl(Control dispatcher)
        {
            var control = _control;
            if (control == null) return;
            _control = null; // idempotent; HandleDestroyed sees _stopping
            try
            {
                Log("cleanup start");
                control.Hide();
                // Reparent to our own hidden HWND before expensive child disposal.
                // Never detach to the desktop or manipulate another handler's HWND.
                if (control.IsHandleCreated && dispatcher != null && dispatcher.IsHandleCreated)
                {
                    IntPtr child = control.Handle, own = dispatcher.Handle;
                    if (NativeMethods.GetParent(child) != own && NativeMethods.IsWindow(child))
                    {
                        Log("detach start");
                        NativeMethods.SetParent(child, own);
                        Log("detach result=" + (NativeMethods.GetParent(child) == own));
                    }
                }
            }
            catch (Exception ex) { Log("hide/detach failed " + ex.GetType().Name); }
            finally
            {
                try { control.Dispose(); }
                catch (Exception ex) { Log("control dispose failed " + ex.GetType().Name); }
                Log("control cleanup returned");
            }
        }

        private bool Post(Action action, bool cleanup = false)
        {
            Control dispatcher;
            lock (_gate) { dispatcher = _dispatcher; }
            if (dispatcher == null) return false;
            try
            {
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_stopping && !cleanup) return;
                    try { action(); }
                    catch (Exception ex) { Log("dispatch failed " + ex.GetType().Name); }
                }));
                return true;
            }
            catch (InvalidOperationException) { return false; }
        }

        internal void UpdateBounds(IntPtr parent, NativeRect rect)
        {
            lock (_gate)
            {
                if (_stopping) return;
                _parent = parent; _rect = rect;
                if (_boundsPosted) return;
                _boundsPosted = true;
            }
            if (!Post(() =>
            {
                lock (_gate) { _boundsPosted = false; }
                if (!_stopping && _control != null) ApplyBounds();
            })) lock (_gate) { _boundsPosted = false; }
        }

        private void ApplyBounds()
        {
            IntPtr parent; NativeRect rect;
            lock (_gate) { parent = _parent; rect = _rect; }
            if (_stopping) return;
            if (!NativeMethods.IsWindow(parent)) throw new InvalidOperationException("Preview host window is unavailable.");
            IntPtr child = _control.Handle;
            if (NativeMethods.GetParent(child) != parent)
            {
                Log("SetParent start; child=" + child + "; parent=" + parent);
                NativeMethods.SetParent(child, parent);
                if (NativeMethods.GetParent(child) != parent) throw new InvalidOperationException("SetParent failed.");
                Log("SetParent complete");
            }
            if (_stopping) return;
            int width = Math.Max(0, rect.Right - rect.Left), height = Math.Max(0, rect.Bottom - rect.Top);
            bool ok = NativeMethods.SetWindowPos(child, IntPtr.Zero, rect.Left, rect.Top, width, height, 0x0010 | 0x0004);
            if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        internal void Focus()
        {
            lock (_gate) { if (_stopping || _focusPosted) return; _focusPosted = true; }
            if (!Post(() =>
            {
                lock (_gate) { _focusPosted = false; }
                if (!_stopping && _control != null) _control.Focus();
            })) lock (_gate) { _focusPosted = false; }
        }
        internal IntPtr QueryFocus()
        {
            uint id; IntPtr child;
            lock (_gate) { if (_stopping) return IntPtr.Zero; id = _threadId; child = _child; }
            if (id == 0 || child == IntPtr.Zero) return IntPtr.Zero;
            var info = new NativeMethods.GuiThreadInfo { Size = (uint)Marshal.SizeOf(typeof(NativeMethods.GuiThreadInfo)) };
            if (!NativeMethods.GetGUIThreadInfo(id, ref info) || _stopping) return IntPtr.Zero;
            return info.Focus == child || NativeMethods.IsChild(child, info.Focus) ? info.Focus : IntPtr.Zero;
        }
        private bool MarkStopping()
        {
            lock (_gate)
            {
                if (_stopping) return false;
                _stopping = true;
                _read = null;
                Interlocked.Exchange(ref _stopTicks, Stopwatch.GetTimestamp());
                _lifetime.Cancel(); // queues only; no worker callback runs under this lock
            }
            return true;
        }
        internal void Stop()
        {
            if (!MarkStopping()) return;
            Log("stop requested");
            // Startup also checks the flag if the dispatcher is not ready yet.
            Post(() =>
            {
                try { CleanupControl(_dispatcher); }
                finally { if (_context != null) _context.ExitThread(); }
            }, true);
        }
    }
}
