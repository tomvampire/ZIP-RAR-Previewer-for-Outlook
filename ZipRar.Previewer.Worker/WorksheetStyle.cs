using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

// Read-only subset of OOXML styles. No formula recalculation, relationships or external fonts loaded.
internal sealed class WorksheetStyle
{
    readonly XNamespace s;
    readonly List<XElement> xfs, fonts, fills;
    readonly int[] widths=new int[16385];
    readonly Dictionary<int,double> heights=new Dictionary<int,double>();
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    internal WorksheetStyle(XDocument styles,XDocument sheet,XNamespace ns) {
        s=ns; var root=styles==null?null:styles.Root;
        xfs=Items(root,"cellXfs","xf");fonts=Items(root,"fonts","font");fills=Items(root,"fills","fill");
        foreach(var c in sheet.Descendants(s+"col").Take(2048)){
            int first=Math.Max(1,Int(c.Attribute("min"),0)),last=Math.Min(16384,Int(c.Attribute("max"),0));
            int w=(int)Math.Max(24,Math.Min(500,Num(c.Attribute("width"),15)*7+5));
            for(int col=first;col<=last;col++)if(widths[col]==0)widths[col]=w;
        }
        foreach(var r in sheet.Descendants(s+"row").Take(10000)){int index=Int(r.Attribute("r"),0);double h=Num(r.Attribute("ht"),0);if(index>0&&h>0)heights[index]=h;}
    }
    List<XElement> Items(XElement root,string group,string tag){var g=root==null?null:root.Element(s+group);return g==null?new List<XElement>():g.Elements(s+tag).Take(65536).ToList();}
    static int Int(XAttribute a,int fallback){int v;return a!=null&&int.TryParse(a.Value,NumberStyles.Integer,Inv,out v)?v:fallback;}
    static double Num(XAttribute a,double fallback){double v;return a!=null&&double.TryParse(a.Value,NumberStyles.Float,Inv,out v)&&!double.IsNaN(v)&&!double.IsInfinity(v)?v:fallback;}
    static string Color(XElement e){string c=e==null?null:(string)e.Attribute("rgb");if(c==null||(c.Length!=6&&c.Length!=8)||!c.All(Uri.IsHexDigit))return "";return c.Substring(c.Length-6);}
    static XElement At(List<XElement> l,int i){return i>=0&&i<l.Count?l[i]:null;}
    XElement El(XElement e,string n){return e==null?null:e.Element(s+n);}
    bool On(XElement e,string n){var x=El(e,n);return x!=null&&(string)x.Attribute("val")!="0"&&(string)x.Attribute("val")!="false";}
    internal string[] Fields(XElement cell,string value,string type){
        var xf=At(xfs,Int(cell.Attribute("s"),0));var font=At(fonts,Int(xf==null?null:xf.Attribute("fontId"),0));var fill=At(fills,Int(xf==null?null:xf.Attribute("fillId"),0));
        var pat=El(fill,"patternFill");string bg=pat!=null&&(string)pat.Attribute("patternType")=="solid"?Color(El(pat,"fgColor")):"";
        var align=El(xf,"alignment");string horizontal=align==null?"":(string)align.Attribute("horizontal")??"";
        if(horizontal!="left"&&horizontal!="right"&&horizontal!="center")horizontal="";
        int col=0,row=0;string address=(string)cell.Attribute("r")??"";int i=0;while(i<address.Length&&address[i]>='A'&&address[i]<='Z'){col=col*26+address[i]-'A'+1;i++;}int.TryParse(address.Substring(i),out row);
        int width=0,height=0;double h;
        if(col>=1&&col<widths.Length)width=widths[col];
        if(heights.TryGetValue(row,out h))height=(int)Math.Max(18,Math.Min(180,h*4/3));
        int fmt=Int(xf==null?null:xf.Attribute("numFmtId"),0);double number;
        if((type==null||type=="n")&&double.TryParse(value,NumberStyles.Float,Inv,out number)&&!double.IsNaN(number)&&!double.IsInfinity(number)){
            switch(fmt){case 1:value=number.ToString("0",Inv);break;case 2:value=number.ToString("0.00",Inv);break;case 3:value=number.ToString("#,##0",Inv);break;case 4:value=number.ToString("#,##0.00",Inv);break;case 9:value=number.ToString("0%",Inv);break;case 10:value=number.ToString("0.00%",Inv);break;}
            if(horizontal=="")horizontal="right";
        }
        var sz=El(font,"sz");double pt=Math.Max(8,Math.Min(24,Num(sz==null?null:sz.Attribute("val"),10)));
        return new[]{value,bg,Color(El(font,"color")),On(font,"b")?"1":"0",On(font,"i")?"1":"0",pt.ToString("0.0",Inv),horizontal,width.ToString(Inv),height.ToString(Inv)};
    }
}
