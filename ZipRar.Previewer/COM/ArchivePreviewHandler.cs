using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Threading;
using System.Runtime.InteropServices.ComTypes;
using ZipRar.Previewer.UI;

namespace ZipRar.Previewer.COM
{
    [ComVisible(true)]
    [Guid(ClassId)]
    [ProgId("ZipRar.Previewer.Outlook")]
    [ClassInterface(ClassInterfaceType.None)]
    public sealed class ArchivePreviewHandler : IPreviewHandler, IInitializeWithStream
    {
        public const string ClassId = "E6C1B624-5DA7-4278-A794-BEA4537C34B6";
        private readonly object _gate = new object();
        private IntPtr _parent;
        private NativeRect _rect;
        private IStream _stream;
        private PreviewUiSession _session;

        public ArchivePreviewHandler()
        {
            TraceLog.Write("Dependencies: isolated archive worker 1.0.1-RC1; UI lifecycle 1.0.1-RC1");
        }

        public void Initialize(IStream stream, uint mode)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            lock (_gate) { _stream = stream; }
            TraceLog.Write("Initialize: stream retained, no read; apartment=" + Thread.CurrentThread.GetApartmentState());
        }

        private static byte[] ReadStream(IStream stream, CancellationToken token)
        {
            TraceLog.Write("Stream: Seek start");
            stream.Seek(0, 0, IntPtr.Zero);
            TraceLog.Write("Stream: Seek complete; Read start");
            const long limit = 128L * 1024 * 1024;
            using (var output = new MemoryStream())
            {
                var buffer = new byte[256 * 1024];
                IntPtr readPtr = Marshal.AllocHGlobal(sizeof(int));
                try
                {
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        Marshal.WriteInt32(readPtr, 0);
                        stream.Read(buffer, buffer.Length, readPtr);
                        int read = Marshal.ReadInt32(readPtr);
                        if (read == 0) break;
                        if (read < 0 || read > buffer.Length) throw new IOException("Invalid COM stream read count.");
                        if (output.Length + read > limit) throw new InvalidDataException("Archive exceeds 128 MB preview limit.");
                        output.Write(buffer, 0, read);
                    }
                    TraceLog.Write("Stream: Read complete; bytes=" + output.Length);
                    return output.ToArray();
                }
                finally { Marshal.FreeHGlobal(readPtr); }
            }
        }

        public void SetWindow(IntPtr hwnd, ref NativeRect rect)
        {
            PreviewUiSession session;
            lock (_gate) { _parent = hwnd; _rect = rect; session = _session; }
            if (session != null) session.UpdateBounds(hwnd, rect);
            TraceLog.Write("SetWindow: " + hwnd);
        }

        public void SetRect(ref NativeRect rect)
        {
            PreviewUiSession session; IntPtr parent;
            lock (_gate) { _rect = rect; session = _session; parent = _parent; }
            if (session != null) session.UpdateBounds(parent, rect);
        }

        public void DoPreview()
        {
            TraceLog.Write("DoPreview: start; apartment=" + Thread.CurrentThread.GetApartmentState());
            PreviewUiSession old, session;
            lock (_gate)
            {
                if (_parent == IntPtr.Zero || _stream == null) throw new InvalidOperationException("Preview not initialized.");
                var stream = _stream;
                old = _session;
                session = new PreviewUiSession(_parent, _rect, token => ReadStream(stream, token));
                _session = session;
            }
            if (old != null) old.Stop();
            session.Start();
            TraceLog.Write("DoPreview: STA session scheduled; returning to host");
        }

        public void Unload()
        {
            PreviewUiSession session;
            lock (_gate) { session = _session; _session = null; _stream = null; _parent = IntPtr.Zero; }
            if (session != null) session.Stop();
            TraceLog.Write("Unload: asynchronous UI cleanup requested");
        }
        public void SetFocus()
        {
            PreviewUiSession session; lock (_gate) { session = _session; }
            if (session != null) session.Focus();
        }
        public void QueryFocus(out IntPtr hwnd)
        {
            PreviewUiSession session; lock (_gate) { session = _session; }
            hwnd = session == null ? IntPtr.Zero : session.QueryFocus();
        }
        public int TranslateAccelerator(ref NativeMessage message) { return 1; }
    }

    internal static class NativeMethods
    {
        [DllImport("user32.dll")] internal static extern IntPtr GetParent(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetParent(IntPtr child, IntPtr newParent);
        [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsChild(IntPtr parent, IntPtr hwnd);
        [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetGUIThreadInfo(uint id, ref GuiThreadInfo info);
        [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();
        [StructLayout(LayoutKind.Sequential)] internal struct GuiThreadInfo
        {
            internal uint Size, Flags;
            internal IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            internal NativeRect CaretRect;
        }
    }
}
