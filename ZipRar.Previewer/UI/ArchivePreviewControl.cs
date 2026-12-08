using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ZipRar.Previewer.Archive;
using ZipRar.Previewer.COM;

namespace ZipRar.Previewer.UI
{
    public sealed class ArchivePreviewControl : UserControl
    {
        private readonly TreeView _tree = new TreeView();
        private readonly ListView _list = new ListView { View=View.Details, FullRowSelect=true, HideSelection=false, MultiSelect=false };
        private readonly ImageList _icons = new ImageList { ImageSize=new Size(16,16),ColorDepth=ColorDepth.Depth32Bit };
        private readonly Button _prev = new Button {Text="Previous",AutoSize=true};
        private readonly Button _next = new Button {Text="Next",AutoSize=true};
        private readonly Label _pageLabel = new Label {AutoSize=true};
        private List<ArchiveEntryInfo> _entries = new List<ArchiveEntryInfo>();
        private int _page, _pages;

        private readonly Panel _preview = new Panel();
        private readonly Label _status = new Label();
        private readonly Panel _passwordPanel = new Panel();
        private readonly TextBox _passwordInput = new TextBox { UseSystemPasswordChar = true };
        private readonly Button _unlock = new Button { Text = "Unlock" };
        private readonly Button _cancel = new Button { Text = "Cancel" };
        private readonly Button _manual = new Button { Text = "Enter password...", AutoSize = true };
        private ArchiveReader _reader;
        private string _password;
        private ArchiveEntryInfo _pendingEntry;
        private ArchiveEntryInfo _lastEntry;
        private bool _busy;
        private bool _loaded;
        private volatile bool _closing;
        private PreviewCancellation _job;
        private readonly CancellationToken _sessionToken;
        private readonly Func<bool> _sessionStopping;
        private bool Closing { get { return _closing || _sessionStopping(); } }
        private bool _resourcesDisposed;
        private const int TimeoutMs = 23000;

        internal bool IsRecreatingHandle { get { return RecreatingHandle; } }

        public ArchivePreviewControl() : this(CancellationToken.None, () => false) {}

