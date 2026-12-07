using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Common.Options;
using SharpCompress.Readers;

namespace ZipRar.Previewer.Archive
{
    public sealed class ArchiveReader
    {
        private readonly byte[] _archiveBytes;
        public ArchiveReader(byte[] archiveBytes) { _archiveBytes = archiveBytes ?? throw new ArgumentNullException(nameof(archiveBytes)); }

        public List<ArchiveEntryInfo> ListEntries(string password, CancellationToken token)
        {
            using (var ms = new MemoryStream(_archiveBytes, false))
            using (var archive = ArchiveFactory.OpenArchive(ms, (password == null ? ReaderOptions.ForExternalStream : ReaderOptions.ForExternalStream.WithPassword(password))))
            {
                var result = new List<ArchiveEntryInfo>();
                foreach (var e in archive.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (result.Count >= 2000) throw new InvalidDataException("Archive exceeds the 2,000-entry preview limit.");
                    result.Add(new ArchiveEntryInfo { Key = e.Key, Name = e.Key, IsDirectory = e.IsDirectory,
                        IsEncrypted = e.IsEncrypted, Size = e.Size, Modified = e.LastModifiedTime });
                }
                return result;
            }
        }

        public byte[] ReadEntry(string key, string password, long maxBytes, CancellationToken token)
        {
            using (var ms = new MemoryStream(_archiveBytes, false))
            using (var archive = ArchiveFactory.OpenArchive(ms, (password == null ? ReaderOptions.ForExternalStream : ReaderOptions.ForExternalStream.WithPassword(password))))
            {
                var entry = archive.Entries.SingleOrDefault(e => { token.ThrowIfCancellationRequested(); return !e.IsDirectory && String.Equals(e.Key, key, StringComparison.Ordinal); });
                if (entry == null) throw new FileNotFoundException("Không tìm thấy entry trong archive.", key);
                if (entry.Size > maxBytes) throw new InvalidDataException("File vượt giới hạn preview được cấu hình.");
                using (var input = entry.OpenEntryStream())
                using (var output = new MemoryStream())
                {
                    var buffer = new byte[81920]; int read; long total = 0;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        total += read;
                        if (total > maxBytes) throw new InvalidDataException("Dữ liệu giải nén vượt giới hạn preview.");
                        output.Write(buffer, 0, read);
                    }
                    return output.ToArray();
                }
            }
        }
    }
}
