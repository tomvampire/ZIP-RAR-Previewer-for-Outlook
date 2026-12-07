using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// Approximate, read-only main-story page layout. Only a bounded subset of direct
// MS-DOC character/paragraph SPRMs is interpreted. No Word, RTF engine, OLE,
// external relationships, embedded fonts, images or macro execution.
internal static partial class LegacyDoc {
    private sealed class RawStory {
        internal byte[] Word, Table;
        internal int PairBase;
        internal string Text;
        internal bool Limited;
        internal readonly List<int> Offsets=new List<int>();
    }
    private sealed class PropRange { internal int Start, End; internal byte[] Bytes; }
    private static byte[] Pair(RawStory d,int index){
        int p=d.PairBase+8*index, start=I(d.Word,p),len=I(d.Word,p+4);
        if(len==0)return new byte[0];
        Need(start>=0&&len>0&&(long)start+len<=d.Table.Length&&len<=4*1024*1024);
        var result=new byte[len];Buffer.BlockCopy(d.Table,start,result,0,len);return result;
    }
    private static List<PropRange> Ranges(RawStory d,bool para){
        var plc=Pair(d,para?13:12);var ranges=new List<PropRange>();
        if(plc.Length==0)return ranges;
        Need(plc.Length>=4&&(plc.Length-4)%8==0);
        int n=(plc.Length-4)/8;Need(n<=8192);
        for(int j=0;j<n;j++){
            int pn=I(plc,4*(n+1+j))&0x003fffff;long loc=(long)pn*512;
            Need(loc+512<=d.Word.Length);int f=(int)loc, count=d.Word[f+511], stride=para?13:1;
            Need(count>0&&4*(count+1)+stride*count<=511);
            for(int k=0;k<count;k++){
                int a=I(d.Word,f+4*k),z=I(d.Word,f+4*(k+1));Need(a>=0&&z>=a);
                int rel=2*d.Word[f+4*(count+1)+stride*k];
                if(rel==0||a==z)continue;
                Need(rel>=4*(count+1)+stride*count&&rel<511);
                int pos=f+rel, cb=d.Word[pos++],len=cb;
                if(para){if(cb==0){Need(pos<f+511);len=2*d.Word[pos++];}else len=2*cb-1;Need(len>=2);pos+=2;len-=2;}
                Need(len>=0&&pos+len<=f+511);
                var b=new byte[len];Buffer.BlockCopy(d.Word,pos,b,0,len);
                ranges.Add(new PropRange{Start=a,End=z,Bytes=b});Need(ranges.Count<=100000);
            }
        }
        ranges.Sort((a,b)=>a.Start.CompareTo(b.Start));
        for(int i=1;i<ranges.Count;i++)Need(ranges[i-1].End<=ranges[i].Start);
        return ranges;
    }
    private static PropRange At(List<PropRange> ranges,int offset){
        int a=0,b=ranges.Count-1;while(a<=b){int m=a+(b-a)/2;var r=ranges[m];if(offset<r.Start)b=m-1;else if(offset>=r.End)a=m+1;else return r;}return null;
    }
    private static void Sprms(byte[] b,Action<int,int,int> apply){
        for(int p=0;p+2<=b.Length;){int op=U(b,p);p+=2;int spra=op>>13,len;
            switch(spra){case 0:case 1:len=1;break;case 2:case 4:case 5:len=2;break;case 3:len=4;break;case 7:len=3;break;
                case 6:if(p>=b.Length)return; // complex table/tab operands not interpreted
                    if(op==0xd608||op==0xd606||op==0xc615)return;
                    len=b[p++];break;default:return;}
            if(len>b.Length-p)return;apply(op,p,len);p+=len;
        }
    }
    private static List<string> FontNames(RawStory d){
        var b=Pair(d,15);var fonts=new List<string>();if(b.Length<4)return fonts;
        int n=U(b,0),p=4;Need(n<=4096&&U(b,2)==0);
        for(int j=0;j<n;j++){Need(p<b.Length);int len=b[p]+1;Need(len>=42&&p+len<=b.Length);int end=p+40;while(end+1<p+len&&U(b,end)!=0)end+=2;
            string name=Encoding.Unicode.GetString(b,p+40,end-p-40).Trim();fonts.Add(name.Length>0&&name.Length<=64?name:"Times New Roman");p+=len;}
        return fonts;
    }
    private sealed class CharStyle {
        internal float Size=11;internal string Family="Times New Roman";internal FontStyle Flags;internal Color Color=Color.Black;
        internal string Key {get{return Family+"|"+Size.ToString(CultureInfo.InvariantCulture)+"|"+(int)Flags;}}
    }
    private static readonly Color[] Palette={Color.Black,Color.Black,Color.Blue,Color.Cyan,Color.Lime,Color.Magenta,Color.Red,Color.Yellow,Color.White,Color.DarkBlue,Color.DarkCyan,Color.DarkGreen,Color.DarkMagenta,Color.DarkRed,Color.Olive,Color.Gray,Color.Silver};
    private static CharStyle Ch(PropRange r,List<string> fonts){
        var s=new CharStyle();if(fonts.Count>0)s.Family=fonts[0];if(r==null)return s;var b=r.Bytes;
        Sprms(b,(op,p,n)=>{
            switch(op){
                case 0x0835:Toggle(s,FontStyle.Bold,b[p]);break;
                case 0x0836:Toggle(s,FontStyle.Italic,b[p]);break;
                case 0x0837:Toggle(s,FontStyle.Strikeout,b[p]);break;
                case 0x2a3e:Toggle(s,FontStyle.Underline,(byte)(b[p]==0?0:1));break;
                case 0x4a43: s.Size=Math.Max(6,Math.Min(72,U(b,p)/2f));break;
                case 0x4a4f:case 0x4a51:int f=U(b,p);if(f<fonts.Count)s.Family=fonts[f];break;
                case 0x2a42:if(b[p]<Palette.Length)s.Color=Palette[b[p]];break;
                case 0x6870:if(b[p+3]==0)s.Color=Color.FromArgb(b[p],b[p+1],b[p+2]);break;
            }
        });return s;
    }
    private static void Toggle(CharStyle s,FontStyle bit,byte v){if(v==1||v==129)s.Flags|=bit;else if(v==0)s.Flags&=~bit;}
    private sealed class ParaStyle {internal int Align;internal float Left,Right,First,Before,After=4,LineHeight,LineMultiplier=1;internal bool Break;}
    private static ParaStyle Pa(PropRange r){var s=new ParaStyle();if(r==null)return s;var b=r.Bytes;Sprms(b,(op,p,n)=>{
        float tw=n>=2?(short)U(b,p)/20f:0;
        switch(op){case 0x2403:case 0x2461:s.Align=b[p];break;
            case 0x840e:case 0x845d:s.Right=Math.Max(0,Math.Min(160,tw));break;
            case 0x840f:case 0x845e:s.Left=Math.Max(0,Math.Min(160,tw));break;
            case 0x8411:case 0x8460:s.First=Math.Max(-60,Math.Min(100,tw));break;
            case 0x6412: if(U(b,p+2)==1)s.LineMultiplier=Math.Max(.8f,Math.Min(3f,(short)U(b,p)/240f));else s.LineHeight=Math.Max(0,Math.Min(100,Math.Abs(tw)));break;
            case 0xa413:s.Before=Math.Max(0,Math.Min(72,tw));break;
            case 0xa414:s.After=Math.Max(0,Math.Min(72,tw));break;
            case 0x2407:s.Break=b[p]==1;break;
        }
    });return s;}
    private sealed class Segment {internal string Text;internal CharStyle Style;internal float W;internal Font Font;}
    private sealed class Paragraph {internal readonly List<Segment> Segments=new List<Segment>();internal ParaStyle Style;internal bool PageAfter;}
    private static List<Paragraph> Paragraphs(RawStory d,List<PropRange> ch,List<PropRange> pa,List<string> fonts){
        var result=new List<Paragraph>();var fields=new Stack<bool>();var p=new Paragraph();var sb=new StringBuilder();PropRange old=null;CharStyle style=Ch(null,fonts);int hidden=0;
        Action flush=()=>{if(sb.Length>0){p.Segments.Add(new Segment{Text=sb.ToString(),Style=style});sb.Clear();}};
        int limit=Math.Min(d.Text.Length,60000);if(limit<d.Text.Length)d.Limited=true;
        if(limit>0&&Char.IsHighSurrogate(d.Text[limit-1]))limit--;
        for(int i=0;i<limit;i++){
            char c=d.Text[i];if(c=='\u0013'){Need(fields.Count<64);fields.Push(false);hidden++;continue;}if(c=='\u0014'&&fields.Count>0){if(!fields.Pop())hidden--;fields.Push(true);continue;}if(c=='\u0015'&&fields.Count>0){if(!fields.Pop())hidden--;continue;}if(hidden>0)continue;
            if(c=='\r'||c=='\v'||c=='\f'){flush();p.Style=Pa(At(pa,d.Offsets[i]));p.PageAfter=c=='\f';result.Add(p);p=new Paragraph();continue;}
            var current=At(ch,d.Offsets[i]);if(current!=old){flush();style=Ch(current,fonts);old=current;}
            if(c=='\t'||c=='\u0007')sb.Append("    ");else if(!Char.IsControl(c))sb.Append(c);
        }
        flush();if(p.Segments.Count>0||result.Count==0){p.Style=Pa(limit>0?At(pa,d.Offsets[limit-1]):null);result.Add(p);}return result;
    }
    private sealed class Paper {
        internal float Width=595,Height=842,Left=54,Right=54,Top=54,Bottom=54;
    }
    private static Paper FirstPaper(RawStory d){
        var paper=new Paper();try{var plc=Pair(d,6);if(plc.Length<20||(plc.Length-4)%16!=0)return paper;int n=(plc.Length-4)/16;
            int fc=I(plc,4*(n+1)+2);if(fc<0)return paper;int len=U(d.Word,fc);Need(len<=16384&&(long)fc+2+len<=d.Word.Length);
            var b=new byte[len];Buffer.BlockCopy(d.Word,fc+2,b,0,len);
            Sprms(b,(op,p,k)=>{if(k!=2)return;float v=U(b,p)/20f;switch(op){case 0xb01f:paper.Width=v;break;case 0xb020:paper.Height=v;break;case 0xb021:paper.Left=v;break;case 0xb022:paper.Right=v;break;case 0x9023:paper.Top=Math.Max(0,(short)U(b,p)/20f);break;case 0x9024:paper.Bottom=Math.Max(0,(short)U(b,p)/20f);break;}});
            if(paper.Width<200||paper.Height<200||paper.Width>1440||paper.Height>1440||paper.Width/paper.Height>4||paper.Height/paper.Width>4||paper.Width-paper.Left-paper.Right<120||paper.Height-paper.Top-paper.Bottom<120)return new Paper();
        }catch(InvalidDataException){return new Paper();}return paper;
    }
    private sealed class PagePainter : IDisposable {
        private readonly float W,H,Left,Right,Top,Bottom;
        private const int MaxPages=60;
        private readonly Dictionary<string,Font> fonts=new Dictionary<string,Font>();
        private readonly Bitmap bitmap;
        private readonly Graphics g;private readonly StringFormat format;
        private readonly int wanted;private int page;private float y;private bool hasContent;internal bool Limited;
        internal PagePainter(int index,Paper paper){wanted=index;W=paper.Width;H=paper.Height;Left=paper.Left;Right=paper.Right;Top=paper.Top;Bottom=H-Math.Max(paper.Bottom,40);y=Top;float scale=1600/Math.Max(W,H);bitmap=new Bitmap(Math.Max(1,(int)(W*scale)),Math.Max(1,(int)(H*scale)),PixelFormat.Format24bppRgb);g=Graphics.FromImage(bitmap);g.Clear(Color.White);g.PageUnit=GraphicsUnit.Pixel;g.ScaleTransform(bitmap.Width/W,bitmap.Height/H);g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;format=(StringFormat)StringFormat.GenericTypographic.Clone();format.FormatFlags|=StringFormatFlags.MeasureTrailingSpaces|StringFormatFlags.NoWrap;}
        private Font GetFont(CharStyle s){Font f;if(fonts.TryGetValue(s.Key,out f))return f;if(fonts.Count>=128){Limited=true;return fonts.Values.First();}try{f=new Font(s.Family,s.Size,s.Flags,GraphicsUnit.Pixel);}catch(ArgumentException){f=new Font(FontFamily.GenericSerif,s.Size,FontStyle.Regular,GraphicsUnit.Pixel);}fonts.Add(s.Key,f);return f;}
        private float Measure(string t,Font f){return g.MeasureString(t,f,PointF.Empty,format).Width;}
        private bool Next(){if(page+1>=MaxPages){Limited=true;return false;}page++;y=Top;hasContent=false;return true;}
        internal bool Paragraph(Paragraph p){var st=p.Style??new ParaStyle();if(st.Break&&hasContent&&!Next())return false;y+=st.Before;
            var line=new List<Segment>();float used=0,height=14;bool first=true;
            Func<float> right=()=>Math.Min(W-80-Left,Right+st.Right);Func<float> left=()=>Math.Min(W-right()-80,Left+st.Left+(first?Math.Max(-st.Left,st.First):0));Func<float> width=()=>Math.Max(80,W-right()-left());
            Func<bool> draw=()=>{
                float advance=Math.Max(height*st.LineMultiplier,st.LineHeight);if(y+advance>Bottom&&!Next())return false;float x=left();if(st.Align==1)x+=(width()-used)/2;else if(st.Align==2)x+=width()-used;x=Math.Max(Left,x);
                if(page==wanted){foreach(var t in line){using(var brush=new SolidBrush(t.Style.Color)){g.DrawString(t.Text,t.Font,brush,new PointF(x,y+height-t.Font.GetHeight(g)),format);}x+=t.W;}}
                hasContent=true;y+=advance+1;line.Clear();used=0;height=14;first=false;return true;
            };
            foreach(var seg in p.Segments){var font=GetFont(seg.Style);int at=0;while(at<seg.Text.Length){int end=at+1;bool space=Char.IsWhiteSpace(seg.Text[at]);while(end<seg.Text.Length&&Char.IsWhiteSpace(seg.Text[end])==space&&end-at<64)end++;
                    if(end<seg.Text.Length&&Char.IsHighSurrogate(seg.Text[end-1]))end++;string text=seg.Text.Substring(at,end-at);at=end;
                    float w=Measure(text,font);if(used+w>width()&&line.Count>0){if(!draw())return false;if(space)continue;}
                    // Long words are split at text-element boundaries, never clipped silently.
                    if(w>width()){var elements=StringInfo.GetTextElementEnumerator(text);while(elements.MoveNext()){string e=elements.GetTextElement();float ew=Measure(e,font);if(used+ew>width()&&line.Count>0&&!draw())return false;line.Add(new Segment{Text=e,Style=seg.Style,W=ew,Font=font});used+=ew;height=Math.Max(height,font.GetHeight(g));}}
                    else{line.Add(new Segment{Text=text,Style=seg.Style,W=w,Font=font});used+=w;height=Math.Max(height,font.GetHeight(g));}
                }}
            if((line.Count>0||first)&&!draw())return false;y+=st.After;if(p.PageAfter&&!Next())return false;return true;
        }
        internal byte[] Finish(out int pages){pages=page+1;Need(wanted>=0&&wanted<pages);using(var f=new Font("Segoe UI",8,GraphicsUnit.Pixel))using(var br=new SolidBrush(Color.DimGray)){
                g.DrawString("DOC | Approximate body layout - not original pagination",f,br,Math.Max(12,Left),H-32);g.DrawString((wanted+1)+" / "+pages+(Limited?" | Preview limited":""),f,br,Math.Max(12,Left),H-20);}
            using(var ms=new MemoryStream()){bitmap.Save(ms,ImageFormat.Png);Need(ms.Length<=12*1024*1024);return ms.ToArray();}}
        public void Dispose(){format.Dispose();g.Dispose();foreach(var f in fonts.Values)f.Dispose();bitmap.Dispose();}
    }
    internal static byte[] Layout(byte[] bytes,int page,out int pages,out bool image){
        var d=new RawStory();string plain=ReadBody(bytes,d);pages=1;image=false;if(String.IsNullOrWhiteSpace(plain))return Encoding.UTF8.GetBytes(plain);
        List<Paragraph> ps;
        try{ps=Paragraphs(d,Ranges(d,false),Ranges(d,true),FontNames(d));}
        catch(InvalidDataException){return Encoding.UTF8.GetBytes(plain);}
        using(var painter=new PagePainter(page,FirstPaper(d))){painter.Limited=d.Limited;foreach(var p in ps)if(!painter.Paragraph(p))break;var png=painter.Finish(out pages);image=true;return png;}
    }
    // A deterministic parser test uses a real Word 97 fixture, rather than merely checking PNG magic.
    internal static void VerifyStyled(byte[] bytes){var d=new RawStory();string text=ReadBody(bytes,d);var fonts=FontNames(d);var ch=Ranges(d,false);var pa=Ranges(d,true);
        Need(text.Contains("NTC FORMAT CHECK")&&text.Contains("C\u00f4ng tr\u00ecnh"));
        int pos=d.Text.IndexOf("NTC FORMAT CHECK",StringComparison.Ordinal);Need(pos>=0);var s=Ch(At(ch,d.Offsets[pos]),fonts);Need((s.Flags&FontStyle.Bold)!=0&&s.Size>=18&&s.Color.ToArgb()==Color.FromArgb(31,78,120).ToArgb());
        int end=d.Text.IndexOf('\r',pos);Need(end>=0&&Pa(At(pa,d.Offsets[end])).Align==1);
    }
}
