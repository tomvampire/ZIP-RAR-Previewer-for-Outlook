using System;
namespace ZipRar.Previewer.Archive
{
    public sealed class ArchiveEntryInfo
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public bool IsDirectory { get; set; }
        public bool IsEncrypted { get; set; }
        public long Size { get; set; }
        public DateTime? Modified { get; set; }
        public override string ToString() { return Name; }
    }
}
