using System;
using System.IO;
using System.Text;
using System.Linq;

// Only the saved raster preview directory is read. No DWG entity parsing or shell invocation.
internal static class DwgThumbnail
{
    static readonly byte[] Sentinel={0x1F,0x25,0x6D,0x07,0xD4,0x36,0x28,0x28,0x9D,0x57,0xCA,0x3F,0x9D,0x44,0x10,0x2B};
    static bool Match(byte[] b,int p,byte[] sig) { if(p<0||p>b.Length-sig.Length)return false; for(int i=0;i<sig.Length;i++)if(b[p+i]!=sig[i])return false; return true; }
    static uint U32(byte[] b,int p){return BitConverter.ToUInt32(b,p);}
    internal static byte[] Read(byte[] b)
    {
        if(b.Length<32||!Encoding.ASCII.GetString(b,0,6).StartsWith("AC10",StringComparison.Ordinal))return null;
        // DWG header points to the preview sentinel. If unavailable, bounded scan for the directory.
        uint offset=U32(b,13); int start=offset<=Int32.MaxValue?(int)offset:-1;
        if(Match(b,start,Sentinel)){var found=Directory(b,start);if(found!=null)return found;}
        int candidates=0;
        for(int p=0;p<=b.Length-21;p++)if(b[p]==Sentinel[0]&&p!=start&&Match(b,p,Sentinel)) {
            if(++candidates>32)break; var found=Directory(b,p);if(found!=null)return found;
        }
        return null;
    }
    static byte[] Directory(byte[] b,int p)
    {
        if(p>b.Length-21)return null;
        int count=b[p+20], table=p+21; if(count==0||count>64||(long)table+9*count>b.Length)return null;
        foreach(int kind in new[]{6,2})for(int i=0;i<count;i++) {
            int entry=table+i*9; if(b[entry]!=kind)continue;
            uint off=U32(b,entry+1),size=U32(b,entry+5);
            if(off<(long)table+9*count||size<16||size>8*1024*1024||(long)off+size>b.Length)continue;
            int o=(int)off,n=(int)size;
            if(kind==6) {
                if(n<33||!Match(b,o,new byte[]{137,80,78,71,13,10,26,10})||!Match(b,o+12,new byte[]{73,72,68,82}))continue;
                uint w=BE(b,o+16),h=BE(b,o+20);if(w==0||h==0||w>4096||h>4096||(long)w*h>4000000)continue;
                var png=new byte[n];Buffer.BlockCopy(b,o,png,0,n);return png;
            }
            // Only uncompressed BITMAPINFOHEADER DIBs, with validated palette and pixel bounds.
            if(n<40||U32(b,o)!=40||U32(b,o+16)!=0)continue;
            int width=BitConverter.ToInt32(b,o+4),height=BitConverter.ToInt32(b,o+8),bits=BitConverter.ToUInt16(b,o+14);
            if(width<=0||width>4096||height==0||height==Int32.MinValue||Math.Abs(height)>4096||(long)width*Math.Abs(height)>4000000||BitConverter.ToUInt16(b,o+12)!=1||!new[]{1,4,8,24,32}.Contains(bits))continue;
            uint colors=U32(b,o+32);if(bits<=8){if(colors==0)colors=(uint)(1<<bits);if(colors>(1<<bits))continue;}else if(colors!=0)continue;
            long pixels=40+4L*colors, stride=((long)width*bits+31)/32*4;
            if(pixels+stride*Math.Abs(height)>n)continue;
            using(var ms=new MemoryStream(n+14))using(var wr=new BinaryWriter(ms)){
                wr.Write((byte)'B');wr.Write((byte)'M');wr.Write(n+14);wr.Write(0);wr.Write((int)pixels+14);wr.Write(b,o,n);wr.Flush();return ms.ToArray();
            }
        }
        return null;
    }
    static uint BE(byte[] b,int p){return ((uint)b[p]<<24)|((uint)b[p+1]<<16)|((uint)b[p+2]<<8)|b[p+3];}
}
