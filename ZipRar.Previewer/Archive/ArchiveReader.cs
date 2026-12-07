using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ZipRar.Previewer.COM;

namespace ZipRar.Previewer.Archive
{
    public sealed class ArchiveWorkerPasswordException : IOException
    { public ArchiveWorkerPasswordException(string message) : base(message) {} }

    public sealed class ArchiveReader
    {
        private readonly byte[] _archiveBytes;
        private const int MaxResponse = 36 * 1024 * 1024;
        public ArchiveReader(byte[] bytes) { _archiveBytes = bytes ?? throw new ArgumentNullException(nameof(bytes)); }

        private static void Kill(Process process)
        { try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) {} catch (System.ComponentModel.Win32Exception) {} }

        private static byte[] ReadBounded(Stream stream)
        {
            using (var output = new MemoryStream())
            {
                byte[] buf = new byte[16384]; int n;
                while ((n = stream.Read(buf,0,buf.Length)) != 0)
                { if (output.Length + n > MaxResponse) throw new InvalidDataException("Worker response exceeds limit."); output.Write(buf,0,n); }
                return output.ToArray();
            }
        }
        private byte[] Call(byte op, string key, string password, CancellationToken token, int page=0)
        {
            token.ThrowIfCancellationRequested();
            string dir = Path.Combine(Path.GetDirectoryName(typeof(ArchiveReader).Assembly.Location), "Worker");
            string exe = Path.Combine(dir, "ZipRar.Previewer.Worker.exe");
            if (!File.Exists(exe) || !File.Exists(exe + ".config")) throw new FileNotFoundException("Private archive worker or its config missing.", exe);
            using (var process = new Process { StartInfo = new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true } })
            {
                if (!process.Start()) throw new IOException("Archive worker could not start.");
                TraceLog.Write("Archive worker: started PID=" + process.Id);
                // All I/O is concurrent; no attachment bytes or password are written to disk or command line.
                using (token.Register(() => Kill(process)))
                {
                    var send = Task.Run(() => {
                        using (var writer = new BinaryWriter(process.StandardInput.BaseStream, Encoding.UTF8))
                        { writer.Write(op); writer.Write(password != null); if (password != null) writer.Write(password); if (op != 1) writer.Write(key); if (op == 3) writer.Write(page); writer.Write(_archiveBytes.Length); writer.Write(_archiveBytes); writer.Flush(); }
                    });
                    var receive = Task.Run(() => ReadBounded(process.StandardOutput.BaseStream));
                    var errors = Task.Run(() => ReadBounded(process.StandardError.BaseStream));
                    try
                    {
                        var all = new Task[] {send,receive,errors};
                        if (!Task.WaitAll(all, 20000, token)) throw new TimeoutException("Archive worker exceeded 20 seconds.");
                        if (!process.WaitForExit(1000)) throw new TimeoutException("Archive worker did not exit.");
                        token.ThrowIfCancellationRequested();
                        if (process.ExitCode != 0) throw new IOException("Archive worker exit " + process.ExitCode + ": " + Encoding.UTF8.GetString(errors.Result));
                        TraceLog.Write("Archive worker: completed; response bytes=" + receive.Result.Length);
                        return receive.Result;
                    }
                    finally
                    {
                        Kill(process);
                        // Observe any late pipe failures; do not block the preview UI waiting for them.
                        foreach (var task in new Task[] {send,receive,errors})
                            task.ContinueWith(t => { var ignored = t.Exception; }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    }
                }
            }
        }
        private static void Check(BinaryReader reader)
        {
            byte status = reader.ReadByte();
            if (status == 0) return;
            string error = reader.ReadString();
            if (status == 2) throw new ArchiveWorkerPasswordException(error);
            throw new IOException(error);
        }
        public List<ArchiveEntryInfo> ListEntries(string password, CancellationToken token)
        {
            using (var reader = new BinaryReader(new MemoryStream(Call(1,null,password,token),false)))
            {
                Check(reader); int count = reader.ReadInt32();
                if (count < 0 || count > 2000) throw new InvalidDataException("Invalid entry count.");
                var result = new List<ArchiveEntryInfo>(count);
                for (int i=0;i<count;i++)
                {
                    token.ThrowIfCancellationRequested();
                    var e = new ArchiveEntryInfo { Key=reader.ReadString(),Name=reader.ReadString(),IsDirectory=reader.ReadBoolean(),IsEncrypted=reader.ReadBoolean(),Size=reader.ReadInt64() };
                    if (reader.ReadBoolean()) e.Modified=DateTime.FromBinary(reader.ReadInt64()); result.Add(e);
                }
                return result;
            }
        }
        public sealed class Rendered { public int Pages; public bool Image; public byte[] Data; }
        public Rendered Preview(string key,string password,int page,CancellationToken token)
        {
            using(var r=new BinaryReader(new MemoryStream(Call(3,key,password,token,page),false))) {
                Check(r); int pages=r.ReadInt32(); bool image=r.ReadBoolean(); int size=r.ReadInt32();
                if(pages<1 || size<0 || size>12*1024*1024) throw new InvalidDataException("Invalid render response.");
                var data=r.ReadBytes(size); if(data.Length!=size)throw new EndOfStreamException();
                return new Rendered{Pages=pages,Image=image,Data=data};
            }
        }
    }
}
