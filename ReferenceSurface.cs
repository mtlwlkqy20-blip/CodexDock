using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexAccountDock
{
    // The reference is a 1024 x 1536 artboard. Paint and hit testing share its coordinates.
    internal sealed class ReferenceSurface : Control
    {
        private readonly AccountPopup owner;
        private readonly AccountStore store;
        private readonly List<Hit> hits=new List<Hit>();
        private readonly List<Tuple<RectangleF,string>> resetTips=new List<Tuple<RectangleF,string>>();
        private readonly ToolTip resetTip=new ToolTip {InitialDelay=300,AutoPopDelay=15000};
        private readonly Timer resetClock=new Timer {Interval=60000};
        private string lastResetTip="";
        private Bitmap background;
        private string backgroundKey;
        private int pageIndex;
        private int quotaSort;
        private string locatedId="";
        private readonly Timer locationHighlight=new Timer {Interval=3500};
        internal static List<AccountMeta> OrderAccounts(List<AccountMeta> list,int mode)
        {
            if(mode==0)return list;
            return list.OrderByDescending(a=>mode==1?Palette.MainRemaining(a):Palette.HasSecondary(a)?a.SecondaryRemaining:-1).ToList();
        }
        private List<AccountMeta> VisibleOrder {get{return OrderAccounts(store.Settings.Accounts,quotaSort);}}
        internal static bool MatchesSearch(AccountMeta a,string query)
        {
            string key=(query??"").Trim();
            return new[]{a.Email,a.Note,a.Plan}.Any(s=>(s??"").IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0);
        }
        private void FindAccount(AccountMeta initial=null)
        {
            if(owner.ReferenceBusy)return;
            using(var dialog=new AccountFinder(store,VisibleOrder,initial)){
                if(dialog.ShowDialog(owner)==DialogResult.OK && dialog.Chosen!=null){
                    int index=VisibleOrder.IndexOf(dialog.Chosen);
                    if(index>=0){
                        locatedId=dialog.Chosen.Id;pageIndex=index/2;
                        locationHighlight.Stop();locationHighlight.Start();
                    }
                }
                RefreshView();
            }
        }
        // Keep real editable controls for IME, keyboard navigation and accessibility.
        // Layout is recalculated in device pixels, never stretched from a screenshot.
        internal sealed class AccountFinder : Form, IPlanBackdropFrame
        {
            readonly AccountStore store;
            readonly List<AccountMeta> list;
            readonly Dictionary<AccountMeta,int> numbers=new Dictionary<AccountMeta,int>();
            readonly string activeId;
            readonly bool editOnOpen;
            readonly ThemeLook look=ThemeVisual.Current;
            readonly ClearSearchButton clear=new ClearSearchButton();
            readonly PairedTextBox search=new PairedTextBox(12,true),note=new PairedTextBox(12,true);
            readonly PairedCue searchCue=new PairedCue(),noteCue=new PairedCue();
            sealed class ClearSearchButton : Button
            {
                internal ClearSearchButton()
                {
                    AccessibleName="清除搜索";Cursor=Cursors.Hand;
                    SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
                }
                protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);Invalidate();}
                protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);Invalidate();}
                protected override void OnPaint(PaintEventArgs e)
                {
                    var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
                    bool hot=Focused||ClientRectangle.Contains(PointToClient(Cursor.Position));
                    float d=Width*.66f,c=Width/2f,s=d*.18f;
                    using(var b=new SolidBrush(Color.FromArgb(hot?95:42,Color.White)))g.FillEllipse(b,c-d/2,c-d/2,d,d);
                    using(var p=new Pen(Color.White,Math.Max(1.4f,d*.08f))){
                        p.StartCap=p.EndCap=LineCap.Round;
                        g.DrawLine(p,c-s,c-s,c+s,c+s);g.DrawLine(p,c+s,c-s,c-s,c+s);
                    }
                }
            }
            // Keep ListBox keyboard navigation and hit testing. The slim rail is
            // drawn separately so the native scrollbar never covers a row.
            sealed class AccountRows : ListBox
            {
                int wheel,lastTop;
                internal AccountRows()
                {
                    // Keep the native list for input and accessibility. Its WM_DRAWITEM
                    // callbacks can target the screen directly, even on a buffered form.
                    SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
                        ControlStyles.OptimizedDoubleBuffer|ControlStyles.Opaque|ControlStyles.ResizeRedraw,true);
                }
                protected override void OnDrawItem(DrawItemEventArgs e)
                {
                    // Selection and focus changes only schedule paint. Complete all
                    // visible rows in the same buffer before presenting the frame.
                    if(e.Index>=0)Invalidate(e.Bounds);
                }
                protected override void OnPaint(PaintEventArgs e)
                {
                    var g=e.Graphics;
                    using(var brush=new SolidBrush(BackColor))g.FillRectangle(brush,e.ClipRectangle);
                    if(Items.Count==0 || ItemHeight<=0)return;
                    int first=TopIndex;
                    for(int i=first;i<Items.Count && i<first+PageSize;i++){
                        var box=new Rectangle(0,(i-first)*ItemHeight,ClientSize.Width,ItemHeight);
                        if(!e.ClipRectangle.IntersectsWith(box))continue;
                        var state=i==SelectedIndex?DrawItemState.Selected:DrawItemState.None;
                        base.OnDrawItem(new DrawItemEventArgs(g,Font,box,i,state,ForeColor,BackColor));
                    }
                }
                protected override void OnSelectedIndexChanged(EventArgs e)
                {
                    base.OnSelectedIndexChanged(e);
                    if(IsHandleCreated && !IsDisposed){CheckTop();Invalidate();}
                }
                void CheckTop()
                {
                    int top=TopIndex;
                    if(top==lastTop)return;
                    lastTop=top;
                    Invalidate();
                    if(Scrolled!=null)Scrolled();
                }
                internal event Action Scrolled;
                protected override CreateParams CreateParams {
                    get{var p=base.CreateParams;p.Style&=~0x00200000;return p;}
                }
                internal int PageSize {get{return Math.Max(1,ClientSize.Height/Math.Max(1,ItemHeight));}}
                internal int LastTop {get{return Math.Max(0,Items.Count-PageSize);}}
                internal void RevealSelection()
                {
                    if(SelectedIndex<0)return;
                    if(SelectedIndex<TopIndex)ScrollTo(SelectedIndex);
                    else if(SelectedIndex>=TopIndex+PageSize)ScrollTo(SelectedIndex-PageSize+1);
                }
                internal void ScrollTo(int index)
                {
                    int next=Math.Max(0,Math.Min(LastTop,index));
                    if(next!=TopIndex)TopIndex=next;
                }
                protected override void WndProc(ref Message m)
                {
                    if(m.Msg==0x020A){
                        wheel+=(short)(m.WParam.ToInt64()>>16);
                        int steps=wheel/120;wheel%=120;
                        if(steps!=0)ScrollTo(TopIndex-steps);
                        m.Result=IntPtr.Zero;return;
                    }
                    base.WndProc(ref m);
                    if((m.Msg==0x0100 || m.Msg==0x0115 || m.Msg==0x0197 || m.Msg==0x0005) && IsHandleCreated)CheckTop();
                }
            }
            sealed class ScrollRail : Control
            {
                readonly AccountRows rows;
                int grip;
                internal ScrollRail(AccountRows list)
                {
                    rows=list;TabStop=false;Cursor=Cursors.Hand;BackColor=list.BackColor;
                    DoubleBuffered=true;rows.Scrolled+=delegate{Invalidate();};
                }
                int Thumb {get{return Math.Min(Height,Math.Max(Width,Height*rows.PageSize/Math.Max(1,rows.Items.Count)));}}
                int Offset {get{return (Height-Thumb)*Math.Max(0,rows.TopIndex)/Math.Max(1,rows.LastTop);}}
                protected override void OnPaint(PaintEventArgs e)
                {
                    if(rows.LastTop==0)return;
                    var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                    float w=Math.Max(3,Width*.3f),x=(Width-w)/2;
                    using(var path=ReferenceGlass.Round(new RectangleF(x,0,w,Height),w/2))
                    using(var brush=new SolidBrush(Color.FromArgb(40,Color.White)))g.FillPath(brush,path);
                    using(var path=ReferenceGlass.Round(new RectangleF(x,Offset,w,Thumb),w/2))
                    using(var brush=new SolidBrush(ThemeVisual.Current.Accent))g.FillPath(brush,path);
                }
                protected override void OnMouseDown(MouseEventArgs e)
                {
                    if(e.Button!=MouseButtons.Left)return;
                    grip=e.Y>=Offset && e.Y<Offset+Thumb?e.Y-Offset:Thumb/2;
                    Capture=true;DragThumb(e.Y);
                }
                protected override void OnMouseMove(MouseEventArgs e){if(Capture)DragThumb(e.Y);}
                protected override void OnMouseUp(MouseEventArgs e){Capture=false;}
                void DragThumb(int y){rows.ScrollTo((int)Math.Round((y-grip)*(double)rows.LastTop/Math.Max(1,Height-Thumb)));}
            }
            readonly AccountRows results=new AccountRows();
            readonly ScrollRail rail;
            void FitResults()
            {
                if(listBox.IsEmpty)return;
                int h=listBox.Height-S(16);
                bool scroll=results.Items.Count>h/results.ItemHeight;
                int gutter=scroll?S(16):0;
                results.SetBounds(listBox.Left+S(9),listBox.Top+S(8),listBox.Width-2*S(9)-gutter,h);
                rail.SetBounds(results.Right,results.Top+S(4),Math.Max(1,gutter),h-2*S(4));
                rail.Visible=scroll;rail.Invalidate();
            }
            readonly PlanGlassButton apply=new PlanGlassButton(),locate=new PlanGlassButton(),close=new PlanGlassButton();
            readonly ToolTip tip=new ToolTip{InitialDelay=300,ReshowDelay=100,AutoPopDelay=15000};
            readonly Color inputColor=ThemeVisual.Blend(ThemeVisual.Current.PanelBottom,Color.Black,.23f);
            Rectangle searchBox,listBox,noteBox;
            Bitmap backdrop;
            float unit=1;
            bool fitting,reloading,returningToNote;
            string feedback="",query="",lastNoteText="";
            int hoverRow=-1;
            AccountMeta editing;
            internal AccountMeta Chosen {get{return results.SelectedItem as AccountMeta;}}
            int S(float v){return (int)Math.Round(v*unit);}

            internal AccountFinder(AccountStore data,List<AccountMeta> order,AccountMeta initial)
            {
                store=data;list=order;activeId=data.ActiveId();editOnOpen=initial!=null;
                for(int i=0;i<order.Count;i++)numbers[order[i]]=i+1;
                Text="搜索与备注";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
                AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
                DoubleBuffered=true;KeyPreview=true;BackColor=ThemeVisual.Current.PanelBottom;
                PrepareEditor(search,searchCue,"搜索邮箱、备注或方案");
                PrepareEditor(note,noteCue,"填写备注，例如工作账号");
                search.MaxLength=256;note.MaxLength=32;
                results.IntegralHeight=false;results.DrawMode=DrawMode.OwnerDrawFixed;
                results.BorderStyle=BorderStyle.None;results.BackColor=ThemeVisual.Blend(look.PanelBottom,Color.Black,.16f);
                results.Cursor=Cursors.Hand;
                results.AccessibleName="匹配的账号";results.DrawItem+=DrawResult;
                rail=new ScrollRail(results);
                results.Scrolled+=delegate{SetHover(-1);if(!string.IsNullOrEmpty(tip.GetToolTip(results)))tip.SetToolTip(results,"");};
                results.MouseMove+=delegate(object sender,MouseEventArgs e){
                    int i=results.IndexFromPoint(e.Location);
                    SetHover(i);
                    var a=i<0?null:results.Items[i] as AccountMeta;
                    string hint=a==null?"":a.Email+(string.IsNullOrWhiteSpace(a.Note)?"":"\r\n"+a.Note);
                    if(tip.GetToolTip(results)!=hint)tip.SetToolTip(results,hint);
                };
                results.MouseLeave+=delegate{SetHover(-1);tip.SetToolTip(results,"");};
                apply.Text="保存备注";locate.Text="定位账号";
                apply.LightPrimary=locate.LightPrimary=locate.Emphasized=true;
                tip.SetToolTip(apply,"保存当前备注  Ctrl + S");
                close.Text="×";close.AccessibleName="关闭";close.CausesValidation=false;
                clear.BackColor=inputColor;clear.Visible=false;clear.TabIndex=6;
                tip.SetToolTip(clear,"清除搜索");tip.SetToolTip(locate,"在主界面找到此账号，保持当前登录状态");
                Controls.AddRange(new Control[]{search,results,note,apply,locate,close,searchCue,noteCue,rail,clear});
                search.TabIndex=0;results.TabIndex=1;note.TabIndex=2;apply.TabIndex=3;locate.TabIndex=4;close.TabIndex=5;
                search.TextChanged+=delegate{
                    clear.Visible=search.TextLength>0;
                    if(search.Text==query)return;
                    // A paste can arrive before the queued focus change after Cancel.
                    // Do not rebuild the results and overwrite the user's draft.
                    if(returningToNote){search.Text=query;return;}
                    query=search.Text;Reload(Chosen);
                };
                clear.Click+=delegate{
                    if(!CanLeave()){note.Focus();return;}
                    search.Clear();search.Focus();
                };
                results.SelectedIndexChanged+=delegate{
                    rail.Invalidate();
                    if(reloading || Chosen==editing)return;
                    if(!CanLeave()){
                        reloading=true;results.SelectedItem=editing;reloading=false;results.RevealSelection();note.Focus();return;
                    }
                    if(Chosen!=editing)LoadNote();
                };
                // The native list may deliver the second press without raising
                // MouseDoubleClick. Only navigate when released over that same row.
                AccountMeta pendingLocate=null;
                results.MouseDown+=delegate(object sender,MouseEventArgs e){
                    pendingLocate=e.Button==MouseButtons.Left && e.Clicks==2 &&
                        results.IndexFromPoint(e.Location)==results.SelectedIndex ? Chosen : null;
                };
                results.MouseUp+=delegate(object sender,MouseEventArgs e){
                    var target=pendingLocate;pendingLocate=null;
                    if(target!=null && target==Chosen && e.Button==MouseButtons.Left &&
                        results.IndexFromPoint(e.Location)==results.SelectedIndex)locate.PerformClick();
                };
                apply.Click+=delegate{SaveNote();};
                locate.Click+=delegate{if(Chosen!=null && CanLeave())DialogResult=DialogResult.OK;};
                close.Click+=delegate{Close();};
                FormClosing+=delegate(object sender,FormClosingEventArgs e){
                    if(DialogResult!=DialogResult.OK && e.CloseReason==CloseReason.UserClosing && !CanLeave())e.Cancel=true;
                };
                search.Enter+=delegate{
                    if(returningToNote)return;
                    if(editing!=null && !CanLeave()){
                        returningToNote=true;
                        BeginInvoke((Action)delegate{
                            try{if(!IsDisposed)note.Focus();}
                            finally{returningToNote=false;}
                        });
                    }
                    else if(editing!=null && note.Text.Trim()!=(editing.Note??""))LoadNote();
                };
                note.Enter+=delegate{results.RevealSelection();};
                note.TextChanged+=delegate{
                    // RichEdit also raises TextChanged when the paired fonts are applied.
                    if(note.Text==lastNoteText)return;
                    lastNoteText=note.Text;feedback="";UpdateActions();Invalidate();
                };
                KeyDown+=delegate(object sender,KeyEventArgs e){
                    if(returningToNote){e.Handled=true;e.SuppressKeyPress=true;return;}
                    if(search.IsComposing || note.IsComposing)return;
                    if(e.KeyCode==Keys.Escape && search.Focused && search.TextLength>0)search.Clear();
                    else if(e.KeyCode==Keys.Escape)Close();
                    else if(e.Control && e.KeyCode==Keys.F){search.Focus();if(!returningToNote)search.SelectAll();}
                    else if((e.KeyCode==Keys.Enter && note.Focused) || (e.Control && e.KeyCode==Keys.S))apply.PerformClick();
                    else if(e.KeyCode==Keys.Enter && (search.Focused || results.Focused))locate.PerformClick();
                    else if(search.Focused && results.Items.Count>0 && (e.KeyCode==Keys.Up || e.KeyCode==Keys.Down))
                        results.SelectedIndex=Math.Max(0,Math.Min(results.Items.Count-1,results.SelectedIndex+(e.KeyCode==Keys.Down?1:-1)));
                    else return;
                    e.Handled=true;e.SuppressKeyPress=true;
                };
                Reload(initial);
            }
            void SetHover(int row)
            {
                if(hoverRow==row)return;
                int old=hoverRow;hoverRow=row;
                if(old>=0 && old<results.Items.Count)results.Invalidate(results.GetItemRectangle(old));
                if(row>=0 && row<results.Items.Count)results.Invalidate(results.GetItemRectangle(row));
            }
            void PrepareEditor(PairedTextBox editor,PairedCue cue,string label)
            {
                editor.BackColor=cue.BackColor=inputColor;editor.ForeColor=Color.White;
                editor.AccessibleName=label;editor.AutoSize=false;editor.ShortcutsEnabled=true;
                cue.Text=label;cue.TabStop=false;cue.Cursor=Cursors.IBeam;
                cue.ForeColor=ThemeVisual.Blend(inputColor,Color.White,.78f);
                cue.MouseDown+=delegate{if(editor.Enabled)editor.Focus();};
                editor.TextChanged+=delegate{UpdateCue(editor,cue);};
                editor.GotFocus+=delegate{Invalidate();};
                editor.LostFocus+=delegate{Invalidate();};
            }
            void UpdateCue(PairedTextBox editor,PairedCue cue)
            {
                cue.Visible=editor.TextLength==0;
                if(cue.Visible)cue.BringToFront();
            }
            void PlaceInput(PairedTextBox editor,PairedCue cue,Rectangle r,int inset)
            {
                editor.SetPixelScale(Math.Max(1,unit*18/12));
                int height=Math.Min(r.Height-S(4),editor.PreferredLineHeight);
                editor.SetBounds(r.Left+S(inset),r.Top+(r.Height-height)/2+S(2),r.Width-S(inset+(editor==search?48:16)),height);
                cue.PixelScale=unit;
                cue.SetBounds(editor.Left+S(4),r.Y+S(4),editor.Width-S(4),r.Height-S(8));
                UpdateCue(editor,cue);
            }
            protected override void OnLoad(EventArgs e)
            {
                base.OnLoad(e);
                Control host=Owner??(Control)this;
                Rectangle area=Screen.FromControl(host).WorkingArea;
                Fit(area,DpiSupport.DpiForWindow(host.Handle),Owner==null?area:Owner.Bounds);
                if(editOnOpen && editing!=null){ActiveControl=note;note.Select(note.TextLength,0);}
                else ActiveControl=search;
            }
            internal void Fit(Rectangle area,int dpi,Rectangle anchor)
            {
                if(fitting || IsDisposed)return;
                fitting=true;SuspendLayout();
                try{
                    int margin=Math.Min(20,Math.Min(area.Width,area.Height)/35);
                    Rectangle space=Rectangle.Inflate(area,-margin,-margin);
                    const int fixedPart=326,row=58;
                    unit=Math.Min(Math.Max(96,dpi)/96f,Math.Min(space.Width/404f,space.Height/(float)(fixedPart+row*2)));
                    unit=Math.Min(unit,3f);
                    // Prefer one more complete row when the font change is small.
                    int rows=4;
                    while(rows>2 && (fixedPart+row*rows)*unit*.85f>space.Height)rows--;
                    unit=Math.Min(unit,space.Height/(float)(fixedPart+row*rows));
                    int width=Math.Min(space.Width,S(556));
                    int rowHeight=(int)Math.Floor(row*unit);
                    int height=S(fixedPart)+rows*rowHeight;
                    int x=Math.Max(space.X,Math.Min(space.Right-width,anchor.X+(anchor.Width-width)/2));
                    int y=Math.Max(space.Y,Math.Min(space.Bottom-height,anchor.Y+(anchor.Height-height)/2));
                    SetBounds(x,y,width,height);
                    using(var path=ReferenceGlass.Round(ClientRectangle,ReferenceGlass.WindowRadius(ClientSize)))Region=new Region(path);
                    int pad=S(22),inner=width-2*pad;
                    searchBox=new Rectangle(pad,S(68),inner,S(46));
                    listBox=new Rectangle(pad,S(130),inner,rows*rowHeight+S(16));
                    noteBox=new Rectangle(pad,height-S(130),inner,S(46));
                    PlaceInput(search,searchCue,searchBox,46);PlaceInput(note,noteCue,noteBox,16);
                    clear.SetBounds(searchBox.Right-S(41),searchBox.Top+(searchBox.Height-S(32))/2,S(32),S(32));
                    results.ItemHeight=rowHeight;
                    FitResults();
                    results.RevealSelection();
                    int half=(inner-S(14))/2;
                    apply.SetBounds(pad,height-S(68),half,S(48));
                    locate.SetBounds(width-pad-half,apply.Top,half,apply.Height);
                    close.SetBounds(width-pad-S(40),S(15),S(40),S(38));
                    foreach(var button in new[]{close,apply,locate}){
                        var old=button.Font;button.ChineseFontFamily=AppTypography.ChineseFamily;
                        button.Font=new Font(AppTypography.ChineseFamily,S(button==close?24:19),FontStyle.Bold,GraphicsUnit.Pixel);
                        old.Dispose();button.Radius=S(16);
                    }
                    if(backdrop!=null){backdrop.Dispose();backdrop=null;}
                }finally{ResumeLayout(false);fitting=false;Invalidate(true);}
            }
            protected override void WndProc(ref Message m)
            {
                if(m.Msg==0x02E0 && Visible && !fitting && m.LParam!=IntPtr.Zero){
                    var proposed=Rectangle.FromLTRB(
                        System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam,0),System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam,4),
                        System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam,8),System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam,12));
                    Fit(Screen.FromRectangle(proposed).WorkingArea,(int)(m.WParam.ToInt64()&65535),proposed);
                    m.Result=IntPtr.Zero;return;
                }
                base.WndProc(ref m);
                if((m.Msg==0x007E || (m.Msg==0x001A && m.WParam.ToInt64()==47)) && Visible && !fitting)
                    BeginInvoke((Action)delegate{if(!IsDisposed && Visible)Fit(Screen.FromControl(this).WorkingArea,DpiSupport.DpiForWindow(Handle),Bounds);});
            }
            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if(e.Button!=MouseButtons.Left)return;
                if(searchBox.Contains(e.Location))search.Focus();
                else if(noteBox.Contains(e.Location))note.Focus();
                else if(e.Y<searchBox.Top)Native.BeginWindowDrag(Handle);
            }
            void DrawResult(object sender,DrawItemEventArgs e)
            {
                if(e.Index<0 || e.Index>=results.Items.Count)return;
                var account=(AccountMeta)results.Items[e.Index];
                bool chosen=(e.State&DrawItemState.Selected)!=0;
                var r=e.Bounds;var g=e.Graphics;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var b=new SolidBrush(results.BackColor))g.FillRectangle(b,r);
                if(chosen || e.Index==hoverRow){
                    var box=Rectangle.Inflate(r,-S(2),-S(3));
                    using(var shape=ReferenceGlass.Round(box,S(13)))
                    using(var ink=new LinearGradientBrush(box,
                        ThemeVisual.Blend(results.BackColor,look.Accent,chosen?.33f:.14f),
                        ThemeVisual.Blend(results.BackColor,look.Accent2,chosen?.12f:.045f),12f))
                    using(var edge=new Pen(Color.FromArgb(195,look.Rim),Math.Max(1,unit))){
                        g.FillPath(ink,shape);
                        if(chosen)g.DrawPath(edge,shape);
                    }
                }else if(e.Index>results.TopIndex && e.Index!=results.SelectedIndex+1){
                    using(var line=new Pen(Color.FromArgb(42,look.Rim),Math.Max(1,unit)))g.DrawLine(line,S(58),r.Top,r.Right-S(14),r.Top);
                }
                int cy=r.Y+r.Height/2;
                var number=new Rectangle(S(13),cy-S(17),S(34),S(34));
                using(var fill=new LinearGradientBrush(number,chosen?look.Accent:ThemeVisual.Blend(results.BackColor,look.Accent,.23f),
                    chosen?ThemeVisual.Blend(look.Accent2,Color.White,.28f):look.PanelBottom,75f))
                using(var rim=new Pen(Color.FromArgb(chosen?225:85,look.Rim),Math.Max(1,unit))){
                    g.FillEllipse(fill,number);g.DrawEllipse(rim,number);
                }
                var dark=ThemeVisual.Blend(look.PanelBottom,Color.Black,.42f);
                AppTypography.Draw(g,numbers[account].ToString("00"),(numbers[account]<100?17:14)*unit,FontStyle.Bold,
                    number,chosen?dark:look.Rim,StringAlignment.Center,true);
                string plan=string.IsNullOrWhiteSpace(account.Plan)?"未知":account.Plan.ToUpperInvariant();
                int badgeWidth=S(Math.Min(105,Math.Max(64,plan.Length*10+16)));
                var badge=new Rectangle(r.Right-badgeWidth-S(14),cy-S(13),badgeWidth,S(26));
                using(var path=ReferenceGlass.Round(badge,S(9)))
                using(var fill=new SolidBrush(Color.FromArgb(chosen?230:24,look.Rim)))g.FillPath(fill,path);
                AppTypography.Draw(g,plan,15*unit,FontStyle.Bold,Rectangle.Inflate(badge,-S(4),0),chosen?dark:look.Rim,StringAlignment.Center,true);
                bool current=!string.IsNullOrEmpty(activeId) && account.Id==activeId;
                bool hasNote=!string.IsNullOrWhiteSpace(account.Note);
                int left=S(59),textWidth=badge.Left-left-S(10);
                var title=new Rectangle(left,cy-S(current||hasNote?22:12),textWidth,S(24));
                DrawAddress(g,account.Email,18,title,Color.White);
                if(current || hasNote){
                    string detail=current?(hasNote?"当前账号  ·  "+account.Note:"当前账号"):account.Note;
                    DrawText(g,detail,15,new Rectangle(left,cy+S(2),textWidth,S(21)),ThemeVisual.Blend(look.Accent2,Color.White,.5f),false);
                }
            }
            void DrawAddress(Graphics g,string address,int size,Rectangle box,Color ink)
            {
                AppTypography.Draw(g,address,size*unit,FontStyle.Bold,box,ink,StringAlignment.Near,true,AppTypography.ChineseFamily,true);
            }
            void DrawText(Graphics g,string text,float size,Rectangle box,Color ink,bool right)
            {
                AppTypography.Draw(g,text,size*unit,FontStyle.Bold,box,ink,right?StringAlignment.Far:StringAlignment.Near,true);
            }
            void Field(Graphics g,Rectangle rect,Color color,bool focus)
            {
                using(var shape=ReferenceGlass.Round(rect,S(16)))
                using(var fill=new SolidBrush(color))
                using(var rim=new Pen(Color.FromArgb(focus?245:128,look.Rim),Math.Max(1,(focus?1.6f:1f)*unit))){
                    if(focus)using(var glow=new Pen(Color.FromArgb(54,look.Accent),S(6)))g.DrawPath(glow,shape);
                    g.FillPath(fill,shape);g.DrawPath(rim,shape);
                }
            }
            public void PaintBackdropFrame(Graphics g,Point origin)
            {
                if(backdrop==null || backdrop.Size!=ClientSize){
                    if(backdrop!=null)backdrop.Dispose();
                    backdrop=new Bitmap(Width,Height);
                    using(var bg=Graphics.FromImage(backdrop)){
                        GlassBackdrop.DrawReferenceBackground(bg,ClientRectangle,false);
                        using(var wash=new LinearGradientBrush(ClientRectangle,
                            Color.FromArgb(130,look.PanelTop),Color.FromArgb(225,look.PanelBottom),90f))bg.FillRectangle(wash,ClientRectangle);
                        using(var shade=new LinearGradientBrush(ClientRectangle,
                            Color.FromArgb(148,look.PanelBottom),Color.FromArgb(0,look.PanelBottom),8f))bg.FillRectangle(shade,ClientRectangle);
                        ReferenceGlass.DrawWindowRim(bg,ClientSize);
                    }
                }
                g.DrawImageUnscaled(backdrop,-origin.X,-origin.Y);
            }
            protected override void OnPaintBackground(PaintEventArgs e){PaintBackdropFrame(e.Graphics,Point.Empty);}
            protected override void OnPaint(PaintEventArgs e)
            {
                if(fitting || searchBox.IsEmpty)return;
                var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
                int pad=searchBox.X,inner=searchBox.Width;
                DrawText(g,Text,26,new Rectangle(pad,S(10),S(148),S(48)),Color.White,false);
                using(var p=new Pen(Color.FromArgb(110,look.Rim),Math.Max(unit,1)))g.DrawLine(p,pad+S(150),S(25),pad+S(150),S(44));
                string total=string.IsNullOrWhiteSpace(query)?"共 "+list.Count+" 个账号":"匹配 "+results.Items.Count+" / "+list.Count;
                DrawText(g,total,16,new Rectangle(pad+S(167),S(11),inner-S(213),S(48)),look.Rim,false);
                Field(g,searchBox,inputColor,search.Focused);
                Field(g,listBox,results.BackColor,results.Focused);
                Field(g,noteBox,inputColor,note.Focused);
                using(var pen=new Pen(ThemeVisual.Current.Rim,Math.Max(1.5f,2*unit))){
                    var x=searchBox.Left+S(16);var y=searchBox.Top+S(14);
                    g.DrawEllipse(pen,x,y,S(14),S(14));g.DrawLine(pen,x+S(12),y+S(12),x+S(19),y+S(19));
                }
                if(results.Items.Count==0){
                    int cy=listBox.Top+listBox.Height/2;
                    AppTypography.Draw(g,list.Count==0?"还没有账号":"没有匹配的账号",20*unit,FontStyle.Bold,
                        new Rectangle(pad,cy-S(30),inner,S(30)),Color.White,StringAlignment.Center,true);
                    AppTypography.Draw(g,list.Count==0?"请先在主界面添加账号":"试试邮箱、备注或方案，按 Esc 清除搜索",16*unit,FontStyle.Bold,
                        new Rectangle(pad,cy+S(3),inner,S(26)),ThemeVisual.Blend(look.Accent2,Color.White,.5f),StringAlignment.Center,true);
                }
                int top=noteBox.Top-S(40);
                DrawText(g,"账号备注",19,new Rectangle(pad,top,S(88),S(32)),Color.White,false);
                if(editing==null)return;
                string right=feedback.Length>0?feedback:note.TextLength+" / 32";
                int room=S(feedback.Length>5?168:68);
                string target=inner-room<S(248)?"账号 "+numbers[editing].ToString("00"):editing.Email;
                DrawAddress(g,target,16,new Rectangle(pad+S(94),top,inner-S(100)-room,S(32)),look.Rim);
                DrawText(g,right,16,new Rectangle(pad+inner-room,top,room,S(32)),look.Rim,true);
            }
            bool Dirty {get{return editing!=null && note.Text.Trim()!=(editing.Note??"");}}
            void UpdateActions()
            {
                apply.Emphasized=Dirty;
                locate.Emphasized=!apply.Emphasized;
            }
            sealed class NoteDecision : Form,IPlanBackdropFrame
            {
                readonly AccountFinder host;
                readonly string address,preview;
                readonly ToolTip hint=new ToolTip();
                internal NoteDecision(AccountFinder finder)
                {
                    host=finder;
                    address=host.numbers[host.editing].ToString("00")+"    "+host.editing.Email;
                    preview=host.note.Text.Trim();
                    Text=preview.Length==0?"清空这条备注？":"保存这条备注？";
                    AccessibleDescription=address+" "+preview;
                    FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;DoubleBuffered=true;
                    AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterParent;
                    int width=Math.Min(host.Width-host.S(24),host.S(458));
                    ClientSize=new Size(width,host.S(218));BackColor=host.look.PanelBottom;
                    using(var path=ReferenceGlass.Round(ClientRectangle,host.S(20)))Region=new Region(path);
                    hint.SetToolTip(this,address+"\r\n"+preview);
                    int gap=host.S(8),w=(width-2*host.S(16)-2*gap)/3;
                    var choices=new[]{DialogResult.Cancel,DialogResult.No,DialogResult.Yes};
                    var captions=new[]{"继续编辑","不保存",preview.Length==0?"清空备注":"保存备注"};
                    for(int i=0;i<choices.Length;i++){
                        var button=new PlanGlassButton{Text=captions[i],DialogResult=choices[i],
                            ChineseFontFamily=AppTypography.ChineseFamily,Emphasized=i==2,LightPrimary=true,Radius=host.S(15)};
                        var old=button.Font;
                        button.Font=new Font(AppTypography.ChineseFamily,host.S(17),FontStyle.Bold,GraphicsUnit.Pixel);
                        old.Dispose();
                        button.SetBounds(host.S(16)+(w+gap)*i,host.S(153),w,host.S(48));
                        Controls.Add(button);
                        if(i==0)CancelButton=button;
                        if(i==2 && preview.Length>0)AcceptButton=button;
                    }
                }
                public void PaintBackdropFrame(Graphics g,Point origin)
                {
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    using(var fill=new LinearGradientBrush(ClientRectangle,host.look.PanelTop,host.look.PanelBottom,75f))
                        g.FillRectangle(fill,ClientRectangle);
                    ReferenceGlass.DrawWindowRim(g,ClientSize);
                }
                protected override void OnPaintBackground(PaintEventArgs e){PaintBackdropFrame(e.Graphics,Point.Empty);}
                protected override void OnPaint(PaintEventArgs e)
                {
                    var g=e.Graphics;int inset=host.S(24),width=Width-2*inset;
                    host.DrawText(g,Text,23,new Rectangle(inset,host.S(14),width,host.S(36)),Color.White,false);
                    host.DrawAddress(g,address,17,new Rectangle(inset,host.S(51),width,host.S(29)),host.look.Rim);
                    var box=new Rectangle(inset,host.S(88),width,host.S(49));
                    host.Field(g,box,host.inputColor,false);
                    host.DrawText(g,preview.Length==0?"保存后将移除原备注":preview,17,Rectangle.Inflate(box,-host.S(12),0),Color.White,false);
                }
                protected override void Dispose(bool disposing){if(disposing)hint.Dispose();base.Dispose(disposing);}
            }
            bool CanLeave()
            {
                if(!Dirty)return true;
                using(var dialog=new NoteDecision(this)){
                    var choice=dialog.ShowDialog(this);
                    return choice==DialogResult.No || (choice==DialogResult.Yes && SaveNote());
                }
            }
            bool SaveNote()
            {
                var a=editing;if(a==null)return false;
                if(!store.Settings.Accounts.Contains(a) || store.IsPreview){feedback="当前账号不可编辑";Invalidate();return false;}
                string old=a.Note;a.Note=note.Text.Trim();
                try{store.Save();}
                catch{a.Note=old;feedback="未能保存，请重试";Invalidate();return false;}
                UpdateActions();
                results.RevealSelection();
                tip.SetToolTip(results,"");
                if(!MatchesSearch(a,query)){
                    // An edit can remove the only match. Preserve the selection (including
                    // a newly clicked row) instead of jumping to the first result.
                    var focus=Chosen??a;
                    query="";
                    search.Clear();
                    Reload(focus);
                    feedback=focus==a?"已保存 · 已清除筛选":numbers[a].ToString("00")+" 已保存 · 清除筛选";
                }else{
                    results.Invalidate();
                    feedback="已保存";
                }
                Invalidate();return true;
            }
            void LoadNote()
            {
                editing=Chosen;note.Text=editing==null?"":editing.Note??"";
                note.ClearUndo();feedback="";UpdateActions();
                tip.SetToolTip(note,editing==null?"":editing.Email);
                apply.Enabled=locate.Enabled=note.Enabled=editing!=null;
                noteCue.Text=editing==null?"请先选择账号":"填写备注，例如工作账号";
                UpdateCue(note,noteCue);Invalidate();
            }
            void Reload(AccountMeta focus)
            {
                reloading=true;results.BeginUpdate();
                try{
                    hoverRow=-1;tip.SetToolTip(results,"");results.Items.Clear();
                    foreach(var item in list.Where(a=>MatchesSearch(a,search.Text)))results.Items.Add(item);
                    results.Visible=results.Items.Count!=0;
                    FitResults();
                    if(results.Items.Count!=0)results.SelectedIndex=focus!=null && results.Items.Contains(focus)?results.Items.IndexOf(focus):0;
                }finally{results.EndUpdate();reloading=false;}
                results.RevealSelection();LoadNote();
            }
            protected override void Dispose(bool disposing)
            {
                if(disposing){tip.Dispose();if(backdrop!=null){backdrop.Dispose();backdrop=null;}}
                base.Dispose(disposing);
            }
        }

        private readonly Color white=Color.White;
        private static readonly string ChineseFamily=ChooseChineseFamily();
        private string PreviewBodyFamily
        {
            get
            {
                if(!store.IsPreview)return null;
                string argument=Environment.GetCommandLineArgs().FirstOrDefault(t=>t.StartsWith("--font-preview="));
                if(argument==null)return null;
                switch(argument.Substring("--font-preview=".Length))
                {
                    case "kai":return "楷体";
                    case "xingkai":return "华文行楷";
                    case "fangsong":return "仿宋";
                    case "recommended":return "Microsoft YaHei UI";
                    case "times-kai":return "楷体";
                    default:return null;
                }
            }
        }
        private bool RecommendedPreview {get{return store.IsPreview && Environment.GetCommandLineArgs().Contains("--font-preview=recommended");}}
        private bool UseTimesKai {get{return !store.IsPreview || PreviewBodyFamily==null || Environment.GetCommandLineArgs().Contains("--font-preview=times-kai");}}
        private sealed class FontRun {internal string Value;internal bool Chinese;}
        private static List<FontRun> FontRuns(string text)
        {
            var runs=new List<FontRun>();
            foreach(char c in text??"")
            {
                bool cn=(c>=0x3400 && c<=0x9fff)||(c>=0x3000 && c<=0x303f)||(c>=0xff00 && c<=0xffef);
                if(runs.Count==0 || runs[runs.Count-1].Chinese!=cn)runs.Add(new FontRun{Value="",Chinese=cn});
                runs[runs.Count-1].Value+=c;
            }
            return runs;
        }
        private float MixedWidth(Graphics g,string text,float size,bool bold)
        {
            using(Font cn=new Font("楷体",size+2,bold?FontStyle.Bold:FontStyle.Bold,GraphicsUnit.Pixel))
            using(Font latin=new Font("Times New Roman",size+2,bold?FontStyle.Bold:FontStyle.Bold,GraphicsUnit.Pixel))
            using(StringFormat format=(StringFormat)StringFormat.GenericTypographic.Clone())
            {
                format.FormatFlags|=StringFormatFlags.MeasureTrailingSpaces;
                return FontRuns(text).Sum(r=>g.MeasureString(r.Value,r.Chinese?cn:latin,2000,format).Width);
            }
        }
        private void MixedText(Graphics g,string text,float size,RectangleF box,Color color,bool bold,bool center,bool right)
        {
            string visible=text??"";
            if(MixedWidth(g,visible,size,bold)>box.Width)
            {
                while(visible.Length>0 && MixedWidth(g,visible+"…",size,bold)>box.Width)visible=visible.Substring(0,visible.Length-1);
                visible+="…";
            }
            float width=MixedWidth(g,visible,size,bold),x=right?box.Right-width:center?box.X+(box.Width-width)/2:box.X;
            using(Font cn=new Font("楷体",size+2,bold?FontStyle.Bold:FontStyle.Bold,GraphicsUnit.Pixel))
            using(Font latin=new Font("Times New Roman",size+2,bold?FontStyle.Bold:FontStyle.Bold,GraphicsUnit.Pixel))
            using(SolidBrush ink=new SolidBrush(color))
            using(StringFormat format=(StringFormat)StringFormat.GenericTypographic.Clone())
            {
                format.FormatFlags|=StringFormatFlags.MeasureTrailingSpaces|StringFormatFlags.NoWrap|StringFormatFlags.NoClip;
                float ca=cn.Size*cn.FontFamily.GetCellAscent(cn.Style)/cn.FontFamily.GetEmHeight(cn.Style);
                float la=latin.Size*latin.FontFamily.GetCellAscent(latin.Style)/latin.FontFamily.GetEmHeight(latin.Style);
                float cd=cn.Size*cn.FontFamily.GetCellDescent(cn.Style)/cn.FontFamily.GetEmHeight(cn.Style);
                float ld=latin.Size*latin.FontFamily.GetCellDescent(latin.Style)/latin.FontFamily.GetEmHeight(latin.Style);
                float ascent=Math.Max(ca,la),descent=Math.Max(cd,ld),baseline=box.Y+(box.Height-ascent-descent)/2+ascent;
                foreach(FontRun run in FontRuns(visible))
                {
                    Font font=run.Chinese?cn:latin;
                    g.DrawString(run.Value,font,ink,x,baseline-(run.Chinese?ca:la),format);
                    x+=g.MeasureString(run.Value,font,2000,format).Width;
                }
            }
        }
        private static string ChooseChineseFamily()
        {
            using(InstalledFontCollection fonts=new InstalledFontCollection())
            {
                foreach(string family in new[]{"隶书","LiSu","华文隶书","STLiti"})
                    if(fonts.Families.Any(f=>f.Name==family))return family;
            }
            return "Microsoft YaHei UI";
        }
        private sealed class Hit { public RectangleF Box; public string Command; public AccountMeta Account; }
        public ReferenceSurface(AccountPopup owner,AccountStore store,DockContext context)
        {
            this.owner=owner;this.store=store;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Opaque,true);
            TabStop=true;AccessibleName="账户总览";
            if(store.IsPreview)
            {
                string previewPage=Environment.GetCommandLineArgs().FirstOrDefault(t=>t.StartsWith("--preview-page="));
                int page;
                if(previewPage!=null && int.TryParse(previewPage.Substring("--preview-page=".Length),out page))pageIndex=Math.Max(0,page-1);
            }
            ClampPage();
            resetClock.Tick+=delegate {if(Visible)Invalidate();};
            locationHighlight.Tick+=delegate{locationHighlight.Stop();locatedId="";if(Visible)Invalidate();};
            resetClock.Start();
        }
        private static int PageCountFor(int accountCount){return Math.Max(1,(Math.Max(0,accountCount)+1)/2);}
        private static int ClampPageFor(int page,int accountCount){return Math.Max(0,Math.Min(page,PageCountFor(accountCount)-1));}
        private int PageCount {get{return PageCountFor(store.Settings.Accounts.Count);}}
        private void ClampPage(){pageIndex=ClampPageFor(pageIndex,store.Settings.Accounts.Count);}
        private void ChangePage(int next){int clamped=ClampPageFor(next,store.Settings.Accounts.Count);if(clamped==pageIndex)return;pageIndex=clamped;locatedId="";RefreshView();}
        public void RefreshView(){ClampPage();FitContent();Invalidate();}
        private float CanvasScaleX {get{return Math.Max(.01f,Width/1024f);}}
        private float CanvasScaleY {get{return CanvasScaleX;}}
        private PointF Logical(Point point){return new PointF(point.X/CanvasScaleX,point.Y/CanvasScaleY);}
        protected override void OnPaintBackground(PaintEventArgs e){}
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(ThemeVisual.Blend(ThemeVisual.Current.PanelBottom,ThemeVisual.Current.Accent,.3f));
            float scaleX=CanvasScaleX,scaleY=CanvasScaleY;GraphicsState state=e.Graphics.Save();
            // The reference layout is authored at 1024 x 1536.  Scale each axis
            // to the exact client extent so DPI rounding cannot leave unequal
            // solid bands above and below the illustrated surface.
            e.Graphics.ScaleTransform(scaleX,scaleY);
            PaintCanvas(e.Graphics);e.Graphics.Restore(state);
            // The form region owns the only window silhouette.  Draw its rim in
            // physical pixels after the artboard transform so resizing cannot
            // turn the old inset/scaled outline into a second rounded border.
            ReferenceGlass.DrawWindowRim(e.Graphics,ClientSize);
        }
        private void EnsureBackground(Graphics graphics)
        {
            float[] transform;using(Matrix matrix=graphics.Transform)transform=matrix.Elements;
            Size pixels=new Size(Math.Min(4096,Math.Max(1024,(int)Math.Ceiling(1024*Math.Abs(transform[0])))),Math.Min(4096,Math.Max(ArtHeight,(int)Math.Ceiling(ArtHeight*Math.Abs(transform[3])))));
            string file=DynamicBackground.PosterPath;
            string key=ThemeSelection.Current+"|"+AppearanceOptions.Brightness+"|"+(File.Exists(file)?File.GetLastWriteTimeUtc(file).Ticks:0)+"|"+(ThemeSelection.Current=="custom"?DynamicBackground.FrameVersion:0);
            if(background!=null && key==backgroundKey && background.Size==pixels)return;
            if(background!=null)background.Dispose();
            background=new Bitmap(pixels.Width,pixels.Height,PixelFormat.Format32bppPArgb);
            using(Graphics g=Graphics.FromImage(background))
            {
                g.Clear(ThemeVisual.Blend(ThemeVisual.Current.PanelBottom,ThemeVisual.Current.Accent,.3f));
                // Fill the complete artboard.  The native form region performs
                // the final corner clipping; leaving a 22-unit gutter here was
                // visible as a dark crescent at all four window corners.
                GlassBackdrop.DrawReferenceBackground(g,new Rectangle(Point.Empty,pixels),false);
            }
            backgroundKey=key;
        }
        private GraphicsPath Round(RectangleF r,float radius)
        {
            float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));GraphicsPath p=new GraphicsPath();
            p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
        }
        private void Glass(Graphics g,RectangleF r,float radius,bool dark)
        {
            ReferenceGlass.Draw(g,r,radius,dark,r.Height<70);
        }
        private new void Text(Graphics g,string text,float size,RectangleF box,Color color,bool bold,bool serif,bool right)
        {
            bool chinese=text!=null && text.Any(c=>c>=0x3400 && c<=0x9fff);
            bool decorative=text=="账户总览" && serif && size>=45;
            if(UseTimesKai && !decorative){MixedText(g,text,size,box,color,bold,false,right);return;}
            if(UseTimesKai)size+=2;
            string previewFont=PreviewBodyFamily;
            string family=decorative?ChineseFamily:chinese?(previewFont??"楷体"):"Segoe UI";
            using(Font font=new Font(family,size,decorative?FontStyle.Bold:bold?FontStyle.Bold:FontStyle.Bold,GraphicsUnit.Pixel))
            using(SolidBrush ink=new SolidBrush(color))
            using(StringFormat format=new StringFormat(StringFormat.GenericTypographic))
            {
                format.Alignment=right?StringAlignment.Far:StringAlignment.Near;format.LineAlignment=StringAlignment.Center;
                format.Trimming=StringTrimming.EllipsisCharacter;format.FormatFlags=StringFormatFlags.NoWrap|StringFormatFlags.NoClip;
                g.DrawString(text??"",font,ink,box,format);
                if(decorative){RectangleF heavier=box;heavier.X+=.35f;g.DrawString(text??"",font,ink,heavier,format);}
            }
        }
        private void Center(Graphics g,string text,float size,RectangleF box,bool bold,Color? color=null)
        {
            bool chinese=text!=null && text.Any(c=>c>=0x3400 && c<=0x9fff);
            Color textColor=color??white;
            if(UseTimesKai){MixedText(g,text,size,box,textColor,chinese||bold,true,false);return;}
            using(Font font=new Font(chinese?(PreviewBodyFamily??"楷体"):"Segoe UI",size,chinese||bold?FontStyle.Bold:FontStyle.Bold,GraphicsUnit.Pixel))
            using(SolidBrush ink=new SolidBrush(textColor))
            using(StringFormat f=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})g.DrawString(text,font,ink,box,f);
        }
        private void HitBox(RectangleF r,string command,AccountMeta account)
        {
            if(measuredPaint)r=new RectangleF(r.X*ReferenceFactor,r.Y*ReferenceFactor,r.Width*ReferenceFactor,r.Height*ReferenceFactor);
            if(r.Width>0 && r.Height>0)hits.Add(new Hit{Box=r,Command=command,Account=account});
        }
        private void Icon(Graphics g,string icon,RectangleF r)
        {
            GraphicsState state=g.Save();g.TranslateTransform(r.X,r.Y);g.ScaleTransform(r.Width/24,r.Height/24);
            Palette.Icon(g,icon,new Rectangle(0,0,24,24));g.Restore(state);
        }
        private void Button(Graphics g,RectangleF r,string label,string command,string icon)
        {
            Glass(g,r,19,true);HitBox(r,command,null);
            if(icon!=null)
            {
                Icon(g,icon,new RectangleF(r.X+49,r.Y+14,32,32));
                if(command=="add")using(Pen plus=new Pen(white,2.5f)){g.DrawLine(plus,r.X+82,r.Y+20,r.X+82,r.Y+34);g.DrawLine(plus,r.X+75,r.Y+27,r.X+89,r.Y+27);}
                Text(g,label,28,new RectangleF(r.X+96,r.Y,r.Width-104,r.Height),white,true,false,false);
            }
            else if(command=="minimize" || command=="close")
            {
                using(Pen p=new Pen(white,3.5f))
                {float x=r.X+r.Width/2,y=r.Y+r.Height/2;p.StartCap=p.EndCap=LineCap.Round;if(command=="minimize")g.DrawLine(p,x-10,y,x+10,y);else{g.DrawLine(p,x-9,y-9,x+9,y+9);g.DrawLine(p,x+9,y-9,x-9,y+9);}}
            }
            else if(command=="appearance")
            {
                Center(g,"软件设置",22,r,true);

            }
            else Center(g,label,25,r,true);
        }
        private List<Tuple<string,double,long>> Meters(AccountMeta a) {
            var rows=new List<Tuple<string,double,long>>();
            if(Palette.HasPrimary(a))rows.Add(Tuple.Create("5 小时额度",a.PrimaryRemaining,a.PrimaryResetAt));
            if(Palette.IsPro(a)||Palette.HasSecondary(a))rows.Add(Tuple.Create("周额度",a.SecondaryRemaining,a.SecondaryResetAt));
            if(Palette.IsFree(a))rows.Add(Tuple.Create("月额度",Palette.HasMonthly(a)?a.MonthlyRemaining:-1,a.MonthlyResetAt));
            return rows;
        }
        private static readonly Bitmap Mark=LoadMark();
        private static readonly Bitmap Dragon=LoadDragon();
        private static Bitmap LoadDragon(){using(var stream=typeof(ReferenceSurface).Assembly.GetManifestResourceStream("CodexAccountDock.Dragon.png"))using(var src=new Bitmap(stream)){var b=new Bitmap(src);b.MakeTransparent(b.GetPixel(0,0));return b;}}
        private static string ResetClock(long seconds){if(seconds<=0)return "重置时间待查询";var t=DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime();return (t.Date==DateTime.Today?"今天":t.Date==DateTime.Today.AddDays(1)?"明天":t.ToString("MM月dd日"))+" "+t.ToString("HH:mm")+" 重置";}
        private static Bitmap LoadMark(){using(var stream=typeof(ReferenceSurface).Assembly.GetManifestResourceStream("CodexAccountDock.V3Wordmark.png"))using(var bitmap=new Bitmap(stream))return new Bitmap(bitmap);}
        private const float ReferenceFactor=1024f/719f;
        private bool measuredPaint;
        private bool SingleAccount {get{return store.Settings.Accounts.Count<=1;}}
        private const int CardBaseHeight=167;
        private const int MeterHeight=70;
        private float MeasuredCardHeight(AccountMeta a){
            return CardBaseHeight+Math.Max(1,Meters(a).Count)*MeterHeight;
        }
        private float CardsStart {get{return SingleAccount?348:365;}}
        private float CardsEnd {get{return CardsStart+VisibleOrder.Skip(pageIndex*2).Take(2).Sum(a=>MeasuredCardHeight(a)+10)+(store.Settings.Accounts.Count==0?150:0);}}
        private float FooterHeight {
            get {
#if NO_DESKTOP_PET
                // CardsEnd already includes 10 units below the last card.
                return SingleAccount ? 7 : 57;
#else
                return SingleAccount ? 77 : 117;
#endif
            }
        }
        private float PageHeight {
            get {
#if NO_DESKTOP_PET
                if(SingleAccount)return CardsEnd+FooterHeight;
                // Reserve the tallest pair across pages so paging never moves the controls.
                float content=0;
#else
                if(store.Settings.Accounts.Count==0)return CardsEnd+FooterHeight;
                // Preserve the previous full two-card window height.
                float content=2*(191+2*MeterHeight+10);
#endif
                var ordered=VisibleOrder;
                for(int i=0;i<ordered.Count;i+=2){
                    float pair=ordered.Skip(i).Take(2).Sum(a=>MeasuredCardHeight(a)+10);
                    content=Math.Max(content,pair);
                }
#if NO_DESKTOP_PET
                return CardsStart+content+10+FooterHeight;
#else
                return 327+content+117;
#endif
            }
        }
        internal int ArtHeight {get{return (int)Math.Ceiling(PageHeight*ReferenceFactor);}}
        internal void FitContent(){
            if(owner.Controls.OfType<AccountToolsView>().Any())return;
            Rectangle area=Screen.FromControl(owner).WorkingArea;
            int dpi=owner.IsHandleCreated?DpiSupport.DpiForWindow(owner.Handle):DpiSupport.DpiForPoint(owner.Location);
            int width=Math.Min((int)Math.Round(620*dpi/96.0),Math.Max(1,area.Width-24));
            int height=(int)Math.Round(width*ArtHeight/1024.0);
            if(height>area.Height-24){height=area.Height-24;width=(int)Math.Round(height*1024.0/ArtHeight);}
            owner.MinimumSize=new Size(Math.Min(280,width),Math.Min(420,height));owner.ClientSize=new Size(width,height);
            if(owner.Visible)owner.Location=new Point(Math.Max(area.Left,Math.Min(owner.Left,area.Right-owner.Width)),Math.Max(area.Top,Math.Min(owner.Top,area.Bottom-owner.Height)));
        }
        private void MText(Graphics g,string value,float size,RectangleF box,Color color,bool bold=true,StringAlignment align=StringAlignment.Near){AppTypography.Draw(g,value,size,bold?FontStyle.Bold:FontStyle.Bold,box,color,align,true,"华文楷体");}
        private Color Ink {get{return ThemeVisual.IsReferenceCustom?Color.FromArgb(65,44,109):white;}}
        private void MGlass(Graphics g,RectangleF r,bool button=false,bool outer=false){ReferenceGlass.DrawOverview(g,r,button,outer);}
        private void MButton(Graphics g,RectangleF r,string label,string command,AccountMeta account=null,string icon=null,bool enabled=true){
            MGlass(g,r,true);if(icon!=null){float textWidth=label.Length>6?133:label.Length>4?90:84;
                float start=r.X+(r.Width-textWidth-36)/2;
                MIcon(g,icon,new RectangleF(start,r.Y+(r.Height-24)/2,24,24),white);
                MText(g,label,21,new RectangleF(start+36,r.Y,textWidth+3,r.Height),white);}else if(command=="appearance"){MText(g,"软件设置",18,r,white,true,StringAlignment.Center);}else MText(g,label,20,r,Color.FromArgb(enabled?255:140,white),true,StringAlignment.Center);
            if(enabled)HitBox(r,command,account);
        }
        private void MIcon(Graphics g,string icon,RectangleF r,Color color){
            var state=g.Save();g.TranslateTransform(r.X,r.Y);g.ScaleTransform(r.Width/24,r.Height/24);
            using(var p=new Pen(color,1.8f)){p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
                if(icon=="crown"){
                    using(var gold=new LinearGradientBrush(new RectangleF(2,3,20,18),Color.FromArgb(255,242,179),Color.FromArgb(231,178,61),90f)){
                        g.FillPolygon(gold,new[]{new PointF(2,7),new PointF(8,12),new PointF(12,4),new PointF(16,12),new PointF(22,7),new PointF(19,18),new PointF(5,18)});
                        g.FillRectangle(gold,5,20,14,2);
                        foreach(PointF tip in new[]{new PointF(2,7),new PointF(12,4),new PointF(22,7)})g.FillEllipse(gold,tip.X-1.6f,tip.Y-1.6f,3.2f,3.2f);
                    }
                }
                else if(icon=="calendar"){g.DrawRectangle(p,3,5,18,17);g.DrawLine(p,3,10,21,10);g.DrawLine(p,7,2,7,7);g.DrawLine(p,17,2,17,7);foreach(int x in new[]{7,12,17})foreach(int y in new[]{14,18})g.DrawEllipse(p,x,y,0.7f,0.7f);}
                else if(icon=="layers"){for(int y=0;y<=10;y+=5)g.DrawLines(p,new[]{new PointF(2,8+y),new PointF(12,13+y),new PointF(22,8+y)});g.DrawLines(p,new[]{new PointF(2,8),new PointF(12,3),new PointF(22,8)});}
                else if(icon=="refresh"){g.DrawArc(p,3,3,18,18,205,140);g.DrawArc(p,3,3,18,18,25,140);g.DrawLines(p,new[]{new PointF(20,3),new PointF(21,9),new PointF(16,9)});g.DrawLines(p,new[]{new PointF(4,21),new PointF(3,15),new PointF(8,15)});}
                else if(icon=="bell"){g.DrawLines(p,new[]{new PointF(3,19),new PointF(5,16),new PointF(5,9)});g.DrawArc(p,5,3,14,12,180,180);g.DrawLines(p,new[]{new PointF(19,9),new PointF(19,16),new PointF(21,19),new PointF(3,19)});g.DrawArc(p,9,18,6,5,0,180);}
                else if(icon=="shop"){g.DrawLines(p,new[]{new PointF(5,7),new PointF(3,22),new PointF(21,22),new PointF(19,7),new PointF(5,7)});g.DrawArc(p,8,1,8,12,180,180);}
                else if(icon=="cat"){g.DrawEllipse(p,2,7,20,15);g.DrawLines(p,new[]{new PointF(3,11),new PointF(3,2),new PointF(9,7)});g.DrawLines(p,new[]{new PointF(15,7),new PointF(21,2),new PointF(21,11)});g.DrawEllipse(p,7,13,1,1);g.DrawEllipse(p,16,13,1,1);g.DrawLine(p,11,17,13,17);}
                else if(icon=="person"){using(var b=new SolidBrush(color)){g.FillEllipse(b,4,2,7,7);g.FillPie(b,0,12,15,18,180,180);}g.DrawLine(p,20,5,20,12);g.DrawLine(p,16.5f,8.5f,23.5f,8.5f);}
                else if(icon=="news"){using(var b=new SolidBrush(color)){g.FillRectangle(b,2,15,4,8);g.FillRectangle(b,9,9,4,14);g.FillRectangle(b,16,2,4,21);}}
            }g.Restore(state);
        }
        private void DrawPetPortrait(Graphics g,RectangleF box){
            var state=g.Save();
            try{
                using(var circle=new GraphicsPath()){
                    circle.AddEllipse(box);
                    g.SetClip(circle,CombineMode.Intersect);
                    g.DrawImage(Dragon,box,new RectangleF(100,54,288,288),GraphicsUnit.Pixel);
                }
            }finally{g.Restore(state);}
        }
        private void MCheck(Graphics g,float x,float y,bool failed=false){using(var b=new SolidBrush(failed?Color.IndianRed:Color.FromArgb(76,181,156)))g.FillEllipse(b,x,y,21,21);using(var p=new Pen(white,2)){p.StartCap=p.EndCap=LineCap.Round;if(failed){g.DrawLine(p,x+7,y+6,x+14,y+14);g.DrawLine(p,x+14,y+6,x+7,y+14);}else g.DrawLines(p,new[]{new PointF(x+5,y+10),new PointF(x+9,y+14),new PointF(x+16,y+6)});}}
        private void PaintCanvas(Graphics g){
            ClampPage();EnsureBackground(g);hits.Clear();resetTips.Clear();g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
            g.DrawImage(background,new Rectangle(0,0,1024,ArtHeight));

            var state=g.Save();g.ScaleTransform(ReferenceFactor,ReferenceFactor);measuredPaint=true;
            try{
                if(ThemeVisual.IsReferenceCustom){g.DrawImage(Mark,new RectangleF(0,0,264,116));}else{
                using(var shade=new LinearGradientBrush(new RectangleF(0,0,719,145),Color.FromArgb(95,ThemeVisual.Current.PanelBottom),Color.FromArgb(0,ThemeVisual.Current.PanelBottom),90f))g.FillRectangle(shade,0,0,719,145);
                MText(g,"CodexDock",16,new RectangleF(55,15,280,26),Color.FromArgb(170,ThemeVisual.Current.PanelBottom));
                MText(g,"CodexDock",16,new RectangleF(54,14,280,26),Ink);
                bool customHeader=ThemeSelection.Current=="custom";
                string heading=customHeader?"账户总览":ThemeSelection.Name;
                string subtitle=customHeader?"自定义背景 · 随心而换":ThemeSelection.Subtitle;
                using(var titleFont=new Font("思源宋体 CN Heavy",46,FontStyle.Regular,GraphicsUnit.Pixel))using(var ink=new SolidBrush(Ink))using(var shadow=new SolidBrush(Color.FromArgb(180,ThemeVisual.Current.PanelBottom))){g.DrawString(heading,titleFont,shadow,new PointF(50,37),StringFormat.GenericTypographic);g.DrawString(heading,titleFont,ink,new PointF(49,36),StringFormat.GenericTypographic);}
                MText(g,subtitle,21,new RectangleF(55,106,340,30),Color.FromArgb(180,ThemeVisual.Current.PanelBottom));MText(g,subtitle,21,new RectangleF(54,105,340,30),Ink);
                }
                MButton(g,new RectangleF(414,16,109,32),"软件设置","appearance");MButton(g,new RectangleF(534,16,57,32),"置顶","pin");
                foreach(var pair in new[]{Tuple.Create(604f,"minimize"),Tuple.Create(660f,"close")}){
                    var r=new RectangleF(pair.Item1,16,43,32);MGlass(g,RectangleF.Inflate(r,-3,-2),true);using(var p=new Pen(white,1.6f)){p.StartCap=p.EndCap=LineCap.Round;float cx=r.X+21,cy=r.Y+16;if(pair.Item2=="minimize")g.DrawLine(p,cx-6,cy,cx+6,cy);else{g.DrawLine(p,cx-5,cy-5,cx+5,cy+5);g.DrawLine(p,cx+5,cy-5,cx-5,cy+5);}}HitBox(r,pair.Item2,null);
                }
                string[] captions={"添加账号","刷新额度","错峰计划","重置 / IP 查询","AI 日报","AI 小铺"},commands={"add","refresh","stagger","reset","daily","shop"},icons={"person","refresh","calendar","bell","news","shop"};
                for(int i=0;i<6;i++)MButton(g,new RectangleF(new[]{33,254,475}[i%3],156+i/3*54,new[]{212,212,212}[i%3],48),captions[i],commands[i],null,icons[i]);
                MGlass(g,new RectangleF(33,269,653,30),false,true);MCheck(g,41,273.5f);MText(g,owner.ReferenceRefreshText,18,new RectangleF(70,269,600,30),white);
                if(!SingleAccount){MGlass(g,new RectangleF(25,304,674,CardsEnd-304),false,true);MText(g,"我的账号",26,new RectangleF(43,304,380,CardsStart-304),white);}
                if(store.Settings.Accounts.Count>0){
                    float rowTop=SingleAccount?299:304;
                    float top=rowTop+(CardsStart-rowTop-31)/2;
                    var find=new RectangleF(181,top,150,31);
                    MGlass(g,find,true);
                    using(var p=new Pen(white,2f)){
                        p.StartCap=p.EndCap=LineCap.Round;
                        g.DrawEllipse(p,find.Left+15,top+7,12,12);
                        g.DrawLine(p,find.Left+25,top+17,find.Left+31,top+23);
                    }
                    MText(g,"搜索与备注",19,new RectangleF(find.X+38,top,103,31),white,true,StringAlignment.Center);
                    HitBox(find,"find-account",null);
                    resetTips.Add(Tuple.Create(new RectangleF(find.X*ReferenceFactor,top*ReferenceFactor,find.Width*ReferenceFactor,31*ReferenceFactor),"搜索邮箱、备注或方案  Ctrl + F"));
                    if(!SingleAccount)MButton(g,new RectangleF(344,top,164,31),quotaSort==0?"手动排序 ›":quotaSort==1?"额度优先 ›":"周额度优先 ›","quota-sort");
                }
                if(!SingleAccount)MeasuredMode(g,526,304+(CardsStart-304-31)/2);
                else MeasuredMode(g,526,299+(CardsStart-299-31)/2);
                float y=CardsStart;string active=store.ActiveId();var accounts=VisibleOrder;
                if(accounts.Count==0)MText(g,"添加账号，开始使用",26,new RectangleF(40,y,640,120),white,true,StringAlignment.Center);
                for(int i=pageIndex*2;i<Math.Min(accounts.Count,pageIndex*2+2);i++){MeasuredCard(g,accounts[i],i,y,accounts[i].Id==active);y+=MeasuredCardHeight(accounts[i])+10;}
                y=PageHeight-FooterHeight;
                if(!SingleAccount){MButton(g,new RectangleF(200,y+8,106,31),"‹ 上一页","page-prev",null,null,pageIndex>0);MText(g,(pageIndex+1)+" / "+PageCount,23,new RectangleF(316,y+3,100,40),white,true,StringAlignment.Center);MButton(g,new RectangleF(423,y+8,107,31),"下一页 ›","page-next",null,null,pageIndex<PageCount-1);y+=40;}
#if !NO_DESKTOP_PET
                var pet=new RectangleF(25,y+10,674,50);MGlass(g,pet,true);DrawPetPortrait(g,new RectangleF(44,y+11,48,48));MText(g,"Codex 桌宠",22,new RectangleF(99,y+10,480,50),white);MText(g,"›",29,new RectangleF(654,y+10,30,50),white);HitBox(pet,"desktop-pet",null);
#endif
            }finally{measuredPaint=false;g.Restore(state);}
        }
        private void MeasuredMode(Graphics g,float x,float y){var r=new RectangleF(x,y,154,31);MGlass(g,r,true);using(var path=Round(new RectangleF(x+(owner.ReferenceDetailed?78:2),y+2,74,27),13))using(var b=new SolidBrush(Color.FromArgb(225,ThemeVisual.Blend(ThemeVisual.Current.ButtonBottom,ThemeVisual.Current.Accent,.27f))))g.FillPath(b,path);MText(g,"简洁",18,new RectangleF(x,y,77,31),white,true,StringAlignment.Center);MText(g,"详细",18,new RectangleF(x+77,y,77,31),white,true,StringAlignment.Center);HitBox(new RectangleF(x,y,77,31),"compact",null);HitBox(new RectangleF(x+77,y,77,31),"detailed",null);}
        private void MeasuredCard(Graphics g,AccountMeta a,int index,float y,bool active){
            float h=MeasuredCardHeight(a);float x=SingleAccount?20:38,w=SingleAccount?679:650;var card=new RectangleF(x,y,w,h);MGlass(g,card);HitBox(card,"select",a);
            if(active)using(var path=Round(card,19))using(var p=new Pen(Color.FromArgb(245,ThemeVisual.Current.Rim),1.7f))g.DrawPath(p,path);
            float left=x+22;
            bool located=locatedId!="" && a.Id==locatedId;
            var look=ThemeVisual.Current;
            using(var b=new LinearGradientBrush(new RectangleF(left,y+10,47,47),located?look.Accent:ThemeVisual.Blend(look.ButtonTop,look.Accent,.16f),located?look.Accent2:look.ButtonBottom,90f))g.FillEllipse(b,left,y+10,47,47);
            MText(g,(index+1).ToString("00"),26,new RectangleF(left,y+10,47,47),located?ThemeVisual.Blend(look.PanelBottom,Color.Black,.5f):white,true,StringAlignment.Center);
            float noteWidth=string.IsNullOrWhiteSpace(a.Note)?0:156;
            if(located)using(var path=Round(card,19))using(var p=new Pen(look.Accent2,2.5f))g.DrawPath(p,path);
            AppTypography.Draw(g,a.Email,27,FontStyle.Bold,new RectangleF(x+92,y+10,w-156-noteWidth,36),white,StringAlignment.Near,true,"华文楷体",true);
            if(noteWidth>0)MText(g,a.Note,18,new RectangleF(x+w-64-noteWidth,y+10,noteWidth,36),white,true,StringAlignment.Far);
            resetTips.Add(Tuple.Create(new RectangleF((x+92)*ReferenceFactor,(y+10)*ReferenceFactor,(w-156)*ReferenceFactor,36*ReferenceFactor),a.Email+(noteWidth>0?" · "+a.Note:"")));
            string plan=string.IsNullOrEmpty(a.Plan)?"未知":a.Plan.ToUpperInvariant();bool crown=plan=="PLUS"||plan=="PRO";
            if(crown)MIcon(g,"crown",new RectangleF(x+95,y+62,21,19),Color.FromArgb(246,232,189));
            MText(g,plan,21,new RectangleF(x+130,y+57,76,32),white);
            if(active){var badge=new RectangleF(x+219,y+60,95,26);using(var path=Round(badge,7))using(var b=new SolidBrush(ThemeVisual.Blend(ThemeVisual.Current.Accent,white,.38f)))g.FillPath(b,path);MText(g,"当前账号",18,badge,ThemeVisual.Blend(ThemeVisual.Current.PanelBottom,Color.Black,.36f),true,StringAlignment.Center);}
            if(!SingleAccount && quotaSort==0){MeasuredArrow(g,new RectangleF(x+w-230,y+53,38,33),true,index>0,a);MeasuredArrow(g,new RectangleF(x+w-181,y+53,38,33),false,index<store.Settings.Accounts.Count-1,a);}
            else MButton(g,new RectangleF(x+w-230,y+53,90,33),"备注","note",a);
            MButton(g,new RectangleF(x+w-129,y+53,113,33),"账号工具 ›","tools",a);
            var remove=new RectangleF(x+w-44,y+12,28,28);
            MGlass(g,remove,true);
            using(var cross=new Pen(Color.FromArgb(255,white),2f)){
                float cx=remove.X+14,cy=remove.Y+14;
                g.DrawLine(cross,cx-5,cy-5,cx+5,cy+5);
                g.DrawLine(cross,cx+5,cy-5,cx-5,cy+5);
            }
            HitBox(remove,"delete",a);
            resetTips.Add(Tuple.Create(new RectangleF(remove.X*ReferenceFactor,remove.Y*ReferenceFactor,remove.Width*ReferenceFactor,remove.Height*ReferenceFactor),"删除账号"));
            float row=y+(owner.ReferenceDetailed?104:94);
                            string date="订阅 待读取";var s=a.SubscriptionRead;DateTimeOffset parsed;
                if(s!=null){string raw=!string.IsNullOrEmpty(s.CancelsAtUtc)?s.CancelsAtUtc:!string.IsNullOrEmpty(s.ExpiresAtUtc)?s.ExpiresAtUtc:s.RenewsAtUtc;string label=!string.IsNullOrEmpty(s.CancelsAtUtc)?"订阅结束":!string.IsNullOrEmpty(s.ExpiresAtUtc)?"权益截止":"下次续费";date=DateTimeOffset.TryParse(raw,out parsed)?label+" "+parsed.ToLocalTime().ToString("MM月dd日 HH:mm"):"订阅 官方未提供";}
            if(owner.ReferenceDetailed){
                var band=new RectangleF(x+2,row-9,w-4,37);
                using(var tint=new SolidBrush(Color.FromArgb(52,ThemeVisual.Current.PanelBottom)))g.FillRectangle(tint,band);
                MLine(g,band.Left+12,band.Top,band.Right-12,band.Top);MLine(g,band.Left+12,band.Bottom,band.Right-12,band.Bottom);
                MIcon(g,"calendar",new RectangleF(left,row,21,21),white);MText(g,date,17,new RectangleF(left+32,row-4,224,30),white);
                MLine(g,left+259,row,left+259,row+19);MIcon(g,"refresh",new RectangleF(left+277,row+1,20,20),white);MText(g,"自动读取",17,new RectangleF(left+308,row-4,85,30),white);MLine(g,left+393,row,left+393,row+19);
                MIcon(g,"layers",new RectangleF(left+416,row,21,21),white);long token=a.AccountLifetimeTokens;string value=token<0?"待刷新":token>=100000000?(token/100000000d).ToString("0.##")+"亿":token>=10000?(token/10000d).ToString("0.#")+"万":token.ToString("N0");MText(g,"本账号Token "+value,17,new RectangleF(left+447,row-4,w-482,30),white);
                HitBox(new RectangleF(left,row-4,w-40,30),"tools",a);row+=32;
            }
            // The quota area is partitioned by its real boundaries, not text origins.
            float foot=y+h-40;
            float quotaTop=owner.ReferenceDetailed?row-4:row;
            float quotaBottom=foot-5;
            var meters=Meters(a);
            float pitch=(quotaBottom-quotaTop)/Math.Max(1,meters.Count);
            if(!owner.ReferenceDetailed)MLine(g,left,quotaTop,x+w-22,quotaTop);
            if(meters.Count==0)MText(g,"点击刷新，读取本账号额度",20,new RectangleF(left,quotaTop,w-44,pitch),white);
            for(int i=0;i<meters.Count;i++){
                float top=quotaTop+i*pitch;
                float center=top+pitch/2;
                float contentTop=center-28;
                var meter=meters[i];
                MText(g,meter.Item1,21,new RectangleF(left+19,contentTop,180,28),white);
                var bar=new RectangleF(x+209,center-10,w-326,20);
                MeasuredBar(g,bar,meter.Item2);
                MText(g,Palette.Percent(meter.Item2),25,new RectangleF(x+w-105,center-18,69,36),white,true,StringAlignment.Far);
                string countdown=AppUpdates.RecoveryText(meter.Item3,a.LastQuotaAt);
                string caption=countdown=="已到恢复时间 · 请刷新"?"已到时间 · 请刷新":
                    countdown=="周期时间待官方更新"?"恢复时间待更新":countdown;
                var captionBox=new RectangleF(left+19,center,bar.Left-left-29,28);
                MText(g,owner.ReferenceDetailed?caption:ResetClock(meter.Item3).Replace("月","-").Replace("日",""),18,captionBox,white);
                resetTips.Add(Tuple.Create(new RectangleF(left*ReferenceFactor,top*ReferenceFactor,(w-44)*ReferenceFactor,pitch*ReferenceFactor),meter.Item1+"："+(owner.ReferenceDetailed?countdown:ResetClock(meter.Item3))));
                MLine(g,left,top+pitch,x+w-22,top+pitch);
            }
            MLine(g,left,foot-5,x+w-22,foot-5);
            string state=owner.ReferenceRefreshState(a.Id);bool failed=state=="failed"||(state!="success"&&!string.IsNullOrEmpty(a.LastError));MCheck(g,left-5,foot+7,failed);
            string status=state=="retrying"?"正在重试…":state=="updating"?"正在刷新…":state=="waiting"?"等待刷新":failed?QuotaPolicy.Caption(a.LastError)+(Palette.HasAnyQuota(a)?" · 旧值":""):"上次更新 "+TimeOnly(a);
            if(failed && !string.IsNullOrEmpty(a.LastError))resetTips.Add(Tuple.Create(new RectangleF(left*ReferenceFactor,foot*ReferenceFactor,173*ReferenceFactor,35*ReferenceFactor),a.LastError+(Palette.HasAnyQuota(a)?"\r\n上次成功 "+TimeOnly(a):"")));
            MText(g,status,17,new RectangleF(left+28,foot,145,35),white);
            if(owner.ReferenceDetailed){MLine(g,left+173,foot+10,left+173,foot+24);MText(g,a.ResetCredits<0?"重置待查询":"可重置 "+a.ResetCredits+" 次",18,new RectangleF(left+186,foot,100,35),white);MLine(g,left+290,foot+10,left+290,foot+24);}
            var details=owner.ReferenceDetailed?new RectangleF(left+300,foot,125,35):new RectangleF(left+165,foot,w-370,35);MText(g,owner.ReferenceDetailed?"重置卡 ›":date,17,details,white,true,StringAlignment.Center);HitBox(details,owner.ReferenceDetailed?"reset-credits":"tools",a);
            MButton(g,new RectangleF(x+w-179,foot+2,76,32),active?"当前":"切换","switch",a,null,!active);MButton(g,new RectangleF(x+w-91,foot+2,76,32),owner.ReferenceBusy?"稍候":"刷新","refresh-one",a);
        }
        private void MLine(Graphics g,float x1,float y1,float x2,float y2){using(var p=new Pen(Color.FromArgb(110,white),1))g.DrawLine(p,x1,y1,x2,y2);}
        private void MeasuredArrow(Graphics g,RectangleF r,bool up,bool enabled,AccountMeta a)
        {
            MGlass(g,r,true);
            using(var pen=new Pen(Color.FromArgb(enabled?255:125,Color.White),enabled?3.5f:2.7f))
            {
                pen.StartCap=pen.EndCap=LineCap.Round;
                pen.LineJoin=LineJoin.Round;
                float x=r.X+r.Width/2,y=r.Y+r.Height/2,d=up?4:-4;
                g.DrawLines(pen,new[]{new PointF(x-8,y+d),new PointF(x,y-d),new PointF(x+8,y+d)});
            }
            if(enabled)HitBox(r,up?"sort-up":"sort-down",a);
        }
        private void MeasuredBar(Graphics g,RectangleF r,double value){using(var path=Round(r,10))using(var b=new SolidBrush(Color.FromArgb(180,ThemeVisual.Current.PanelBottom)))using(var p=new Pen(Color.FromArgb(210,ThemeVisual.Current.Rim),1)){g.FillPath(b,path);g.DrawPath(p,path);}if(value<=0)return;var fill=new RectangleF(r.X,r.Y,Math.Max(1,r.Width*(float)Math.Min(100,value)/100),r.Height);using(var path=Round(fill,10))using(var b=new LinearGradientBrush(fill,ThemeVisual.Current.BarFrom,ThemeVisual.Current.BarTo,0f))g.FillPath(b,path);}

        private void Summary(Graphics g)
        {
            Glass(g,new RectangleF(60,224,904,108),21,false);
            int total=store.Settings.Accounts.Count,available=store.Settings.Accounts.Count(a=>Palette.AllPresentQuotaAvailable(a));
            int unknown=store.Settings.Accounts.Count(a=>!Palette.HasAnyQuota(a) || !string.IsNullOrEmpty(a.LastError));
            string[] labels={"已登记","上次可用","待确认"};int[] numbers={total,available,unknown};
            for(int i=0;i<3;i++)
            {
                float x=90+i*302;
                if(i>0)using(Pen line=new Pen(Color.FromArgb(180,white),1.3f))g.DrawLine(line,x-49,247,x-49,314);
                using(SolidBrush fill=new SolidBrush(Color.FromArgb(145,ThemeVisual.Current.Accent)))g.FillEllipse(fill,x,250,60,60);
                Icon(g,i==0?"person":i==1?"database":"clock",new RectangleF(x+15,265,30,30));
                Text(g,labels[i],26,new RectangleF(x+87,239,190,36),white,true,false,false);
                Text(g,numbers[i].ToString("00"),52,new RectangleF(x+85,269,170,56),white,true,false,false);
            }
        }
        private void Banner(Graphics g)
        {
            RectangleF r=new RectangleF(60,491,904,56);
            bool custom=ThemeSelection.Current=="custom";ThemeLook look=ThemeVisual.Current;
            // Card status strips already sit over glass panels. Give the standalone
            // completion strip a matching dark backing so pale wallpaper cannot wash it out.
            using(GraphicsPath path=Round(r,17))
            using(SolidBrush backing=new SolidBrush(Color.FromArgb(AppearanceOptions.GlassAlpha(150),look.PanelBottom)))
            using(LinearGradientBrush fill=new LinearGradientBrush(r,Color.FromArgb(175,look.SuccessTop),Color.FromArgb(150,look.SuccessBottom),0f))
            using(Pen rim=new Pen(Color.FromArgb(220,look.Rim),1.3f)){g.FillPath(backing,path);g.FillPath(fill,path);g.DrawPath(rim,path);}
            StatusIcon(g,85,504,false,28);
            Text(g,owner.ReferenceRefreshText,28,new RectangleF(142,492,751,53),white,true,false,false);
            Center(g,"›",35,new RectangleF(917,493,38,50),false);
        }
        private void Mode(Graphics g)
        {
            RectangleF r=new RectangleF(726,562,214,42);Glass(g,r,19,true);
            bool custom=ThemeSelection.Current=="custom";ThemeLook look=ThemeVisual.Current;
            using(GraphicsPath path=Round(new RectangleF(owner.ReferenceDetailed?833:729,565,104,36),17))using(LinearGradientBrush fill=new LinearGradientBrush(new Rectangle(729,565,208,36),Color.FromArgb(210,look.Accent),Color.FromArgb(225,look.ButtonBottom),90f))g.FillPath(fill,path);
            Center(g,"紧凑",24,new RectangleF(728,562,105,42),!owner.ReferenceDetailed);Center(g,"详细",24,new RectangleF(833,562,105,42),owner.ReferenceDetailed);
            HitBox(new RectangleF(726,562,107,42),"compact",null);HitBox(new RectangleF(833,562,107,42),"detailed",null);
        }
        private void Pagination(Graphics g)
        {
            int pages=PageCount;bool canBack=pageIndex>0,canNext=pageIndex<pages-1;
            RectangleF previous=new RectangleF(246,1232,202,58),next=new RectangleF(578,1232,202,58);
            PageButton(g,previous,"‹  上一页",canBack,"page-prev");
            Center(g,(pageIndex+1)+" / "+pages,32,new RectangleF(452,1232,122,58),true);
            PageButton(g,next,"下一页  ›",canNext,"page-next");
        }
        private void PageButton(Graphics g,RectangleF r,string label,bool enabled,string command)
        {
            Glass(g,r,17,true);
            Center(g,label,28,r,true);
            if(!enabled)
            {
                using(GraphicsPath path=Round(r,17))using(SolidBrush veil=new SolidBrush(Color.FromArgb(94,ThemeVisual.Current.PanelBottom)))g.FillPath(veil,path);
            }
            else HitBox(r,command,null);
        }
        private void Bar(Graphics g,RectangleF r,double remaining)
        {
            bool custom=ThemeSelection.Current=="custom";ThemeLook look=ThemeVisual.Current;
            using(GraphicsPath path=Round(r,9))using(SolidBrush bg=new SolidBrush(Color.FromArgb(155,look.PanelBottom)))using(Pen rim=new Pen(Color.FromArgb(100,white))) {g.FillPath(bg,path);g.DrawPath(rim,path);}
            if(remaining<=0)return;RectangleF fill=new RectangleF(r.X,r.Y,Math.Max(2,r.Width*(float)Math.Min(100,remaining)/100),r.Height);
            using(GraphicsPath path=Round(fill,9))using(LinearGradientBrush brush=new LinearGradientBrush(fill,look.BarFrom,look.BarTo,0f))using(Pen rim=new Pen(Color.FromArgb(220,white))) {g.FillPath(brush,path);g.DrawPath(rim,path);}
        }
        private void StatusIcon(Graphics g,float x,float y,bool failed,float size)
        {
            using(SolidBrush b=new SolidBrush(white))g.FillEllipse(b,x,y,size,size);
            using(Pen p=new Pen(failed?Color.FromArgb(173,59,79):ThemeVisual.Current.SuccessBottom,2.8f))
            {if(failed){g.DrawLine(p,x+size/2,y+6,x+size/2,y+size-12);g.DrawEllipse(p,x+size/2-1,y+size-7,2,2);}else g.DrawLines(p,new[]{new PointF(x+6,y+size/2),new PointF(x+size*.43f,y+size*.72f),new PointF(x+size-5,y+7)});}
        }
        private string TimeOnly(AccountMeta a){DateTime value;return DateTime.TryParse(a.LastQuotaAt,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out value)?value.ToLocalTime().ToString("HH:mm"):"尚未查询";}
        private void Card(Graphics g,AccountMeta a,int index,float y,bool active)
        {
            RectangleF card=new RectangleF(56,y,912,294);Glass(g,card,25,true);HitBox(card,"select",a);
            bool custom=ThemeSelection.Current=="custom";ThemeLook look=ThemeVisual.Current;
            using(LinearGradientBrush badge=new LinearGradientBrush(new RectangleF(80,y+18,74,74),look.Accent,ThemeVisual.Blend(look.ButtonTop,look.Accent,.45f),90f))g.FillEllipse(badge,80,y+18,74,74);
            Center(g,(index+1).ToString("00"),34,new RectangleF(80,y+18,74,74),true);
            float emailSize=35;
            while(emailSize>30 && MixedWidth(g,a.Email,emailSize,true)>455)emailSize-=.5f;
            Text(g,a.Email,emailSize,new RectangleF(180,y+14,455,52),white,true,false,false);
            SortArrow(g,new RectangleF(650,y+18,44,38),true,index>0,a);
            SortArrow(g,new RectangleF(702,y+18,44,38),false,index<store.Settings.Accounts.Count-1,a);
            string plan=string.IsNullOrEmpty(a.Plan)?"计划未知":a.Plan.ToUpperInvariant();
            bool isFreePlan=string.Equals(a.Plan,"free",StringComparison.OrdinalIgnoreCase);
            if(active && !isFreePlan)
            {
                using(Pen gold=new Pen(Color.FromArgb(255,216,139),2.2f))
                using(SolidBrush light=new SolidBrush(Color.FromArgb(105,255,209,110)))
                {
                    // Match the optical center of the PLUS text row (y+64, height 42).
                    PointF[] crown={new PointF(182,y+79),new PointF(189,y+85),new PointF(194,y+75),new PointF(200,y+85),new PointF(207,y+79),new PointF(203,y+92),new PointF(186,y+92)};
                    g.FillPolygon(light,crown);g.DrawPolygon(gold,crown);g.DrawLine(gold,187,y+96,203,y+96);
                    foreach(PointF point in new[]{crown[0],crown[2],crown[4]})g.DrawEllipse(gold,point.X-1.6f,point.Y-1.6f,3.2f,3.2f);
                }
            }
            DateTime expiry=DateTime.MinValue;
            bool expiryHasTime;
            bool hasExpiry=ExpiryDateTimeValue.TryParse(a.SubscriptionExpiresOn,out expiry,out expiryHasTime);
            string planText=plan+" · "+(active?"当前账户":"已登记");
            float planX=active && !isFreePlan?220:180,planWidth=(owner.ReferenceDetailed?480:730)-planX-20,planSize=28;
            while(planSize>24 && MixedWidth(g,planText,planSize,true)>planWidth)planSize-=.5f;
            Text(g,planText,planSize,new RectangleF(planX,y+64,planWidth,42),white,true,false,false);
            if(owner.ReferenceDetailed) {
                RectangleF expiryBox=new RectangleF(480,y+64,260,44);
                string expiryText=SubscriptionDisplay.Compact(a);
                if(string.IsNullOrEmpty(expiryText)) expiryText=hasExpiry?"到期已设 · 工具":"订阅 / 邀请 / 模型";
                Text(g,expiryText,24,expiryBox,white,true,false,true);
                HitBox(expiryBox,"tools",a);
            }
            Center(g,"×",34,new RectangleF(918,y+13,38,38),false);using(Pen rim=new Pen(Color.FromArgb(215,white),1.7f))g.DrawEllipse(rim,918,y+13,38,38);HitBox(new RectangleF(912,y+7,50,50),"delete",a);
            double mainRemaining=Palette.MainRemaining(a);
            Text(g,Palette.Percent(mainRemaining),62,new RectangleF(764,y+28,162,75),white,true,false,true);
            Text(g,Palette.MainQuotaLabel(a),28,new RectangleF(742,y+91,184,40),white,true,false,true);
            var quotaRows=new List<Tuple<string,double>>();
            if(Palette.HasPrimary(a))quotaRows.Add(Tuple.Create("5 小时额度",a.PrimaryRemaining));
            if(Palette.IsPro(a) || Palette.HasSecondary(a))quotaRows.Add(Tuple.Create("周额度",a.SecondaryRemaining));
            if(Palette.IsFree(a))quotaRows.Add(Tuple.Create("月额度",Palette.HasMonthly(a)?a.MonthlyRemaining:-1));
            if(quotaRows.Count==0)
                Text(g,"官方未返回可显示的额度窗口",25,new RectangleF(84,y+143,580,43),white,true,false,false);
            else
            {
                float pitch=quotaRows.Count>=3?34:46;
                float first=quotaRows.Count==1?148:quotaRows.Count==2?117:111;
                for(int row=0;row<quotaRows.Count;row++)
                {
                    float rowY=y+first+row*pitch;
                    Text(g,quotaRows[row].Item1,quotaRows.Count>=3?25:28,new RectangleF(84,rowY,105,38),white,true,false,false);
                    Bar(g,new RectangleF(195,rowY+12,425,quotaRows.Count>=3?19:24),quotaRows[row].Item2);
                    long resetAt=quotaRows[row].Item1=="周额度"?a.SecondaryResetAt:quotaRows[row].Item1=="月额度"?a.MonthlyResetAt:a.PrimaryResetAt;
                    string exact=resetAt<=0?"官方尚未返回重置时间":DateTimeOffset.FromUnixTimeSeconds(resetAt).ToLocalTime().ToString("yyyy-MM-dd HH:mm zzz",CultureInfo.InvariantCulture);
                    resetTips.Add(Tuple.Create(new RectangleF(195,rowY,425,43),quotaRows[row].Item1+"："+Palette.Countdown(resetAt)+"\r\n"+exact+"\r\n额度以刷新结果为准"));
                    Text(g,Palette.Percent(quotaRows[row].Item2),quotaRows.Count>=3?25:28,new RectangleF(636,rowY+2,83,38),white,true,false,false);
                }
            }
            RectangleF button=new RectangleF(746,y+136,97,65);Glass(g,button,17,true);Center(g,active?"当前":"切换",28,button,true);HitBox(button,"switch",a);
            RectangleF refreshOne=new RectangleF(851,y+136,97,65);Glass(g,refreshOne,17,true);Center(g,owner.ReferenceBusy?"稍候":"刷新",28,refreshOne,true);HitBox(refreshOne,"refresh-one",a);
            string state=owner.ReferenceRefreshState(a.Id);bool planPending=a.LastError==DockContext.PlanUpdatedQuotaUnavailable;bool failed=!planPending && (state=="failed" || (!string.IsNullOrEmpty(a.LastError) && state!="success"));bool cached=Palette.HasAnyQuota(a);
            RectangleF strip=new RectangleF(68,y+222,888,60);
            using(GraphicsPath path=Round(strip,17))using(LinearGradientBrush fill=new LinearGradientBrush(strip,Color.FromArgb(175,failed?Color.FromArgb(176,74,97):look.SuccessTop),Color.FromArgb(150,failed?Color.FromArgb(128,69,99):look.SuccessBottom),0f))using(Pen rim=new Pen(Color.FromArgb(195,failed?Color.LightPink:look.Rim),1.3f)){g.FillPath(fill,path);g.DrawPath(rim,path);}
            StatusIcon(g,90,y+237,failed,30);
            string result=state=="retrying"?"正在重试…":state=="updating"?"正在更新…":state=="waiting"?"等待更新":planPending?"已更新为 "+plan+" · 额度待刷新":failed?QuotaPolicy.Caption(a.LastError)+" · "+(cached?"保留上次额度":"暂无额度数据"):(state=="success"?"更新成功 · ":"上次更新 · ")+TimeOnly(a);
            if(failed && !string.IsNullOrEmpty(a.LastError))resetTips.Add(Tuple.Create(strip,a.LastError));
            var parts=new List<string>{result};
            if(planPending)parts.Add("额度不可用 · 请稍后刷新");
            else if(failed)parts.Add(cached?"上次成功 "+TimeOnly(a):"额度未知 · 请稍后刷新");
            else
            {
                long visibleReset=Palette.VisibleResetAt(a,owner.ReferenceDetailed);
                string visibleLabel=Palette.VisibleResetLabel(a,owner.ReferenceDetailed);
                parts.Add(visibleLabel+" "+Palette.CompactCountdown(visibleReset));
                string resetExact=visibleReset<=0?"官方尚未返回重置时间":DateTimeOffset.FromUnixTimeSeconds(visibleReset).ToLocalTime().ToString("yyyy-MM-dd HH:mm zzz",CultureInfo.InvariantCulture);
                resetTips.Add(Tuple.Create(new RectangleF(390,y+224,360,56),(Palette.IsFree(a)?"月额度":Palette.WeeklyReset(a,owner.ReferenceDetailed)?"周额度":"5 小时额度")+"重置："+Palette.Countdown(visibleReset)+"\r\n"+resetExact));
                parts.Add(a.ResetCredits<0?"重置卡未知":"可重置 "+a.ResetCredits+" 次");
            }
            float fontSize=28;float[] widths;
            while(true)
            {
                using(Font f=new Font(PreviewBodyFamily??"楷体",fontSize,FontStyle.Bold,GraphicsUnit.Pixel))
                    widths=parts.Select(t=>(UseTimesKai?MixedWidth(g,t,fontSize,true):g.MeasureString(t,f,2000,StringFormat.GenericTypographic).Width)+5).ToArray();
                if(widths.Sum()+18*(parts.Count-1)<=797 || fontSize<=24)break;
                fontSize-=.5f;
            }
            float left=140,gap=parts.Count>1?Math.Max(18,(797-widths.Sum())/(parts.Count-1)):0;
            for(int i=0;i<parts.Count;i++)
            {
                Text(g,parts[i],fontSize,new RectangleF(left,y+224,widths[i],56),white,true,false,false);
                left+=widths[i];
                if(i<parts.Count-1)
                {using(Pen divider=new Pen(Color.FromArgb(165,white),1.5f))g.DrawLine(divider,left+gap/2,y+236,left+gap/2,y+269);left+=gap;}
            }
        }
        private void Detail(Graphics g,AccountMeta a)
        {
            Glass(g,new RectangleF(56,1314,912,134),23,true);
            Text(g,"账户详情",32,new RectangleF(82,1328,156,50),white,true,true,false);
            var label=new List<string>();var value=new List<string>();
            if(a!=null && Palette.HasPrimary(a)){label.Add("5 小时额度");value.Add(Palette.Percent(a.PrimaryRemaining));}
            if(a!=null && (Palette.IsPro(a) || Palette.HasSecondary(a))){label.Add("周额度");value.Add(Palette.Percent(a.SecondaryRemaining));}
            if(a!=null && Palette.IsFree(a)){label.Add("月额度");value.Add(Palette.Percent(Palette.HasMonthly(a)?a.MonthlyRemaining:-1));}
            label.Add("可重置");value.Add(a==null||a.ResetCredits<0?"未知":a.ResetCredits+" 次");
            label.Add("账号 Token");
            long tokens=a==null?-1:a.AccountLifetimeTokens;
            string token=tokens<0?"待刷新":tokens>=100000000?(tokens/100000000d).ToString("0.00")+" 亿":tokens>=10000?(tokens/10000d).ToString("0.0")+" 万":tokens.ToString("N0");
            value.Add(token);
            float metricsLeft=250,metricWidth=(708f/label.Count);
            for(int i=0;i<label.Count;i++)
            {
                float x=metricsLeft+i*metricWidth+30;
                float separator=metricsLeft+i*metricWidth;
                using(Pen p=new Pen(Color.FromArgb(175,white),1.4f))g.DrawLine(p,separator,1334,separator,1428);
                bool tokenMetric=label[i]=="账号 Token";
                Text(g,label[i],label.Count>=5?23:26,new RectangleF(x,1328,metricWidth-35,40),white,true,false,false);
                Text(g,value[i],tokenMetric?30:label.Count>=5?40:46,new RectangleF(x,1367,metricWidth-35,61),white,true,false,false);
            }
            HitBox(new RectangleF(metricsLeft+(label.Count-1)*metricWidth,1323,metricWidth,112),"tokens",null);
        }
        private void SortArrow(Graphics g,RectangleF r,bool up,bool enabled,AccountMeta account)
        {
            Glass(g,r,12,true);
            using(Pen pen=new Pen(Color.FromArgb(enabled?255:75,white),2.7f))
            {
                float cx=r.X+r.Width/2,cy=r.Y+r.Height/2;
                g.DrawLines(pen,new[]{new PointF(cx-8,cy+(up?4:-4)),new PointF(cx,cy+(up?-4:4)),new PointF(cx+8,cy+(up?4:-4))});
            }
            if(enabled)HitBox(r,up?"sort-up":"sort-down",account);
        }
        private void MoveAccount(AccountMeta account,int delta)
        {
            var list=store.Settings.Accounts;
            int current=list.FindIndex(a=>a.Id==account.Id),target=current+delta;
            if(current<0 || target<0 || target>=list.Count)return;
            var moving=list[current];list.RemoveAt(current);list.Insert(target,moving);
            try{store.Save();}
            catch(Exception ex){list.RemoveAt(target);list.Insert(current,moving);MessageBox.Show(owner,"保存排序失败："+ex.Message);return;}
            ChangePage(target/2);Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);Focus();PointF p=Logical(e.Location);
