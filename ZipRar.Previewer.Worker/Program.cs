using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using ZipRar.Previewer.Archive;

internal static class Program
{
    private const int MaxArchive = 128 * 1024 * 1024;
    private const int MaxEntry = 32 * 1024 * 1024;
    private const int MaxResponse = 36 * 1024 * 1024;
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "--selftest")
            {
                var bytes = File.ReadAllBytes(args[1]);
                var reader = new ArchiveReader(bytes);
                var entries = reader.ListEntries(null, CancellationToken.None);
                var file = entries.Single(e => !e.IsDirectory && e.Key == "hello.txt");
                if (Encoding.UTF8.GetString(reader.ReadEntry(file.Key, null, MaxEntry, CancellationToken.None)) != "NTC worker self-test\n") throw new InvalidDataException("Fixture content mismatch.");
                Console.WriteLine("SELFTEST OK: " + Path.GetFileName(args[1]));
                return 0;
            }
            if (args.Length == 2 && args[0] == "--render-test") {
                int pages; bool image; var result=Render.Preview(Path.GetExtension(args[1]).ToLowerInvariant(),File.ReadAllBytes(args[1]),0,out pages,out image);
                if(result.Length==0 || pages<1) throw new InvalidDataException("Empty render");
                string ext=Path.GetExtension(args[1]).ToLowerInvariant();
                if(ext==".pdf") { if(!image || pages!=2) throw new InvalidDataException("PDF page count mismatch"); result=Render.Preview(ext,File.ReadAllBytes(args[1]),1,out pages,out image); }
                if(ext==".xls") {
                    string t=Encoding.UTF8.GetString(result);
                    if(image||pages!=2||!t.Contains("A1\tC\u00f4ng tr\u00ecnh")||!t.Contains("B2\t1250")||!t.Contains("C2\t25.00%"))throw new InvalidDataException("XLS first sheet mismatch");
                    result=Render.Preview(ext,File.ReadAllBytes(args[1]),1,out pages,out image);
                    if(image||pages!=2||!Encoding.UTF8.GetString(result).Contains("Second sheet XLS"))throw new InvalidDataException("XLS second sheet mismatch");
                    Console.WriteLine("XLS UNICODE, VALUES AND WORKSHEETS OK");
                }
                else if(Path.GetFileName(args[1])=="styled.xlsx") {
                    string t=Encoding.UTF8.GetString(result);
                    if(image||pages!=2||!t.Contains("NTC styled\t1F4E78\tFFFFFF\t1\t0\t14.0\tcenter")||!t.Contains("25.00%")||!t.Contains("1,250"))throw new InvalidDataException("Styled workbook mismatch");
                    result=Render.Preview(ext,File.ReadAllBytes(args[1]),1,out pages,out image);
                    if(!Encoding.UTF8.GetString(result).Contains("Second sheet"))throw new InvalidDataException("Worksheet navigation mismatch");
                }
                else if(Path.GetFileName(args[1])=="thumbnail-invalid.dwg") {if(image||!Encoding.UTF8.GetString(result).Contains("No supported embedded"))throw new InvalidDataException("Invalid DWG was not rejected");}
                else if(ext==".doc") {
                    var original=File.ReadAllBytes(args[1]);string text=LegacyDoc.Read(original);
                    bool styled=Path.GetFileName(args[1])=="formatted.doc";
                    if(!text.Contains(styled?"NTC FORMAT CHECK":"NTC legacy document test")||!text.Contains("C\u00f4ng tr\u00ecnh"))throw new InvalidDataException("Legacy DOC content mismatch");
                    if(!image || result.Length<8 || result[0]!=137 || result[1]!=80 || result[2]!=78 || result[3]!=71)throw new InvalidDataException("DOC page image mismatch");
                    if(styled){
                        LegacyDoc.VerifyStyled(original);if(pages<2)throw new InvalidDataException("DOC page break not rendered");
                        // Check that the rendered bitmap actually contains blue title pixels in the body.
                        using(var m=new MemoryStream(result))using(var bmp=new System.Drawing.Bitmap(m)){
                            bool blue=false;for(int y=0;y<bmp.Height/2&&!blue;y+=2)for(int x=0;x<bmp.Width;x+=2){var c=bmp.GetPixel(x,y);if(c.B>c.R+25&&c.G>c.R+10&&c.R<120){blue=true;break;}}
                            if(!blue)throw new InvalidDataException("DOC formatted title not painted");
                        }
                        var first=result;result=Render.Preview(ext,original,1,out pages,out image);
                        if(!image||result.Length<8||result[0]!=137||result[1]!=80||first.SequenceEqual(result))throw new InvalidDataException("DOC second page not rendered");
                        Console.WriteLine("DOC STYLE AND PAGINATION OK");
                    }
                }
                else if(ext==".docx" || ext==".xlsx") { if(image || !Encoding.UTF8.GetString(result).Contains("NTC test")) throw new InvalidDataException("Office content mismatch"); }
                else if(!image || result.Length<8 || result[0]!=137 || result[1]!=80 || result[2]!=78 || result[3]!=71) throw new InvalidDataException("PNG output mismatch");
                Console.WriteLine("RENDER OK: "+Path.GetFileName(args[1])); return 0;
            }
            if (args.Length == 2 && args[0] == "--security-test") {
                string dir=args[1];
                var bomb=new ArchiveReader(File.ReadAllBytes(Path.Combine(dir,"limit.zip")));
                try {bomb.ReadEntry("large.txt",null,1024,CancellationToken.None);throw new Exception("Size guard did not reject fixture");} catch(InvalidDataException){}
                var enc=new ArchiveReader(File.ReadAllBytes(Path.Combine(dir,"encrypted.zip")));
                var protectedFile=enc.ListEntries("test-only",CancellationToken.None).Single(e=>!e.IsDirectory);
                if(!protectedFile.IsEncrypted || Encoding.UTF8.GetString(enc.ReadEntry(protectedFile.Key,"test-only",1024,CancellationToken.None))!="NTC worker self-test\n")throw new Exception("Encrypted fixture mismatch");
                bool denied=false;try{enc.ReadEntry(protectedFile.Key,"wrong",1024,CancellationToken.None);}catch(SharpCompress.Common.CryptographicException){denied=true;} if(!denied)throw new Exception("Wrong password accepted");
                int pages;bool image; denied=false;
                try{Render.Preview(".docx",File.ReadAllBytes(Path.Combine(dir,"dtd.docx")),0,out pages,out image);}catch(System.Xml.XmlException){denied=true;}
                if(!denied)throw new Exception("DTD guard did not reject fixture");
                denied=false;try{Render.Preview(".doc",new byte[512],0,out pages,out image);}catch(InvalidDataException){denied=true;}
                if(!denied)throw new Exception("Invalid DOC was not rejected");
                Console.WriteLine("SECURITY TEST OK: size limit, encrypted ZIP, wrong password, DTD rejection");return 0;
            }
            if (args.Length != 0) return 2;
            using (var input = new BinaryReader(Console.OpenStandardInput(), Encoding.UTF8))
            using (var response = new MemoryStream())
            using (var output = new BinaryWriter(response, Encoding.UTF8, true))
            {
                string password = null;
                try
                {
                    int op = input.ReadByte();
                    if (op != 1 && op != 3) throw new InvalidDataException("Invalid operation.");
                    password = input.ReadBoolean() ? input.ReadString() : null;
                    string key = op != 1 ? input.ReadString() : null;
                    int page = op == 3 ? input.ReadInt32() : 0;
                    int count = input.ReadInt32();
                    if (count <= 0 || count > MaxArchive) throw new InvalidDataException("Archive size outside limit.");
                    byte[] bytes = input.ReadBytes(count);
                    if (bytes.Length != count) throw new EndOfStreamException();
                    var reader = new ArchiveReader(bytes);
                    output.Write((byte)0);
                    if (op == 1)
                    {
                        var entries = reader.ListEntries(password, CancellationToken.None);
                        output.Write(entries.Count);
                        foreach (var e in entries)
                        {
                            if ((e.Key ?? "").Length > 4096 || (e.Name ?? "").Length > 4096) throw new InvalidDataException("Archive path too long.");
                            output.Write(e.Key ?? ""); output.Write(e.Name ?? "");
                            output.Write(e.IsDirectory); output.Write(e.IsEncrypted); output.Write(e.Size);
                            output.Write(e.Modified.HasValue); if (e.Modified.HasValue) output.Write(e.Modified.Value.ToBinary());
                            if (response.Length > MaxResponse) throw new InvalidDataException("Archive listing exceeds output limit.");
                        }
                    }
                    else
                    {
                        byte[] data = reader.ReadEntry(key, password, MaxEntry, CancellationToken.None);
                        if (op == 3) {
                            int pages; bool image;
                            data=Render.Preview(Path.GetExtension(key).ToLowerInvariant(),data,page,out pages,out image);
                            output.Write(pages); output.Write(image);
                        }
                        output.Write(data.Length); output.Write(data);
                    }
                }
                catch (Exception ex)
                {
                    bool passwordError = false;
                    for (Exception e = ex; e != null; e = e.InnerException)
                        if (e.GetType().FullName == "SharpCompress.Common.CryptographicException" && (e.Message ?? "").IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0) passwordError = true;
                    response.SetLength(0); response.Position = 0;
                    output.Write((byte)(passwordError ? 2 : 1));
                    // Never intentionally include the supplied password in diagnostic output.
                    string message = ex.GetType().FullName + ": " + ex.Message;
                    if (!String.IsNullOrEmpty(password)) message = message.Replace(password, "[redacted]");
                    output.Write(message.Length > 8192 ? message.Substring(0,8192) : message);
                }
                output.Flush();
                using (var pipe = Console.OpenStandardOutput()) { response.Position = 0; response.CopyTo(pipe); pipe.Flush(); }
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
