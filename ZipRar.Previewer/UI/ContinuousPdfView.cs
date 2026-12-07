using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ZipRar.Previewer.Archive;
using ZipRar.Previewer.COM;

namespace ZipRar.Previewer.UI {
    // A virtual, bounded continuous-page viewer. Only pages near the viewport are rendered.
    internal sealed class ContinuousPdfView : UserControl {
        private sealed class Canvas : Control {
            internal Canvas(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);TabStop=true;}
        }
        private readonly Canvas _canvas = new Canvas();
        private readonly VScrollBar _scroll = new VScrollBar {Dock=DockStyle.Right, SmallChange=80};
        private readonly Dictionary<int,Bitmap> _cache = new Dictionary<int,Bitmap>();
        private readonly HashSet<int> _failed = new HashSet<int>();
        private readonly Func<int,CancellationToken,ArchiveReader.Rendered> _render;
        private readonly CancellationToken _sessionToken;
        private readonly Func<bool> _sessionStopping;
        private PreviewCancellation _active;
        private bool Closed { get { return _closed || _sessionStopping(); } }
        private readonly int _total, _shown;
        private readonly double _ratio;
        private int _slot=600, _width=200;
        private bool _rendering; private volatile bool _closed;
        private const int Gap=16, MaxPages=2000, MaxCached=6;
        internal event Action<int,int> PageChanged;
        internal ContinuousPdfView(ArchiveReader.Rendered first, Func<int,CancellationToken,ArchiveReader.Rendered> render,CancellationToken sessionToken,Func<bool> sessionStopping){
            _sessionToken=sessionToken;_sessionStopping=sessionStopping;
            if(first.Pages<1||!first.Image) throw new InvalidDataException("Invalid PDF response.");
            _total=first.Pages; _shown=Math.Min(_total,MaxPages);_render=render;
            var bitmap=Decode(first);_cache.Add(0,bitmap);_ratio=Math.Max(.2,Math.Min(5.0,(double)bitmap.Height/bitmap.Width));
            _canvas.Dock=DockStyle.Fill;_canvas.BackColor=Color.FromArgb(221,224,228);
            Controls.Add(_canvas);Controls.Add(_scroll);
            _canvas.Paint+=(s,e)=>PaintPages(e.Graphics);
            _canvas.Resize+=(s,e)=>LayoutPages();
            _scroll.ValueChanged+=(s,e)=>RefreshPages();
            _canvas.MouseWheel+=(s,e)=>Wheel(e.Delta);
            _canvas.MouseDown+=(s,e)=>{if(!Closed)_canvas.Focus();};
            _canvas.PreviewKeyDown+=(s,e)=>{if(e.KeyCode==Keys.Up||e.KeyCode==Keys.Down||e.KeyCode==Keys.PageUp||e.KeyCode==Keys.PageDown)e.IsInputKey=true;};
            _canvas.KeyDown+=(s,e)=>{int amount=e.KeyCode==Keys.PageDown?_scroll.LargeChange:e.KeyCode==Keys.PageUp?-_scroll.LargeChange:e.KeyCode==Keys.Down?80:e.KeyCode==Keys.Up?-80:0;if(amount!=0){Move(amount);e.Handled=true;}};
            LayoutPages();
        }
        private static Bitmap Decode(ArchiveReader.Rendered result){
            using(var ms=new MemoryStream(result.Data,false)) using(var image=Image.FromStream(ms,false,true)){
                if((long)image.Width*image.Height>2560000)throw new InvalidDataException("Unexpected PDF bitmap size.");return new Bitmap(image);
            }
        }
        private int MaxOffset {get{return Math.Max(0,_scroll.Maximum-_scroll.LargeChange+1);}}
        private void Move(int amount){if(Closed)return;_scroll.Value=Math.Max(0,Math.Min(MaxOffset,_scroll.Value+amount));}
        private void Wheel(int delta){if(delta!=0)Move(-delta);}
        private void LayoutPages(){
            if(Closed)return;double pos=(double)_scroll.Value/Math.Max(1,_slot);
            _width=Math.Max(40,_canvas.ClientSize.Width-2*Gap);
            _slot=Math.Max(60,Math.Min(8000,(int)(_width*_ratio)))+Gap;
            _scroll.Maximum=Math.Max(0,_shown*_slot+Gap-1);_scroll.LargeChange=Math.Max(1,_canvas.ClientSize.Height);
            _scroll.Value=Math.Min(MaxOffset,(int)(pos*_slot));_scroll.Enabled=MaxOffset>0;RefreshPages();
        }
        private int First {get{return Math.Min(_shown-1,Math.Max(0,_scroll.Value/_slot));}}
        private int Last {get{return Math.Min(_shown-1,Math.Max(First,(_scroll.Value+_canvas.ClientSize.Height)/_slot));}}
        private void RefreshPages(){if(Closed)return;_canvas.Invalidate();var changed=PageChanged;if(changed!=null)changed(First,_total);Trim();Schedule();}
        private void Trim(){
            foreach(var i in _cache.Keys.OrderByDescending(i=>Math.Abs(i-First)).ToArray()){
                if(_cache.Count<=MaxCached)break;_cache[i].Dispose();_cache.Remove(i);
            }
        }
        private void PaintPages(Graphics g){
            if(Closed)return;
            for(int i=First;i<=Last;i++){
                int y=Gap+i*_slot-_scroll.Value;var bounds=new Rectangle(Gap,y,_width,_slot-Gap);
                g.FillRectangle(Brushes.White,bounds);Bitmap bmp;
                if(_cache.TryGetValue(i,out bmp)){
                    double scale=Math.Min((double)bounds.Width/bmp.Width,(double)bounds.Height/bmp.Height);
                    int w=Math.Max(1,(int)(bmp.Width*scale)),h=Math.Max(1,(int)(bmp.Height*scale));
                    g.DrawImage(bmp,bounds.X+(bounds.Width-w)/2,bounds.Y+(bounds.Height-h)/2,w,h);
                }else TextRenderer.DrawText(g,_failed.Contains(i)?"Page "+(i+1)+" could not be rendered.":"Loading page "+(i+1)+"...",Font,bounds,Color.DimGray,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                if(i==_shown-1&&_shown<_total)TextRenderer.DrawText(g,"Preview limited to first "+MaxPages+" pages",Font,new Rectangle(Gap,y+_slot-Gap-24,_width,24),Color.Firebrick,TextFormatFlags.HorizontalCenter);
            }
        }
        private void Schedule(){
            if(Closed||_rendering||!IsHandleCreated||_canvas.ClientSize.Height<=0)return;
            int page=-1;for(int i=First;i<=Math.Min(Math.Min(_shown-1,Last+1),First+MaxCached-1);i++)if(!_cache.ContainsKey(i)&&!_failed.Contains(i)){page=i;break;}
            if(page<0)return;_rendering=true;var job=new PreviewCancellation(_sessionToken);_active=job;var token=job.Token;
            Task.Run(()=>{token.ThrowIfCancellationRequested();return _render(page,token);}).ContinueWith(task=>{
                var error=task.IsFaulted?task.Exception.GetBaseException():null;
                job.Finish();
                try{if(Closed||IsDisposed)return;BeginInvoke(new Action(()=>{
                    if(Closed||_active!=job)return;_active=null;_rendering=false;
                    try{if(error!=null||task.IsCanceled){_failed.Add(page);if(error!=null)TraceLog.Write("PDF: page failed "+page+"; "+error.Message);}
                        else if(Math.Abs(page-First)<MaxCached+2){var bmp=Decode(task.Result);Bitmap old;if(_cache.TryGetValue(page,out old))old.Dispose();_cache[page]=bmp;TraceLog.Write("PDF: rendered page="+(page+1));}
                    }catch(Exception ex){_failed.Add(page);TraceLog.Write("PDF: decode failed "+ex.Message);}
                    Trim();_canvas.Invalidate();Schedule();
                }));}catch(InvalidOperationException){}
            },CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);RefreshPages();}
        protected override void Dispose(bool disposing){if(disposing&&!_closed){_closed=true;if(_active!=null){_active.Cancel();_active=null;}PageChanged=null;foreach(var image in _cache.Values)image.Dispose();_cache.Clear();}base.Dispose(disposing);}
    }
}