#if !NO_DESKTOP_PET
            if(e.Button==MouseButtons.Right && hits.Any(h=>h.Command=="desktop-pet" && h.Box.Contains(p))){if(!store.IsPreview)DesktopPet.MissingMenu(owner);return;}
#endif
            if(e.Button==MouseButtons.Right){Hit card=hits.LastOrDefault(h=>h.Account!=null && h.Box.Contains(p));if(card!=null)owner.ReferenceCommand("account-menu",card.Account);return;}
            if(e.Button!=MouseButtons.Left)return;
            Hit hit=hits.LastOrDefault(h=>h.Box.Contains(p));
            if(hit!=null)
            {
                if(hit.Command=="find-account" || hit.Command=="note")FindAccount(hit.Account);
                else if(hit.Command=="quota-sort"){quotaSort=(quotaSort+1)%3;pageIndex=0;locatedId="";RefreshView();}
                else if(hit.Command=="sort-up" || hit.Command=="sort-down")MoveAccount(hit.Account,hit.Command=="sort-up"?-1:1);
                else if(hit.Command=="page-prev")ChangePage(pageIndex-1);
                else if(hit.Command=="page-next")ChangePage(pageIndex+1);
                else owner.ReferenceCommand(hit.Command,hit.Account);
            }
            else if(p.Y<220)Native.BeginWindowDrag(owner.Handle);
        }
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);PointF p=Logical(e.Location);Cursor=hits.Any(h=>h.Box.Contains(p))?Cursors.Hand:Cursors.Default;var match=resetTips.LastOrDefault(t=>t.Item1.Contains(p));string next=match==null?"":match.Item2;if(next!=lastResetTip){lastResetTip=next;resetTip.SetToolTip(this,next);}}
        protected override void OnMouseLeave(EventArgs e){lastResetTip="";resetTip.SetToolTip(this,"");base.OnMouseLeave(e);}
        protected override void OnMouseWheel(MouseEventArgs e){base.OnMouseWheel(e);if(e.Delta!=0)ChangePage(pageIndex+(e.Delta<0?1:-1));}
        protected override bool IsInputKey(Keys keyData)
        {
            Keys key=keyData&Keys.KeyCode;
            if(key==Keys.PageUp || key==Keys.PageDown || key==Keys.Home || key==Keys.End)return true;
            return base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if(e.Control && e.KeyCode==Keys.F)FindAccount();
            else if(e.KeyCode==Keys.PageUp)ChangePage(pageIndex-1);
            else if(e.KeyCode==Keys.PageDown)ChangePage(pageIndex+1);
            else if(e.KeyCode==Keys.Home)ChangePage(0);
            else if(e.KeyCode==Keys.End)ChangePage(PageCount-1);
            else return;
            e.Handled=true;e.SuppressKeyPress=true;
        }
        public void SaveReferencePreview(string path)
        {
            using(Bitmap image=new Bitmap(1024,ArtHeight))using(Graphics g=Graphics.FromImage(image))
            {
                PaintCanvas(g);image.Save(path,ImageFormat.Png);
                using(Bitmap header=image.Clone(new Rectangle(0,0,1024,218),image.PixelFormat))header.Save(Path.Combine(Path.GetDirectoryName(path),"v3-header.png"),ImageFormat.Png);
                if(image.Height>1440 && PreviewBodyFamily!=null)
                {
                    using(Bitmap crop=image.Clone(new Rectangle(70,1320,884,120),image.PixelFormat))
                        crop.Save(Path.Combine(Path.GetDirectoryName(path),"font-detail.png"),ImageFormat.Png);
                }
            }
            Size previous=Size;DockStyle oldDock=Dock;Dock=DockStyle.None;
            try
            {
                Size=previous;
                using(Bitmap window=new Bitmap(Width,Height))using(Graphics graphics=Graphics.FromImage(window))
                using(PaintEventArgs paint=new PaintEventArgs(graphics,ClientRectangle))
                {
                    OnPaint(paint);
                    window.Save(Path.Combine(Path.GetDirectoryName(path),"dashboard-window.png"),ImageFormat.Png);
                }
            }
            finally{Size=previous;Dock=oldDock;}
            if(Environment.GetCommandLineArgs().Contains("--dpi-preview"))SaveDpiPreviews(Path.GetDirectoryName(path));
        }
        private void SaveDpiPreviews(string directory)
        {
            Size previous=Size;
            var measurements=new List<object>();
            DockStyle previousDock=Dock;Dock=DockStyle.None;
            try
            {
                foreach(int dpi in new[]{96,120,144,192})
                {
                    Size=DpiSupport.FitWindow(new Rectangle(0,0,3840,2160),dpi);
                    using(Bitmap image=new Bitmap(Width,Height))using(Graphics g=Graphics.FromImage(image))
                    using(PaintEventArgs paint=new PaintEventArgs(g,ClientRectangle))
                    {OnPaint(paint);image.Save(Path.Combine(directory,"dashboard-dpi-"+dpi+".png"),ImageFormat.Png);}
                    measurements.Add(new{simulated_dpi=dpi,pixel_width=Width,pixel_height=Height});
                }
                File.WriteAllText(Path.Combine(directory,"dpi-render.json"),new JavaScriptSerializer().Serialize(new{kind="physical_canvas_size_simulation_not_monitor_setting_change",renders=measurements}));
            }
            finally{Size=previous;Dock=previousDock;Invalidate();}
        }
        public bool VerifyLayout(){
            if(!store.IsPreview)return false;
            var saved=store.Settings.Accounts;int page=pageIndex,sort=quotaSort;
            try{for(int count=0;count<=5;count++){
                store.Settings.Accounts=Enumerable.Range(0,count).Select(i=>new AccountMeta{Id="v3-test-"+i,Email="test"+i+"@example.com",Plan=i%3==0?"plus":i%3==1?"pro":"free",PrimaryRemaining=70,SecondaryRemaining=40}).ToList();
                for(quotaSort=0;quotaSort<3;quotaSort++)
                for(pageIndex=0;pageIndex<PageCount;pageIndex++)using(var bitmap=new Bitmap(1024,ArtHeight))using(var g=Graphics.FromImage(bitmap)){
                    PaintCanvas(g);var bounds=new RectangleF(0,0,1024,ArtHeight);
                    if(hits.Any(h=>!bounds.Contains(h.Box)))return false;
                    if(count>0 && !hits.Any(h=>h.Command=="find-account"))return false;
                    if(count>1 && !hits.Any(h=>h.Command=="quota-sort"))return false;
                    if(quotaSort>0 && hits.Any(h=>h.Command=="sort-up" || h.Command=="sort-down"))return false;
                    var visible=VisibleOrder.Skip(pageIndex*2).Take(2).ToArray();
                    foreach(var a in visible){
                        foreach(string command in (owner.ReferenceDetailed?new[]{"tools","refresh-one","reset-credits","delete"}:new[]{"tools","refresh-one","delete"}))if(!hits.Any(h=>h.Account==a&&h.Command==command))return false;
                        if(Palette.IsPro(a)&&Meters(a).Any(m=>m.Item1.StartsWith("短")))return false;
                    }
#if NO_DESKTOP_PET
                    if(hits.Any(h=>h.Command=="desktop-pet"))return false;
#else
                    if(hits.Count(h=>h.Command=="desktop-pet")!=1)return false;
#endif
                }
            }return true;}finally{store.Settings.Accounts=saved;quotaSort=sort;pageIndex=page;Invalidate();}
        }
        public bool VerifyLegacyLayout()

        {
            if(!store.IsPreview)return false;
            var originalAccounts=store.Settings.Accounts;
            int originalPage=pageIndex;Size originalSize=Size;
            using(Bitmap image=new Bitmap(1024,1536))using(Graphics g=Graphics.FromImage(image))
            {
                try
                {
                    var fixtures=Enumerable.Range(0,5).Select(i=>new AccountMeta {Id="layout-"+i,Email=i==4?"long.email.for.layout.check@example.com":"layout"+i+"@example.com",Plan="plus",PrimaryRemaining=i==0?100:i==4?-1:70,SecondaryRemaining=82,ResetCredits=i,LastQuotaAt=DateTime.UtcNow.ToString("o"),PrimaryResetAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+5*3600,SubscriptionExpiresOn=DateTime.Today.AddDays(150).ToString("yyyy-MM-dd")}).ToList();
                    fixtures[1].SecondaryResetAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+5*86400+10*3600;
                    fixtures[2].SecondaryResetAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-60;
                    fixtures[3].Plan="free";fixtures[3].MonthlyRemaining=100;fixtures[3].HasMonthlyLimit=true;fixtures[3].MonthlyResetAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+30*86400;
                    fixtures[4].Plan="pro";fixtures[4].PrimaryRemaining=0;fixtures[4].SecondaryResetAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+4*86400;
                    RectangleF viewport=new RectangleF(48,500,928,ArtHeight-580);
                    for(int count=0;count<=5;count++)
                    {
                        store.Settings.Accounts=fixtures.Take(count).ToList();
                        int pages=PageCountFor(count);
                        if(pages!=Math.Max(1,(count+1)/2) || ClampPageFor(-2,count)!=0 || ClampPageFor(pages+2,count)!=pages-1)return false;
                        for(int page=0;page<pages;page++)
                        {
                            pageIndex=page;PaintCanvas(g);
                            foreach(AccountMeta shown in store.Settings.Accounts.Skip(page*2).Take(2))
                            {
                                // Visible reset captions must follow the available official meters,
                                // including unknown/elapsed time and Free's monthly-only display.
                                if(shown.Id=="layout-0" && !resetTips.Any(t=>t.Item2.StartsWith("周额度：时间未知")))return false;
                                if(shown.Id=="layout-1" && !resetTips.Any(t=>t.Item2.StartsWith("周额度：5天")))return false;
                                if(shown.Id=="layout-2" && !resetTips.Any(t=>t.Item2.StartsWith("周额度：已到重置时间，待刷新")))return false;
                                if(shown.Id=="layout-3" && !resetTips.Any(t=>t.Item2.StartsWith("月额度：")))return false;
                            }
                            if(store.Settings.Accounts.Skip(page*2).Take(2).Any(a=>Palette.IsPro(a)) && (!resetTips.Any(t=>t.Item2.StartsWith("周额度重置：")) || resetTips.Any(t=>t.Item2.StartsWith("5 小时额度"))))return false;
                            if(store.Settings.Accounts.Skip(page*2).Take(2).All(a=>Palette.IsFree(a)) && resetTips.Any(t=>t.Item2.StartsWith("周额度：")))return false;
                            string[] expected=store.Settings.Accounts.Skip(page*2).Take(2).Select(a=>a.Id).ToArray();
                            string[] actual=hits.Where(h=>h.Account!=null).Select(h=>h.Account.Id).Distinct().ToArray();
                            if(!expected.SequenceEqual(actual) || hits.Any(h=>h.Box.Width<=0 || h.Box.Height<=0))return false;
                            if(hits.Where(h=>h.Account!=null).Any(h=>!viewport.Contains(h.Box)))return false;
                            if(hits.Count(h=>h.Command=="refresh-one")!=expected.Length)return false;
                            foreach(Hit single in hits.Where(h=>h.Command=="refresh-one"))
                            {
                                if(single.Account==null || hits.Any(h=>h.Command!="select" && h!=single && h.Box.IntersectsWith(single.Box)))return false;
                            }
                            if(hits.Count(h=>h.Command=="select")!=expected.Length || hits.Count(h=>h.Command=="switch")!=expected.Length || hits.Count(h=>h.Command=="delete")!=expected.Length)return false;
                            if(hits.Any(h=>h.Command=="page-prev")!=(page>0) || hits.Any(h=>h.Command=="page-next")!=(page<pages-1))return false;
                            foreach(Size size in new[]{new Size(573,860),new Size(384,576),new Size(320,480),new Size(716,1075),new Size(860,1290),new Size(1146,1720)})
                            {
                                Size=size;float scaleX=CanvasScaleX,scaleY=CanvasScaleY;
                                foreach(Hit hit in hits)
                                {
                                    float cx=hit.Box.X+hit.Box.Width/2,cy=hit.Box.Y+hit.Box.Height/2;
                                    Point point=new Point((int)Math.Round(cx*scaleX),(int)Math.Round(cy*scaleY));
                                    PointF logical=Logical(point);
                                    if(Math.Abs(logical.X-cx)>2 || Math.Abs(logical.Y-cy)>2)return false;
                                    Hit mapped=hits.LastOrDefault(h=>h.Box.Contains(logical));
                                    if(mapped==null || (hit.Command!="select" && mapped!=hit))return false;
                                }
                            }
                            Hit next=hits.LastOrDefault(h=>h.Command=="page-next");
                            if(next!=null)
                            {
                                float scaleX=CanvasScaleX,scaleY=CanvasScaleY;
                                Point point=new Point((int)((next.Box.X+next.Box.Width/2)*scaleX),(int)((next.Box.Y+next.Box.Height/2)*scaleY));
                                OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0));
                                if(pageIndex!=page+1)return false;
                            }
                        }
                        OnKeyDown(new KeyEventArgs(Keys.End));if(pageIndex!=pages-1)return false;
                        OnMouseWheel(new MouseEventArgs(MouseButtons.None,0,0,0,-120));if(pageIndex!=pages-1)return false;
                        OnKeyDown(new KeyEventArgs(Keys.Home));if(pageIndex!=0)return false;
                        OnMouseWheel(new MouseEventArgs(MouseButtons.None,0,0,0,120));if(pageIndex!=0)return false;
                        OnKeyDown(new KeyEventArgs(Keys.PageDown));if(pageIndex!=Math.Min(1,pages-1))return false;
                        OnKeyDown(new KeyEventArgs(Keys.PageUp));if(pageIndex!=0)return false;
                        pageIndex=pages-1;
                        store.Settings.Accounts=fixtures.Take(Math.Max(0,count-1)).ToList();RefreshView();
                        if(pageIndex!=PageCountFor(Math.Max(0,count-1))-1)return false;
                    }
                    if(MixedWidth(g,"100%",62,true)>162)return false;
                    string[] successParts={"更新成功 · 16:14","2小时47分重置","可重置 999 次"};
                    if(successParts.Sum(t=>MixedWidth(g,t,24,true)+5)+36>797)return false;
                    string[] failureParts={"更新失败 · 保留上次额度","上次成功 16:14"};
                    if(failureParts.Sum(t=>MixedWidth(g,t,24,true)+5)+18>797)return false;
                    return true;
                }
                finally{store.Settings.Accounts=originalAccounts;pageIndex=originalPage;Size=originalSize;PaintCanvas(g);}
            }
        }
        protected override void Dispose(bool disposing){if(disposing){locationHighlight.Dispose();resetClock.Dispose();resetTip.Dispose();if(background!=null)background.Dispose();}base.Dispose(disposing);}
    }
    internal static class LocalTokenTotals
    {
        private static bool loaded;
        private static long total;
        private static int sessions,failed;
        private static bool reading;
        private static string Stamp="";
        private static string Cache {get{return Path.Combine(PortablePaths.Data,"local-token-summary.json");}}
        private static void Load()
        {
            if(loaded)return;loaded=true;
            try{var item=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Cache));total=Convert.ToInt64(item["total"]);sessions=Convert.ToInt32(item["sessions"]);Stamp=Convert.ToString(item["at"]);}catch{}
        }
        internal static string Display {get{Load();return reading?"正在读取…":sessions==0?"点击读取本地":total>=100000000?(total/100000000d).ToString("0.00")+" 亿":total>=10000?(total/10000d).ToString("0.0")+" 万":total.ToString("N0");}}
        internal static async Task RefreshAsync()
        {if(reading)return;reading=true;try{await Task.Run((Action)Read);}finally{reading=false;}}
        internal static void Read()
        {
            string root=Environment.GetEnvironmentVariable("CODEX_HOME");
            if(string.IsNullOrWhiteSpace(root))root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
            var values=new Dictionary<string,long>();failed=0;var json=new JavaScriptSerializer{MaxJsonLength=2097152};
            foreach(string folder in new[]{"sessions","archived_sessions"})
            {
                string directory=Path.Combine(root,folder);if(!Directory.Exists(directory))continue;
                foreach(string file in Directory.EnumerateFiles(directory,"*.jsonl",SearchOption.AllDirectories))
                {
                    try
                    {
                        string id=Path.GetFileName(file);long maximum=0;
                        using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                        using(var reader=new StreamReader(stream))
                        {
                            string line;while((line=reader.ReadLine())!=null)
                            {
                                if(line.Length>2097152)continue;
                                if(line.IndexOf("\"session_meta\"",StringComparison.Ordinal)>=0)
                                {try{var item=json.Deserialize<Dictionary<string,object>>(line);var payload=JsonUtil.Dict(JsonUtil.Value(item,"payload"));string found=JsonUtil.Text(payload,"id");if(found.Length>0)id=found;}catch{}continue;}
                                if(line.IndexOf("\"token_count\"",StringComparison.Ordinal)<0)continue;
                                try
                                {
                                    var item=json.Deserialize<Dictionary<string,object>>(line);var payload=JsonUtil.Dict(JsonUtil.Value(item,"payload"));
                                    if(JsonUtil.Text(payload,"type")!="token_count")continue;
                                    var info=JsonUtil.Dict(JsonUtil.Value(payload,"info"));var usage=JsonUtil.Dict(JsonUtil.Value(info,"total_token_usage"));
                                    object number=JsonUtil.Value(usage,"total_tokens");if(number!=null)maximum=Math.Max(maximum,Convert.ToInt64(number));
                                }catch{}
                            }
                        }
                        if(maximum>0){long previous;values[id]=values.TryGetValue(id,out previous)?Math.Max(previous,maximum):maximum;}
                    }catch{failed++;}
                }
            }
            total=values.Values.Sum();sessions=values.Count;Stamp=DateTime.Now.ToString("yyyy-MM-dd HH:mm");loaded=true;
            Directory.CreateDirectory(PortablePaths.Data);
            string temp=Cache+".tmp";File.WriteAllText(temp,json.Serialize(new{total=total,sessions=sessions,failed=failed,at=Stamp}));
            if(File.Exists(Cache))File.Replace(temp,Cache,null);else File.Move(temp,Cache);
        }
        internal static string Description {get{Load();return "本机记录 Token 累计："+total.ToString("N0")+"\n有用量记录的会话："+sessions+"\n未能读取的文件："+failed+"\n统计时间："+Stamp+"\n\n覆盖本机 Codex 会话记录，含缓存输入；不代表所选账号，也不含其他电脑或网页用量。按会话取累计最大值去重，未逐条相加。\n点击此区域可手动重新读取。";}}
    }
}
