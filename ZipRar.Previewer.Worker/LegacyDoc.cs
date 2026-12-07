using System;
using System.IO;
using System.Text;
using System.Collections.Generic;

// Bounded, in-memory MS-CFB / MS-DOC main-story text reader. No COM, OLE activation,
// macro execution, field evaluation, network or temporary document files.
internal static partial class LegacyDoc
{
    const int End=-2, Free=-1, Limit=32*1024*1024;
    static void Need(bool b){if(!b)throw new InvalidDataException("Invalid or unsupported binary Word document.");}
    static int I(byte[] b,int p){Need(p>=0&&p<=b.Length-4);return BitConverter.ToInt32(b,p);}
    static int U(byte[] b,int p){Need(p>=0&&p<=b.Length-2);return BitConverter.ToUInt16(b,p);}
    sealed class Cfb {
        readonly byte[] data, dir; readonly int size, sectors; readonly int[] fat; int[] miniFat; byte[] mini; readonly int version;
        int Sector(int id){Need(id>=0&&id<sectors);return (id+1)*size;}
        int[] Ints(byte[] b){Need(b.Length%4==0);var r=new int[b.Length/4];Buffer.BlockCopy(b,0,r,0,b.Length);return r;}
        byte[] Chain(int id,int[] map,byte[] store,int unit,int bias,int length){
            Need(length>=-1&&length<=Limit);if(length==0){return new byte[0];}
            var seen=new HashSet<int>();using(var ms=new MemoryStream()){
                while(id!=End){Need(id>=0&&id<map.Length&&seen.Add(id));long offset=((long)id+bias)*unit;Need(offset>=0&&offset+unit<=store.Length&&ms.Length+unit<=Limit);
                    int take=length<0?unit:Math.Min(unit,length-(int)ms.Length);Need(take>0);ms.Write(store,(int)offset,take);id=map[id];
                    if(length>=0&&ms.Length==length){Need(id==End);break;}}
                Need(length<0||ms.Length==length);return ms.ToArray();}
        }
        internal Cfb(byte[] b){data=b;Need(b.Length>=512&&b.Length<=Limit&&BitConverter.ToUInt64(b,0)==0xE11AB1A1E011CFD0UL);version=U(b,26);int shift=U(b,30);Need(U(b,28)==0xfffe&&U(b,32)==6&&((version==3&&shift==9)||(version==4&&shift==12)));size=1<<shift;Need(b.Length%size==0);sectors=b.Length/size-1;Need(I(b,56)==4096);
            int n=I(b,44);Need(n>0&&n<=sectors&&(long)n*size<=Limit);var ids=new List<int>();var seen=new HashSet<int>();
            Action<int> add=id=>{if(id==Free)return;Sector(id);Need(seen.Add(id)&&ids.Count<n);ids.Add(id);};
            for(int j=0;j<109;j++)add(I(b,76+4*j));int next=I(b,68),count=I(b,72);Need(count>=0&&count<=sectors);var ds=new HashSet<int>();
            for(int j=0;j<count;j++){Need(ds.Add(next));int p=Sector(next);for(int k=0;k<size/4-1;k++)add(I(b,p+k*4));next=I(b,p+size-4);}Need(next==End||count==0&&next==Free);Need(ids.Count==n);
            var f=new byte[n*size];for(int j=0;j<n;j++)Buffer.BlockCopy(b,Sector(ids[j]),f,j*size,size);fat=Ints(f);Need(fat.Length>=sectors);
            dir=Chain(I(b,48),fat,b,size,1,-1);Need(dir.Length>=128&&dir[66]==5);if(version==4)Need(dir.Length/size==I(b,40));
        }
        int Length(int p){int n=I(dir,p+120);Need(n>=0&&n<=Limit&&I(dir,p+124)==0);return n;}
        internal byte[] Stream(string name){
            var seen=new HashSet<int>();var pending=new Stack<int>();pending.Push(I(dir,76));int found=-1;
            while(pending.Count>0){int id=pending.Pop();if(id==Free)continue;Need(id>0&&id<dir.Length/128&&seen.Add(id));int p=id*128;int l=U(dir,p+64);Need(l>=2&&l<=64&&l%2==0);int t=dir[p+66];Need(t==1||t==2);string s=Encoding.Unicode.GetString(dir,p,l-2);if(t==2&&String.Equals(s,name,StringComparison.OrdinalIgnoreCase)){Need(found<0);found=p;}
                pending.Push(I(dir,p+68));pending.Push(I(dir,p+72));}
            Need(found>=0);int len=Length(found),start=I(dir,found+116);if(len>=4096)return Chain(start,fat,data,size,1,len);
            if(len==0)return new byte[0];if(mini==null){int n=I(data,64);Need(n>0&&(long)n*size<=Limit);miniFat=Ints(Chain(I(data,60),fat,data,size,1,n*size));mini=Chain(I(dir,116),fat,data,size,1,Length(0));}
            // A mini stream can have a final partial sector in its logical length.
            if(mini.Length%64!=0)Array.Resize(ref mini,(mini.Length+63)/64*64);
            return Chain(start,miniFat,mini,64,0,len);
        }
    }
    internal static string Read(byte[] b){ return ReadBody(b,null); }
    // Character positions in the main story mapped to physical WordDocument offsets.
    private static string ReadBody(byte[] b, RawStory story){
        var c=new Cfb(b);var w=c.Stream("WordDocument");Need(U(w,0)==0xa5ec&&U(w,2)>=0xc1);int flags=U(w,10);if((flags&0x8100)!=0)throw new InvalidDataException("Password-protected DOC content is not supported.");
        var table=c.Stream((flags&0x0200)!=0?"1Table":"0Table");int p=32;int csw=U(w,p);p+=2+csw*2;int cslw=U(w,p);p+=2;Need(cslw>=4);int total=I(w,p+12);Need(total>=0);p+=cslw*4;int pairs=U(w,p);p+=2;Need(pairs>=34);if(story!=null){story.Word=w;story.Table=table;story.PairBase=p;}int fc=I(w,p+33*8),len=I(w,p+33*8+4);Need(fc>=0&&len>=5&&(long)fc+len<=table.Length);int end=fc+len;p=fc;
        while(p<end&&table[p]==1){int skip=U(table,p+1);Need((long)p+3+skip<=end);p+=3+skip;}
        Need(p<end&&table[p]==2);int plc=I(table,p+1);p+=5;Need(plc>=4&&(plc-4)%12==0&&(long)p+plc<=end);int n=(plc-4)/12;Need(n<=200000&&I(table,p)==0);int cpBase=p,pcdBase=p+(n+1)*4;var sb=new StringBuilder();int cap=100000;
        for(int j=0;j<n;j++){int a=I(table,cpBase+4*j),z=I(table,cpBase+4*(j+1));Need(a>=0&&z>=a);if(a>=total||sb.Length>=cap)break;int take=Math.Min(Math.Min(z,total)-a,cap-sb.Length);uint raw=unchecked((uint)I(table,pcdBase+8*j+2));Need((raw&0x80000000U)==0);bool compressed=(raw&0x40000000U)!=0;long offset=raw&0x3fffffffU;if(compressed){Need(offset%2==0);offset/=2;}int count=take*(compressed?1:2);Need(offset+count<=w.Length);sb.Append((compressed?Encoding.GetEncoding(1252):Encoding.Unicode).GetString(w,(int)offset,count));if(story!=null)for(int k=0;k<take;k++)story.Offsets.Add((int)offset+k*(compressed?1:2));}
        Need(sb.Length==Math.Min(total,cap));if(story!=null){story.Text=sb.ToString();story.Limited=total>cap;}var clean=new StringBuilder();var fields=new Stack<bool>();
        foreach(char ch in sb.ToString()){if(ch=='\u0013'){Need(fields.Count<64);fields.Push(false);continue;}if(ch=='\u0014'&&fields.Count>0){fields.Pop();fields.Push(true);continue;}if(ch=='\u0015'&&fields.Count>0){fields.Pop();continue;}if(fields.Contains(false))continue;
            if(ch=='\r'||ch=='\v'||ch=='\f')clean.AppendLine();else if(ch=='\u0007'||ch=='\t')clean.Append('\t');else if(!Char.IsControl(ch))clean.Append(ch);}
        if(total>cap)clean.AppendLine("\n[Preview limited]");return clean.ToString();
    }
}
