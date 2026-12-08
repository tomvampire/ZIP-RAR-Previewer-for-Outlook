using System;
using System.IO;
using System.IO.Compression;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Runtime.InteropServices;
using System.Collections.Generic;

internal static class Render
{
    internal const int MaxText=512*1024;
    internal static byte[] Preview(string ext, byte[] bytes, int page, out int pages, out bool image)
    {
        pages=1; image=false;
        if(ext==".dwg") {
            var thumbnail=DwgThumbnail.Read(bytes);
            if(thumbnail==null)return Encoding.UTF8.GetBytes("No supported embedded PNG/BMP thumbnail. Save the original drawing with a thumbnail in AutoCAD; no external handler was called.");
            return Preview(".png",thumbnail,0,out pages,out image);
        }
        if (ext==".pdf") { image=true; return Pdf(bytes,page,out pages); }
        if (new[]{".png",".jpg",".jpeg",".bmp"}.Contains(ext)) {
            image=true; using(var ms=new MemoryStream(bytes,false)) using(var src=Image.FromStream(ms,false,true)) {
                if(src.Width<=0 || src.Height<=0 || (long)src.Width*src.Height>24000000) throw new InvalidDataException("Image exceeds pixel limit.");
                double scale=Math.Min(1.0,1600.0/Math.Max(src.Width,src.Height));
                using(var dst=new Bitmap(Math.Max(1,(int)(src.Width*scale)),Math.Max(1,(int)(src.Height*scale)))) {
                    using(var g=Graphics.FromImage(dst)) {g.Clear(Color.White); g.DrawImage(src,0,0,dst.Width,dst.Height);} return Png(dst);
                }
            }
        }
        if(ext==".xls") return Encoding.UTF8.GetBytes(LegacyXls.Read(bytes,page,out pages));
        if(ext==".doc") return LegacyDoc.Layout(bytes,page,out pages,out image);
        if(ext==".docx" || ext==".xlsx") return Encoding.UTF8.GetBytes(Office(bytes,ext,page,out pages));
        if(new[]{".txt",".csv",".log",".xml",".json",".ini",".md"}.Contains(ext)) {
            if(bytes.Length>MaxText) throw new InvalidDataException("Text preview exceeds 512 KB.");
            using(var r=new StreamReader(new MemoryStream(bytes),Encoding.UTF8,true)) return Encoding.UTF8.GetBytes(r.ReadToEnd());
        }
        throw new InvalidDataException("No preview for this format in the isolated build.");
    }
    static byte[] Png(Bitmap bmp) { using(var ms=new MemoryStream()) { bmp.Save(ms,ImageFormat.Png); if(ms.Length>12*1024*1024) throw new InvalidDataException("Rendered image too large."); return ms.ToArray(); } }
    static XDocument Xml(ZipArchive z,string name) {
        var e=z.GetEntry(name); if(e==null) throw new InvalidDataException("Missing document part: "+name);
        if(e.Length>8*1024*1024) throw new InvalidDataException("XML part exceeds limit.");
        using(var stream=e.Open()) using(var r=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=8*1024*1024})) return XDocument.Load(r);
    }
    static string Office(byte[] bytes,string ext,int page,out int pages) {
        pages=1; var sb=new StringBuilder();
        using(var z=new ZipArchive(new MemoryStream(bytes,false),ZipArchiveMode.Read)) {
            if(z.Entries.Count>2000) throw new InvalidDataException("Too many Office parts.");
            if(ext==".docx") {
                XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                foreach(var p in Xml(z,"word/document.xml").Descendants(w+"p")) {
                    foreach(var t in p.Descendants(w+"t")) {sb.Append(t.Value); if(sb.Length>MaxText) break;} sb.AppendLine(); if(sb.Length>MaxText) break;
                }
            } else {
                XNamespace s="http://schemas.openxmlformats.org/spreadsheetml/2006/main", rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships", pr="http://schemas.openxmlformats.org/package/2006/relationships";
                var sheets=Xml(z,"xl/workbook.xml").Descendants(s+"sheet").Take(100).ToList(); pages=sheets.Count;
                if(page<0 || page>=pages) throw new InvalidDataException("Worksheet index out of range.");
                var sheet=sheets[page]; var id=(string)sheet.Attribute(rel+"id");
                var link=Xml(z,"xl/_rels/workbook.xml.rels").Descendants(pr+"Relationship").Single(x=>(string)x.Attribute("Id")==id);
                string target=(string)link.Attribute("Target")??"";
                if((string)link.Attribute("TargetMode")=="External" || target.Contains("..") || target.Contains(":") || target.Contains("\\")) throw new InvalidDataException("Unsupported worksheet relationship.");
                string part=target.StartsWith("/")?target.TrimStart('/'):"xl/"+target;
                if(!part.StartsWith("xl/worksheets/",StringComparison.Ordinal)) throw new InvalidDataException("Unsupported worksheet part.");
                var shared=z.GetEntry("xl/sharedStrings.xml")==null?new List<string>():Xml(z,"xl/sharedStrings.xml").Descendants(s+"si").Select(x=>String.Concat(x.Descendants(s+"t").Select(t=>t.Value))).ToList();
                sb.AppendLine("Sheet: "+(string)sheet.Attribute("name")+" (cached cell values; formulas not calculated)");
                var styles=z.GetEntry("xl/styles.xml")==null?null:Xml(z,"xl/styles.xml");
                var worksheet=Xml(z,part);
                var format=new WorksheetStyle(styles,worksheet,s);
                sb.AppendLine("Cell\tValue"); int count=0;
                foreach(var c in worksheet.Descendants(s+"c")) {
                    string v=(string)c.Element(s+"v")??"",type=(string)c.Attribute("t"); int index;
                    if(type=="s" && Int32.TryParse(v,out index) && index>=0 && index<shared.Count) v=shared[index];
                    if(type=="inlineStr") v=String.Concat(c.Descendants(s+"t").Select(t=>t.Value));
                    string address=(string)c.Attribute("r")??"";
                    if(!System.Text.RegularExpressions.Regex.IsMatch(address,@"^[A-Z]{1,3}[0-9]{1,7}$"))continue;
                    var fields=format.Fields(c,v,type); v=fields[0];
                    sb.Append(address).Append('\t').Append(v.Replace('\r',' ').Replace('\n',' ').Replace('\t',' '));
                    for(int i=1;i<fields.Length;i++)sb.Append('\t').Append(fields[i]);
                    sb.AppendLine();
                    if(++count>=5000 || sb.Length>MaxText) {sb.AppendLine("[Preview limited]");break;}
                }
            }
        }
        return sb.Length>MaxText?sb.ToString(0,MaxText)+"\r\n[Preview limited]":sb.ToString();
    }
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern void FPDF_InitLibrary();
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern void FPDF_DestroyLibrary();
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern IntPtr FPDF_LoadMemDocument(IntPtr data,int size,IntPtr password);
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern void FPDF_CloseDocument(IntPtr doc);
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern int FPDF_GetPageCount(IntPtr doc);
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern IntPtr FPDF_LoadPage(IntPtr doc,int page);
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern void FPDF_ClosePage(IntPtr page);
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern double FPDF_GetPageWidth(IntPtr page);
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern double FPDF_GetPageHeight(IntPtr page);
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern IntPtr FPDFBitmap_CreateEx(int w,int h,int format,IntPtr buffer,int stride);
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern void FPDFBitmap_Destroy(IntPtr bitmap);
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern void FPDFBitmap_FillRect(IntPtr bitmap,int x,int y,int w,int h,uint color);
    [DllImport("pdfium.dll",CallingConvention=CallingConvention.Cdecl)] static extern void FPDF_RenderPageBitmap(IntPtr bitmap,IntPtr page,int x,int y,int w,int h,int rotate,int flags);
    static byte[] Pdf(byte[] bytes,int index,out int pages) {
        pages=0; var pin=GCHandle.Alloc(bytes,GCHandleType.Pinned); IntPtr doc=IntPtr.Zero,p=IntPtr.Zero,b=IntPtr.Zero; bool init=false;
        try { FPDF_InitLibrary();init=true;doc=FPDF_LoadMemDocument(pin.AddrOfPinnedObject(),bytes.Length,IntPtr.Zero);
            if(doc==IntPtr.Zero) throw new InvalidDataException("PDF cannot be opened (invalid or password protected).");
            pages=FPDF_GetPageCount(doc); if(index<0||index>=pages) throw new InvalidDataException("PDF page out of range.");
            p=FPDF_LoadPage(doc,index);if(p==IntPtr.Zero) throw new InvalidDataException("Cannot load PDF page.");
            double pw=FPDF_GetPageWidth(p),ph=FPDF_GetPageHeight(p); if(!(pw>0&&ph>0)||Double.IsInfinity(pw)||Double.IsInfinity(ph))throw new InvalidDataException("Invalid PDF dimensions.");
            double scale=1600/Math.Max(pw,ph); int w=Math.Max(1,(int)(pw*scale)),h=Math.Max(1,(int)(ph*scale));
            using(var bmp=new Bitmap(w,h,PixelFormat.Format32bppArgb)) {
                var data=bmp.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
                try { b=FPDFBitmap_CreateEx(w,h,4,data.Scan0,data.Stride);if(b==IntPtr.Zero)throw new InvalidDataException("PDF bitmap allocation failed.");FPDFBitmap_FillRect(b,0,0,w,h,0xffffffff);FPDF_RenderPageBitmap(b,p,0,0,w,h,0,0x01); }
                finally { if(b!=IntPtr.Zero){FPDFBitmap_Destroy(b);b=IntPtr.Zero;}bmp.UnlockBits(data); } return Png(bmp);
            }
        } finally {if(p!=IntPtr.Zero)FPDF_ClosePage(p);if(doc!=IntPtr.Zero)FPDF_CloseDocument(doc);if(init)FPDF_DestroyLibrary();pin.Free();}
    }
}