        internal ArchivePreviewControl(CancellationToken sessionToken, Func<bool> sessionStopping)
        {
            _sessionToken = sessionToken; _sessionStopping = sessionStopping;
            Dock = DockStyle.Fill;
            var split = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(700, 400), SplitterDistance = 400, FixedPanel = FixedPanel.Panel1 };
            _tree.Dock = DockStyle.Fill; _tree.HideSelection = false; _tree.AfterSelect += TreeAfterSelect;
            _preview.Dock = DockStyle.Fill;
            _status.Dock = DockStyle.Bottom; _status.Height = 24; _status.TextAlign = ContentAlignment.MiddleLeft;
            _manual.Dock = DockStyle.Top; _manual.Height = 28; _manual.Visible=false;
            _manual.Click += (s, e) => { if (_reader != null && _lastEntry != null && _lastEntry.IsEncrypted) RequestPassword(_lastEntry, "Enter password for selected encrypted file."); };
            _passwordPanel.Dock = DockStyle.Top; _passwordPanel.Height = 34; _passwordPanel.Visible = false;
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 170, WrapContents = false };
            _unlock.Width = 76; _cancel.Width = 76;
            buttons.Controls.Add(_unlock); buttons.Controls.Add(_cancel);
            _passwordInput.Dock = DockStyle.Fill;
            _passwordPanel.Controls.Add(_passwordInput); _passwordPanel.Controls.Add(buttons);
            _unlock.Click += (s, e) => SubmitPassword();
            _cancel.Click += (s, e) => { HidePassword(); _status.Text = "Password entry cancelled."; };
            _passwordInput.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.Handled = true; e.SuppressKeyPress = true; SubmitPassword(); } else if (e.KeyCode == Keys.Escape) { e.Handled = true; e.SuppressKeyPress = true; HidePassword(); } };
            var left = new SplitContainer { Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,Size=new Size(400,400),SplitterDistance=145 };
            _list.Dock=DockStyle.Fill; _list.Columns.Add("Name",200); _list.Columns.Add("Size",90); _list.Columns.Add("Type",75); _list.Columns.Add("Modified",135);
            AddIcons(); _list.SmallImageList=_icons;
            _list.SelectedIndexChanged+=(a,b)=> {if(_busy||!_loaded||Closing)return; HidePassword(); _lastEntry=_list.SelectedItems.Count==1?_list.SelectedItems[0].Tag as ArchiveEntryInfo:null;  _manual.Visible=_lastEntry!=null&&_lastEntry.IsEncrypted&&String.IsNullOrEmpty(_password); _page=0; if(_lastEntry!=null)OpenEntry(_lastEntry);};
            left.Panel1.Controls.Add(_tree); left.Panel2.Controls.Add(_list); split.Panel1.Controls.Add(left); split.Panel2.Controls.Add(_preview);
            var bar=new FlowLayoutPanel {Dock=DockStyle.Top,Height=32,WrapContents=false}; bar.Controls.Add(_prev);bar.Controls.Add(_next);bar.Controls.Add(_pageLabel);split.Panel2.Controls.Add(bar);
            _prev.Enabled=_next.Enabled=false;_prev.Visible=_next.Visible=false;
            _prev.Click+=(a,b)=>{if(_lastEntry!=null&&_page>0){_page--;OpenBuiltIn(_lastEntry,Path.GetExtension(_lastEntry.Name).ToLowerInvariant());}};
            _next.Click+=(a,b)=>{if(_lastEntry!=null&&_page+1<_pages){_page++;OpenBuiltIn(_lastEntry,Path.GetExtension(_lastEntry.Name).ToLowerInvariant());}};
            Controls.Add(split); Controls.Add(_status); Controls.Add(_passwordPanel); Controls.Add(_manual);
        }

        public void LoadArchiveAsync(Func<CancellationToken, byte[]> read)
        {
            if (Closing) return;
            _password = null;
            _status.Text = "Reading Outlook attachment...";
            ShowMessage("Opening archive...", "Reading attachment stream in background (v1.0.1-RC1). ");
            RunWork(token => read(token), bytes => { _reader = new ArchiveReader(bytes); Populate(); },
                error => ShowError("Cannot read Outlook attachment stream", error));
        }

        // Never inspect stack traces or generic words such as crypt/aes.
        // A manual retry remains available for library-specific errors not classified here.
        private static bool IsPasswordError(Exception ex)
        {
            for (var current = ex; current != null; current = current.InnerException)
            {
                if (current is ArchiveWorkerPasswordException) return true;
            }
            return false;
        }

        private void RequestPassword(ArchiveEntryInfo entry, string message)
        {
            if (_busy || Closing) return;
            _pendingEntry = entry;
            _passwordInput.Clear();
            _passwordPanel.Visible = true;
            _status.Text = message;
            _passwordInput.Focus();
        }

        private void HidePassword()
        {
            _passwordPanel.Visible = false;
            _passwordInput.Clear();
            _pendingEntry = null;
        }

        private void SubmitPassword()
        {
            if (_busy || Closing || !_passwordPanel.Visible) return;
            if (String.IsNullOrEmpty(_passwordInput.Text)) { _status.Text = "Enter a non-empty password, or click Cancel."; return; }
            var entry = _pendingEntry;
            _password = _passwordInput.Text; _manual.Visible=false;
            HidePassword();
            if (entry == null) Populate(); else OpenEntry(entry);
        }

        // The control lives on a dedicated STA with its own Application.Run loop.
        // Completion and timeout notifications are posted; no polling or blocking Invoke.
        private void PostResult(Action action)
        {
            if (Closing) return;
            try
            {
                BeginInvoke(new Action(() =>
                {
                    if (Closing) return;
                    try { action(); }
                    catch (Exception ex) { TraceLog.Write("UI: callback failed " + ex); ShowError("Preview UI error", ex); }
                }));
            }
            catch (InvalidOperationException ex) { TraceLog.Write("UI: callback not posted " + ex.Message); }
        }

        private void RunWork<T>(Func<CancellationToken, T> work, Action<T> success, Action<Exception> failure)
        {
            if (_busy || Closing) return;
            _busy = true; _tree.Enabled = false; _list.Enabled=false;  _prev.Enabled=_next.Enabled=false; _manual.Enabled = false;
            var job = new PreviewCancellation(_sessionToken); _job = job;
            var token = job.Token;
            bool expired = false; // UI thread only
            var task = Task.Run(() => { token.ThrowIfCancellationRequested(); return work(token); });
            var timer = new System.Threading.Timer(_ => PostResult(() =>
            {
                if (_job != job || task.IsCompleted || Closing) return;
                expired = true; job.Cancel();
                TraceLog.Write("Worker: 23s timeout; cancellation requested");
                _status.Text = "Preview timed out. Select another attachment or email.";
                ShowMessage("Preview timed out", "Cancellation may not interrupt a blocked COM/library call.");
            }), null, TimeoutMs, System.Threading.Timeout.Infinite);
            task.ContinueWith(t =>
            {
                timer.Dispose();
                Exception error = t.IsFaulted ? t.Exception.GetBaseException() : null;
                job.Finish(); // always release, even when the UI callback is dropped
                TraceLog.Write("Worker: completed; status=" + t.Status);
                PostResult(() =>
                {
                    if (_job != job || Closing) return;
                    TraceLog.Write("UI: worker callback; apartment=" + Thread.CurrentThread.GetApartmentState());
                    _job = null;
                    _busy = false; _tree.Enabled = true; _list.Enabled=true; _manual.Enabled = _reader != null;
                    if (expired || t.IsCanceled) return;
                    if (error != null) failure(error); else success(t.Result);
                });
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        private void Populate()
        {
            var reader = _reader; var password = _password;
            _status.Text = "Reading archive...";
            RunWork(token => { TraceLog.Write("Archive: list start"); var entries = reader.ListEntries(password, token); TraceLog.Write("Archive: list complete; entries=" + entries.Count); return entries; }, entries =>
            {
                TraceLog.Write("UI: tree start");
                _entries=entries; _loaded=false; _tree.BeginUpdate();
                try {
                    _tree.Nodes.Clear();var root=new TreeNode("Archive contents") {Tag=""};_tree.Nodes.Add(root);
                    var nodes=new Dictionary<string,TreeNode>(StringComparer.Ordinal);
                    foreach(var entry in entries) {
                        var parts=(entry.Key??"").Replace('\\','/').Split(new[]{'/'},StringSplitOptions.RemoveEmptyEntries);
                        if(parts.Length>32)throw new InvalidDataException("Archive path depth exceeds limit.");
                        TreeNode parent=root;string path="";
                        for(int i=0;i<parts.Length-(entry.IsDirectory?0:1);i++) {
                            path+=parts[i]+"/";TreeNode node;
                            if(!nodes.TryGetValue(path,out node)){if(nodes.Count>=3000)throw new InvalidDataException("Too many folders.");node=new TreeNode(parts[i]){Tag=path};parent.Nodes.Add(node);nodes.Add(path,node);}parent=node;
                        }
                    }
                    root.Expand();_tree.SelectedNode=root;
                }finally{_tree.EndUpdate();}
                _loaded=true;_lastEntry=null; FillList("");
                _manual.Visible=false;
                _status.Text=entries.Count+" entries | Read-only | v1.0.1-RC1";
                TraceLog.Write("UI: tree complete");
                ShowMessage("Archive opened", "Select a supported file to preview it.");
            }, error => HandleFailure(null, error));
        }

        private void AddIcons() {
            foreach(var key in new[]{"file","pdf","xlsx","docx","image","text","locked"}) {
                var color=key=="pdf"?Color.Firebrick:key=="xlsx"?Color.SeaGreen:key=="docx"?Color.RoyalBlue:key=="image"?Color.DarkOrange:key=="locked"?Color.DarkGoldenrod:Color.Gray;
                using(var b=new Bitmap(16,16)) using(var g=Graphics.FromImage(b)) using(var br=new SolidBrush(color)) using(var f=new Font("Segoe UI",7,FontStyle.Bold)) {
                    g.FillRectangle(br,1,1,14,14);g.DrawString(key=="locked"?"L":key.Substring(0,1).ToUpperInvariant(),f,Brushes.White,2,1);_icons.Images.Add(key,b); var handle=_icons.Handle;
                }
            }
        }
        private void FillList(string prefix) {
            _lastEntry=null;_manual.Visible=false;_list.BeginUpdate();try {
                _list.Items.Clear();foreach(var e in _entries.Where(x=>!x.IsDirectory&&(x.Key??"").Replace('\\','/').StartsWith(prefix,StringComparison.Ordinal))) {
                    string name=(e.Key??"").Replace('\\','/').Substring(prefix.Length),ext=Path.GetExtension(name).ToLowerInvariant();
                    string icon=e.IsEncrypted?"locked":ext==".pdf"?"pdf":(ext==".xlsx"||ext==".xls")?"xlsx":(ext==".docx"||ext==".doc")?"docx":IsImage(ext)?"image":IsText(ext)?"text":"file";
                    var row=new ListViewItem(name,icon){Tag=e}; row.SubItems.Add(e.Size.ToString("N0")+" B");row.SubItems.Add(ext.TrimStart('.').ToUpperInvariant());row.SubItems.Add(e.Modified.HasValue?e.Modified.Value.ToString("yyyy-MM-dd HH:mm"):"-");_list.Items.Add(row);
                }
            }finally{_list.EndUpdate();}
            ResetPage();ShowMessage("Archive contents","Select a file. Locked entries require a password.");
        }
        private void TreeAfterSelect(object sender, TreeViewEventArgs e) { if(_busy||!_loaded||Closing)return;HidePassword();FillList(e.Node.Tag as string??""); }
        private void ResetPage(){_pages=0;_prev.Enabled=_next.Enabled=false;_prev.Visible=_next.Visible=false;_pageLabel.Text="";}
        private void OpenEntry(ArchiveEntryInfo info) {
            if (Closing) return;
            ResetPage(); string ext=Path.GetExtension(info.Name).ToLowerInvariant();
            TraceLog.Write("Preview: request ext=" + ext + "; page=" + _page);
            if(!IsText(ext)&&!IsImage(ext)&&ext!=".pdf"&&ext!=".docx"&&ext!=".doc"&&ext!=".xlsx"&&ext!=".xls"&&ext!=".dwg"){
                TraceLog.Write("Preview: unsupported ext="+ext);ShowMessage("Preview not available","This format is not supported in the isolated build. External preview handlers are never invoked.");return;}
            if(info.IsEncrypted&&String.IsNullOrEmpty(_password)){RequestPassword(info,"This file is encrypted. Enter its password.");return;}
            OpenBuiltIn(info,ext);
        }
        private void OpenBuiltIn(ArchiveEntryInfo info,string ext){
            if (Closing || _busy) return;
            var reader=_reader;var password=_password;int page=_page;_status.Text="Reading "+info.Name;ShowMessage("Loading preview...",info.Name);
            RunWork(token=>reader.Preview(info.Key,password,page,token),result=>{
                if(ext==".pdf"||(ext==".doc"&&result.Image)){
                    var pdf=new ContinuousPdfView(result,(p,t)=>reader.Preview(info.Key,password,p,t),_sessionToken,()=>Closing);
                    pdf.PageChanged+=(p,total)=>{_pageLabel.Text=(p+1)+" / "+total;};
                    SetPreview(pdf);_pageLabel.Text="1 / "+result.Pages;
                }
                else if(result.Image){using(var ms=new MemoryStream(result.Data,false))using(var source=Image.FromStream(ms,false,true)){if((long)source.Width*source.Height>2560000)throw new InvalidDataException("Unexpected rendered image size.");SetPreview(new PictureBox{SizeMode=PictureBoxSizeMode.Zoom,Image=new Bitmap(source)});}}
                else {
                    string text=Encoding.UTF8.GetString(result.Data);
                    if(ext==".xlsx"||ext==".xls") SetPreview(CreateWorksheet(text));
                    else if(ext==".dwg") ShowMessage("DWG thumbnail unavailable",text);
                    else if(ext==".doc") {
                        if(String.IsNullOrWhiteSpace(text)) ShowMessage("No body text found", "This DOC may contain only images or unsupported content.");
                        else SetPreview(new TextBox { Multiline=true, ReadOnly=true, WordWrap=true, ScrollBars=ScrollBars.Vertical, Text=text, BackColor=SystemColors.Window });
                    }
                    else if(ext==".docx") {
                        if(String.IsNullOrWhiteSpace(text)) ShowMessage("No body text found", "This DOCX may contain only images, drawings or unsupported content. Full layout is not supported by the isolated renderer.");
                        else {
                            var font = new Font("Segoe UI",10);
                            var box = new RichTextBox();
                            box.Disposed += (s,e) => font.Dispose();
                            try { box.ReadOnly=true; box.WordWrap=true; box.DetectUrls=false; box.ScrollBars=RichTextBoxScrollBars.Vertical; box.Text=text; box.BackColor=SystemColors.Window; box.Font=font; SetPreview(box); }
                            catch { box.Dispose(); throw; }
                        }
                    } else SetPreview(new TextBox{Multiline=true,ReadOnly=true,WordWrap=false,ScrollBars=ScrollBars.Both,Text=text});
                }
                TraceLog.Write("Preview: displayed ext="+ext+"; page="+page+"; bytes="+result.Data.Length);
                _pages=result.Pages;_prev.Visible=_next.Visible=(ext==".xlsx"||ext==".xls")&&_pages>1;_prev.Enabled=page>0;_next.Enabled=page+1<_pages;_pageLabel.Text=(ext==".pdf"||(ext==".doc"&&result.Image)||_pages>1)?(page+1)+" / "+_pages:"";_status.Text=info.Name+(ext==".doc"?(result.Image?" | Approximate Word layout - read-only":" | Body text fallback - original layout not rendered"):" | Read-only");
            },error=>{TraceLog.Write("Preview: failed ext="+ext+"; type="+error.GetType().FullName);HandleFailure(info,error);});
        }
        // Convert the existing, bounded Worker TSV response to a read-only worksheet.
        // No Office automation, formula execution, macros or new dependencies.
        private sealed class SheetCell { internal int Row, Column; internal string Value; internal string[] Style; }
        private static bool CellAddress(string address,out int row,out int column) {
            row=0;column=0;int i=0;
            while(i<address.Length && address[i]>='A' && address[i]<='Z') {
                column=column*26+(address[i]-'A'+1);i++;
                if(column>16384)return false;
            }
            return i>0 && i<address.Length && Int32.TryParse(address.Substring(i),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out row) && row>=1 && row<=1048576;
        }
        private static string ColumnName(int n) {
            string value="";while(n>0){n--;value=(char)('A'+n%26)+value;n/=26;}return value;
        }
        private static bool TryRgb(string s,out Color color){int rgb;color=Color.Empty;if(s.Length!=6||!Int32.TryParse(s,System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture,out rgb))return false;color=Color.FromArgb((rgb>>16)&255,(rgb>>8)&255,rgb&255);return true;}
        private static Control CreateWorksheet(string text) {
            const int MaxRows=200, MaxCols=60;
            var cells=new List<SheetCell>();string heading="Worksheet (cached values)";bool header=false,limited=false;
            using(var reader=new StringReader(text)) {
                string line;
                while((line=reader.ReadLine())!=null) {
                    if(!header){if(line=="Cell\tValue")header=true;else if(line.StartsWith("Sheet: ",StringComparison.Ordinal))heading=line;continue;}
                    if(line=="[Preview limited]"){limited=true;continue;}
                    int tab=line.IndexOf('\t');int r,c;
                    if(tab<1||!CellAddress(line.Substring(0,tab),out r,out c))continue;
                    var values=line.Substring(tab+1).Split('\t');
                    cells.Add(new SheetCell{Row=r,Column=c,Value=values[0],Style=values});
                    if(cells.Count>=5000){limited=true;break;}
                }
            }
            var panel=new Panel();
            if(cells.Count==0){panel.Controls.Add(new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Text="No cached cells to display in this worksheet."});return panel;}
            int firstRow=cells.Min(c=>c.Row),firstCol=cells.Min(c=>c.Column);
            int lastRow=Math.Min(cells.Max(c=>c.Row),firstRow+MaxRows-1),lastCol=Math.Min(cells.Max(c=>c.Column),firstCol+MaxCols-1);
            limited=limited||cells.Any(c=>c.Row>lastRow||c.Column>lastCol);
            var grid=new DataGridView{Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToOrderColumns=false,AllowUserToResizeRows=true,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None,RowHeadersWidth=70,BackgroundColor=SystemColors.Window,ClipboardCopyMode=DataGridViewClipboardCopyMode.EnableWithoutHeaderText,SelectionMode=DataGridViewSelectionMode.CellSelect,MultiSelect=true};
            panel.Controls.Add(grid);
            try {
            for(int c=firstCol;c<=lastCol;c++){
                string name=ColumnName(c);grid.Columns.Add(new DataGridViewTextBoxColumn{Name=name,HeaderText=name,Width=120,SortMode=DataGridViewColumnSortMode.NotSortable});
            }
            grid.Rows.Add(lastRow-firstRow+1);
            for(int r=firstRow;r<=lastRow;r++)grid.Rows[r-firstRow].HeaderCell.Value=r.ToString();
            var fontCache=new Dictionary<string,Font>();
            grid.Disposed+=(sender,args)=>{foreach(var font in fontCache.Values)font.Dispose();};
            foreach(var cell in cells)if(cell.Row<=lastRow&&cell.Column<=lastCol){
                var target=grid.Rows[cell.Row-firstRow].Cells[cell.Column-firstCol];target.Value=cell.Value;
                var a=cell.Style;if(a.Length!=9)continue;
                Color color;if(TryRgb(a[1],out color))target.Style.BackColor=color;if(TryRgb(a[2],out color))target.Style.ForeColor=color;
                float size;if(!Single.TryParse(a[5],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out size)||Single.IsNaN(size)||size<8||size>24)size=10;
                var flags=(a[3]=="1"?FontStyle.Bold:FontStyle.Regular)|(a[4]=="1"?FontStyle.Italic:FontStyle.Regular);
                string key=size.ToString(System.Globalization.CultureInfo.InvariantCulture)+"/"+flags;Font f;
                if(!fontCache.TryGetValue(key,out f)){f=new Font("Segoe UI",size,flags);fontCache.Add(key,f);}target.Style.Font=f;
                if(a[6]=="right")target.Style.Alignment=DataGridViewContentAlignment.MiddleRight;else if(a[6]=="center")target.Style.Alignment=DataGridViewContentAlignment.MiddleCenter;else if(a[6]=="left")target.Style.Alignment=DataGridViewContentAlignment.MiddleLeft;
                int width,height;if(Int32.TryParse(a[7],out width)&&width>=24&&width<=500)grid.Columns[cell.Column-firstCol].Width=width;
                if(Int32.TryParse(a[8],out height)&&height>=18&&height<=180)grid.Rows[cell.Row-firstRow].Height=height;
            }
            var label=new Label{Dock=DockStyle.Top,Height=44,Padding=new Padding(4),Text=heading+"\r\n"+ColumnName(firstCol)+firstRow+" : "+ColumnName(lastCol)+lastRow+(limited?" | Preview limited":"")};
            panel.Controls.Add(label);return panel;
            } catch { panel.Dispose(); throw; }
        }

        private void HandleFailure(ArchiveEntryInfo entry, Exception error)
        {
            TraceLog.Write("Archive: failure " + error);
            ShowError("Cannot read archive / entry", error);
            if (IsPasswordError(error))
            {
                _password = null;
                RequestPassword(entry, "Password required or incorrect. Enter it, or cancel.");
            }
        }

        private static bool IsText(string ext) { return Array.IndexOf(new[] { ".txt", ".csv", ".log", ".xml", ".json", ".ini", ".md" }, ext) >= 0; }
        private static bool IsImage(string ext) { return Array.IndexOf(new[] { ".png", ".jpg", ".jpeg", ".bmp" }, ext) >= 0; }
        private void ClearPreview()
        {
            while (_preview.Controls.Count > 0)
            {
                var child = _preview.Controls[0]; _preview.Controls.RemoveAt(0);
                try { DisposePreview(child); }
                catch (Exception ex) { TraceLog.Write("UI: child dispose failed " + ex.GetType().Name); }
            }
        }
        private void SetPreview(Control control) {
            if (Closing) { DisposePreview(control); return; }
            try { ClearPreview(); control.Dock = DockStyle.Fill; _preview.Controls.Add(control); }
            catch { DisposePreview(control); throw; }
        }
        private static void DisposePreview(Control control) {
            var picture = control as PictureBox;
            if (picture != null && picture.Image != null) { var image=picture.Image; picture.Image=null; image.Dispose(); }
            control.Dispose();
        }
        private void ShowMessage(string title, string message) { SetPreview(new Label { TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(12), Text = title + "\r\n\r\n" + message }); }
        private void ShowError(string title, Exception error)
        {
            _status.Text = "Error: " + error.GetType().Name;
            SetPreview(new TextBox { Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both, Text = title + "\r\n\r\n" + error.ToString() });
        }
        protected override void Dispose(bool disposing)
        {
            try {
            if (disposing && !_resourcesDisposed)
            {
                _resourcesDisposed = true; _closing = true;
                if (_job != null) { _job.Cancel(); _job = null; }
                _password = null; _reader = null; _pendingEntry = null; _lastEntry = null;
                _entries.Clear();
                try { if (!_passwordInput.IsDisposed) _passwordInput.Clear(); }
                catch (Exception ex) { TraceLog.Write("UI: password cleanup failed " + ex.GetType().Name); }
                try { ClearPreview(); }
                catch (Exception ex) { TraceLog.Write("UI: preview cleanup failed " + ex.GetType().Name); }
                try { if (!_list.IsDisposed) _list.SmallImageList = null; }
                finally { _icons.Dispose(); }
            }
            } finally { base.Dispose(disposing); }
        }
    }
}
