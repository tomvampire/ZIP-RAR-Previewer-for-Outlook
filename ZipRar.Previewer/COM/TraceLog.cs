using System;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
namespace ZipRar.Previewer.COM
{
    internal static class TraceLog
    {
        private static readonly object Gate = new object();
        [DllImport("user32.dll")] private static extern uint GetGuiResources(IntPtr process, uint flags);
        internal static string Resources()
        {
            try { using (var p = Process.GetCurrentProcess()) return "GDI=" + GetGuiResources(p.Handle, 0) + "; USER=" + GetGuiResources(p.Handle, 1) + "; threads=" + p.Threads.Count; }
            catch { return "resources unavailable"; }
        }
        internal static void Write(string stage)
        {
            try
            {
                int pid; using (var p = Process.GetCurrentProcess()) pid = p.Id;
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + pid + "/t" + Thread.CurrentThread.ManagedThreadId + "] " + stage;
                Debug.WriteLine(line);
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string path = Path.Combine(Path.GetDirectoryName(local), "LocalLow", "ZipRar-Previewer-1.0.0-RC1-" + pid + ".log");
                lock (Gate)
                {
                    if (File.Exists(path) && new FileInfo(path).Length >= 512 * 1024)
                    { string previous = path + ".previous"; if (File.Exists(previous)) File.Delete(previous); File.Move(path, previous); }
                    File.AppendAllText(path, line + Environment.NewLine);
                }
            }
            catch { /* Best effort only. */ }
        }
    }
}
