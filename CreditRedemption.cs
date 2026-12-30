using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace CodexAccountDock
{
    internal sealed class RedemptionEntry
    {
        public string Time, Key, Card, Before, After, State;
        public int Count;
    }

    internal sealed class CreditSnapshot
    {
        internal int Count;
        internal double Short=-1, Week=-1;
        internal long ShortReset, WeekReset;
        internal List<ResetCreditInfo> Cards=new List<ResetCreditInfo>();
        internal HashSet<string> Redeemed=new HashSet<string>();
        internal HashSet<string> Unsettled=new HashSet<string>();
        internal string Outcome;
        internal string Stamp;
        internal static string Pct(double n){return n<0?"—":n.ToString("0.#")+"%";}
        internal string Meters {get{return "5 小时 "+Pct(Short)+"    周额度 "+Pct(Week);}}
        internal bool Plenty {get{return (Short>=0 || Week>=0) && (Short<0 || Short>=80) && (Week<0 || Week>=80);}}
        internal static CreditSnapshot Local(AccountMeta a)
        {
            return new CreditSnapshot{Count=a.ResetCredits,Short=a.PrimaryRemaining,Week=a.SecondaryRemaining,
                Stamp=a.LastQuotaAt,Cards=a.ResetCreditDetails??new List<ResetCreditInfo>()};
        }
        internal void Update(AccountMeta a)
        {
            a.PrimaryRemaining=Short;a.SecondaryRemaining=Week;
            a.PrimaryResetAt=ShortReset;a.SecondaryResetAt=WeekReset;
            a.ResetCredits=Count;a.ResetCreditDetails=Cards;a.LastQuotaAt=Stamp;a.LastError="";
        }
        internal static string Iso(long n){return n<=0?"":DateTimeOffset.FromUnixTimeSeconds(n).UtcDateTime.ToString("o",CultureInfo.InvariantCulture);}
        private static long Expiry(ResetCreditInfo c){DateTimeOffset d;return c.Date(out d)?d.ToUnixTimeSeconds():long.MaxValue;}
        internal ResetCreditInfo Pick(string id)
        {
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return Count<=0?null:Cards.Where(c=>!string.IsNullOrWhiteSpace(c.Id) && (id==null || c.Id==id) && Expiry(c)>now)
                .OrderBy(Expiry).ThenBy(c=>c.Id,StringComparer.Ordinal).FirstOrDefault();
        }
        internal bool Matches(CreditSnapshot original,string id)
        {
            return Difference(original,id)==null;
        }
        internal string Difference(CreditSnapshot original,string id)
        {
            if(original==null || string.IsNullOrWhiteSpace(id))return "尚未选定卡片";
            var c=Pick(id);var old=original.Pick(id);
            if(Unsettled.Contains(id)||Redeemed.Contains(id)||c==null||old==null)return "所选卡片已不可用";
            if(c.ExpiresAt!=old.ExpiresAt || Count!=original.Count)return "卡片数量或有效期已变化";
            if(Short!=original.Short || Week!=original.Week)return "剩余额度已变化";
            // A full window may have a moving projected reset timestamp until usage starts.
            if(Short!=100 && ShortReset!=original.ShortReset)return "5 小时额度周期已变化";
            if(Week!=100 && WeekReset!=original.WeekReset)return "周额度周期已变化";
            return null;
        }
        internal static void TestRecheck()
        {
            var before=new CreditSnapshot{Count=1,Short=100,Week=0,ShortReset=100,WeekReset=200};
            var after=new CreditSnapshot{Count=1,Short=100,Week=0,ShortReset=107,WeekReset=200};
            var expires=Iso(DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds());
            before.Cards.Add(new ResetCreditInfo{Id="fixture",ExpiresAt=expires});
            after.Cards.Add(new ResetCreditInfo{Id="fixture",ExpiresAt=expires});
            if(!after.Matches(before,"fixture"))throw new Exception("Full window drift");
            after.WeekReset++;
            if(after.Matches(before,"fixture"))throw new Exception("Non-full window drift");
            after.WeekReset--;after.Short=99;
            if(after.Matches(before,"fixture"))throw new Exception("Changed usage");
            after.Short=100;after.Count++;
            if(after.Matches(before,"fixture"))throw new Exception("Changed card count");
            after.Count--;after.Cards[0].Id="other";
            if(after.Matches(before,"fixture"))throw new Exception("Changed credit");
        }
        internal static CreditSnapshot Parse(Dictionary<string,object> result,AuthIdentity who)
        {
            if(string.IsNullOrWhiteSpace(who.AccountId)||JsonUtil.Text(result,"accountId")!=who.AccountId)
                throw new InvalidDataException("工作区未核实，已停止。");
            var summary=JsonUtil.Dict(JsonUtil.Value(result,"rateLimitResetCredits"));
            long count=JsonUtil.Long(summary,"availableCount",-1);
            if(count<0 || count>int.MaxValue)throw new InvalidDataException("未读到重置卡数量，请稍后重试。");
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var snap=new CreditSnapshot{Count=(int)count,Stamp=Iso(now)};
            var buckets=JsonUtil.Dict(JsonUtil.Value(result,"rateLimitsByLimitId"));
            var meters=JsonUtil.Dict(JsonUtil.Value(buckets,"codex"))??JsonUtil.Dict(JsonUtil.Value(result,"rateLimits"));
            foreach(string name in new[]{"primary","secondary"}){
                var meter=JsonUtil.Dict(JsonUtil.Value(meters,name));
                if(meter==null)continue;
                long minutes=JsonUtil.Long(meter,"windowDurationMins",-1);
                long used=JsonUtil.Long(meter,"usedPercent",-1);
                long reset=JsonUtil.Long(meter,"resetsAt",0);
                if(used<0 || used>100)throw new InvalidDataException("额度数据不完整。");
                if(minutes==300){snap.Short=100-used;snap.ShortReset=reset;}
                if(minutes==10080){snap.Week=100-used;snap.WeekReset=reset;}
            }
            if(snap.Short<0 && snap.Week<0)throw new InvalidDataException("没有读到可核对的额度周期。");
            var items=JsonUtil.Value(summary,"credits") as System.Collections.IEnumerable;
            if(items!=null)foreach(object obj in items){
                var item=JsonUtil.Dict(obj);
                string id=JsonUtil.Text(item,"id"),state=JsonUtil.Text(item,"status");
                if(string.IsNullOrWhiteSpace(id))continue;
                if(state=="redeemed")snap.Redeemed.Add(id);
                else if(state!="available")snap.Unsettled.Add(id);
                if(state!="available" || JsonUtil.Text(item,"resetType")!="codexRateLimits")continue;
                long expires=JsonUtil.Long(item,"expiresAt",0);
                if(JsonUtil.Value(item,"expiresAt")!=null && expires<=now)continue;
                snap.Cards.Add(new ResetCreditInfo{Id=id,ExpiresAt=Iso(expires),GrantedAt=Iso(JsonUtil.Long(item,"grantedAt",0))});
            }
            return snap;
        }
    }

    internal sealed class CreditChannel
    {
        readonly TextReader reader;
        readonly TextWriter writer;
        readonly JavaScriptSerializer codec=new JavaScriptSerializer();
        readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
        int seq;
        internal CreditChannel(TextReader input,TextWriter output){reader=input;writer=output;}
        Dictionary<string,object> Call(string method,object args)
        {
            if(clock.ElapsedMilliseconds>30000)throw new TimeoutException();
            int id=++seq;
            writer.WriteLine(codec.Serialize(new {id=id,method=method,@params=args}));
            for(;;){
                int left=30000-(int)clock.ElapsedMilliseconds;
                if(left<=0)throw new TimeoutException();
                var read=reader.ReadLineAsync();
                if(!read.Wait(left))throw new TimeoutException();
                if(read.Result==null)throw new EndOfStreamException();
                var msg=JsonUtil.Dict(codec.DeserializeObject(read.Result));
                if(JsonUtil.Value(msg,"method")!=null || JsonUtil.Long(msg,"id",-1)!=id)continue;
                var result=JsonUtil.Dict(JsonUtil.Value(msg,"result"));
                var error=JsonUtil.Dict(JsonUtil.Value(msg,"error"));
                if(result==null || error!=null){
                    // Report only the stage and a safe classification. Server errors may include account data.
                    string detail=JsonUtil.Text(error,"message");
                    long code=JsonUtil.Long(error,"code",0);
                    if(code==-32601 || detail.IndexOf("experimental",StringComparison.OrdinalIgnoreCase)>=0)
                        throw new InvalidDataException("当前 Codex CLI 不支持此核对方式，请更新后重试。");
                    if(detail.Contains("401"))throw new InvalidDataException("登录已失效，请重新登录此账号。");
                    if(detail.Contains("403"))throw new InvalidDataException("官方服务拒绝本次查询（403）。");
                    if(detail.Contains("429"))throw new InvalidDataException("查询过于频繁，请稍后再试。");
                    string stage=method=="initialize"?"初始化":method=="account/login/start"?"登录校验":
                        method=="account/read"?"账号读取":"额度读取";
                    throw new InvalidDataException("Codex CLI "+stage+"失败"+(code==0?"":"（"+code+"）")+"，未提交兑换。");
                }
                return result;
            }
        }
        internal void Login(AuthIdentity who)
        {
            Call("initialize",new {capabilities=new {experimentalApi=true},clientInfo=new {name="CodexDock",title="CodexDock",version="3.0.5"}});
            writer.WriteLine("{\"method\":\"initialized\",\"params\":{}}");
            var login=Call("account/login/start",new {type="chatgptAuthTokens",accessToken=who.AccessToken,chatgptAccountId=who.AccountId});
            if(JsonUtil.Text(login,"type")!="chatgptAuthTokens")throw new InvalidDataException("Codex CLI 登录方式不匹配，未提交兑换。");
            var result=Call("account/read",new {refreshToken=false});
            var user=JsonUtil.Dict(JsonUtil.Value(result,"account"));
            if(JsonUtil.Text(user,"type")!="chatgpt" || string.IsNullOrWhiteSpace(who.UserId) ||
                JsonUtil.Text(result,"userId")!=who.UserId ||
                !string.Equals(JsonUtil.Text(user,"email"),who.Email,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("邮箱或用户身份未核实，已停止。");
        }
        internal CreditSnapshot Exchange(AuthIdentity who,CreditSnapshot approved,RedemptionEntry entry)
        {
            Login(who);
            var fresh=CreditSnapshot.Parse(Call("account/rateLimits/read",new {excludeResetCreditDetails=false}),who);
            if(approved==null || entry==null)return fresh;
            if(!fresh.Matches(approved,entry.Card) || string.IsNullOrWhiteSpace(entry.Key)){
                fresh.Outcome="changed";return fresh;
            }
            // Never retry here. Only an explicitly confirmed request can reach this write.
            try{
                var result=Call("account/rateLimitResetCredit/consume",new {creditId=entry.Card,idempotencyKey=entry.Key});
                fresh.Outcome=JsonUtil.Text(result,"outcome");
            }catch{fresh.Outcome="unknown";}
            return fresh;
        }
    }

    internal sealed partial class DockContext
    {
        private bool redeeming;
        private CreditSnapshot QueryCard(AccountMeta a,CreditSnapshot approved,RedemptionEntry entry)
        {
            string exe=CliSetup.Find();
            if(!string.Equals(Path.GetExtension(exe),".exe",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请更新本机 Codex CLI 后重试。");
            byte[] raw=store.LoadRaw(a);
            AuthIdentity who;
            try{who=AuthCodec.Parse(raw);}finally{Array.Clear(raw,0,raw.Length);}
            if(string.IsNullOrWhiteSpace(who.AccountId)||who.StableId!=a.Id||who.AccountId!=a.AccountId||
               who.UserId!=a.UserId||who.Email!=a.Email||who.Email=="未知账号"||string.IsNullOrWhiteSpace(who.AccessToken)||
               who.ExpiresAt<=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+60)
                throw new InvalidDataException("账号信息不一致或登录已过期，请重新登录。");
            string dir=Path.Combine(Path.GetTempPath(),"CodexDock-reset-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try{
                using(var p=StartLinkServer(exe,dir)){
                    try{
                        p.StandardInput.AutoFlush=true;
                        return new CreditChannel(p.StandardOutput,p.StandardInput).Exchange(who,approved,entry);
                    }finally{
                        try{p.StandardInput.Close();if(!p.WaitForExit(1500)){p.Kill();p.WaitForExit(1500);}}catch{}
                    }
                }
            }finally{try{Directory.Delete(dir,true);}catch{}}
        }

        internal void OpenCredits(AccountMeta a,Form owner)
        {
            if(a==null || redeeming)return;
            using(var dialog=new CreditDialog(a,this,owner,store.IsPreview))dialog.ShowDialog(owner);
        }

        private static void MarkUnverified(AccountMeta a)
        {
            a.ResetCredits=-1;a.ResetCreditDetails=new List<ResetCreditInfo>();
            a.LastError="兑换后额度待核实";a.LastQuotaAt="";
            a.PrimaryRemaining=a.SecondaryRemaining=-1;a.PrimaryResetAt=a.SecondaryResetAt=0;
        }

        internal static string ResolvePending(RedemptionEntry pending,CreditSnapshot live)
        {
            if(pending==null)return "";
            if(string.IsNullOrWhiteSpace(pending.Card))return "原卡信息不完整，请核对官方记录。";
            if(live.Unsettled.Contains(pending.Card))return "原卡仍在处理中，暂不能使用其他卡。";
            if(live.Redeemed.Contains(pending.Card)){
                pending.State="已核实使用";pending.After=live.Meters;
                return "上次使用已核实，请查看记录。";
            }
            if(live.Pick(pending.Card)!=null && !string.IsNullOrWhiteSpace(pending.Key))return "";
            return "上次结果待核实。请先到官方用量页核对，再查看使用记录。";
        }

        internal void Acknowledge(CreditDialog ui,AccountMeta a,RedemptionEntry original)
        {
            if(store.IsPreview || !store.Settings.Accounts.Contains(a) || IsAccountMutationBusy(true) ||
                !a.Redemptions.Contains(original) || original.State!="待核实")return;
            if(MessageBox.Show(ui,"已在官方用量页核实这次操作已结束吗？\n\n"+a.Email+"\n"+original.Time+
                "\n\n确认只解除本机待核实状态，不会提交兑换。","核实上次结果",MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            original.State="已手动核对";
            try{store.Save();ui.Home("已记录手动核对，本次未使用重置卡。");}
            catch{original.State="待核实";ui.Home("保存失败，已保留待核实状态。");}
        }

        internal async Task CheckCredit(CreditDialog ui,AccountMeta a,bool confirm,bool readOnly=false)
        {
            if(store.IsPreview || !store.Settings.Accounts.Contains(a) || IsAccountMutationBusy(true))return;
            var approved=ui.Approved;
            if(confirm && approved==null)return;
            if(!store.Settings.NetworkConsent){
                try{if(!EnsureNetworkConsent()){ui.Home("未允许联网核对，未提交兑换。");return;}}
                catch{ui.Home("授权设置保存失败，未提交兑换。");return;}
            }
            CancelSupplement(a);
            redeeming=true;
            ui.SetWorking(confirm?"正在复核并提交，请勿重复操作…":"正在核对账号和额度，不会使用重置卡…");
            bool sent=false;
            try{
                if(a.Redemptions==null)a.Redemptions=new List<RedemptionEntry>();
                var pending=a.Redemptions.FirstOrDefault(e=>e.State=="待核实");
                if(!confirm){
                    var live=await Task.Run(()=>QueryCard(a,null,null));
                    live.Update(a);
                    string message=ResolvePending(pending,live);
                    store.Save();popup.Rebuild();
                    if(message.Length!=0){
                        ui.Home(message);
                        if(pending!=null && pending.State=="待核实" && !live.Unsettled.Contains(pending.Card) &&
                            live.Pick(pending.Card)==null && live.Cards.Count==live.Count)ui.AllowAcknowledgement(pending);
                        return;
                    }
                    if(readOnly){ui.Home(pending==null?"已更新额度和卡片信息。":"已核对原卡，请查看上次结果。");return;}
                    var card=live.Pick(pending==null?null:pending.Card);
                    if(card!=null && a.Redemptions.Any(e=>e.Card==card.Id && (e.State=="已使用" || e.State=="已核实使用"))){ui.Home("官方数据尚未同步，请稍后核对。");return;}
                    if(card==null){ui.Home(live.Count==0?"暂无可用重置卡。":"未取得可核对的卡片明细，暂不能使用。");return;}
                    ui.Preview(live,card,pending!=null);return;
                }
                string id=ui.SelectedCard;
                if(approved.Pick(id)==null || (pending!=null && (pending.Card!=id || string.IsNullOrWhiteSpace(pending.Key)))){
                    ui.Home("卡片状态已变化，请重新核对。");return;
                }
                var entry=pending??new RedemptionEntry{Time=DateTime.Now.ToString("yyyy-MM-dd HH:mm"),Key=Guid.NewGuid().ToString(),
                    Card=id,Before=approved.Meters,Count=approved.Count,State="待核实"};
                // Save the same logical attempt before submission, including across restarts.
                if(pending==null)a.Redemptions.Insert(0,entry);
                try{store.Save();}catch{if(pending==null)a.Redemptions.Remove(entry);throw;}
                CreditSnapshot checkedData;
                try{checkedData=await Task.Run(()=>QueryCard(a,approved,entry));}
                catch{
                    if(pending==null){a.Redemptions.Remove(entry);store.Save();}
                    throw;
                }
                if(checkedData.Outcome=="changed"){
                    if(pending==null)a.Redemptions.Remove(entry);
                    checkedData.Update(a);store.Save();popup.Rebuild();
                    ui.Home((checkedData.Difference(approved,id)??"操作标识无效")+"，未提交，请重新核对。");return;
                }
                sent=true;
                if(a.Redemptions.Count>30)a.Redemptions.RemoveRange(30,a.Redemptions.Count-30);
                string result;
                switch(checkedData.Outcome){
                    case "reset":case "alreadyRedeemed":entry.State="已使用";result="已使用 1 次重置卡。";break;
                    case "noCredit":entry.State="无可用卡";result="无可用重置卡。";break;
                    case "nothingToReset":entry.State="未达条件";result="当前额度不符合条件，未使用卡。";break;
                    default:entry.State="待核实";result="结果待核实，请勿重复提交。";break;
                }
                MarkUnverified(a);
                store.Save();popup.Rebuild();
                ui.SetWorking(result+" 正在刷新额度…");
                try{
                    var after=await Task.Run(()=>QueryCard(a,null,null));
                    if(entry.State=="已使用" && (after.Pick(entry.Card)!=null || after.Count>=approved.Count))
                        throw new IOException();
                    after.Update(a);entry.After=after.Meters;
                    if(entry.State=="待核实"){
                        string status=ResolvePending(entry,after);
                        if(status.Length>0)result=status;
                    }
                }catch{result+=" 刷新未完成，请稍后核对。";}
                store.Save();popup.Rebuild();
                ui.Home(result);
            }catch(InvalidDataException ex){
                ui.Home(sent?"结果待核实，请勿重复操作。":ex.Message);
            }catch(TimeoutException){
                ui.Home(sent?"结果待核实，请勿重复操作。":"读取额度超时，未提交兑换，请稍后重试。");
            }catch(UnauthorizedAccessException){
                ui.Home(sent?"结果待核实，请勿重复操作。":"本机目录访问受限，未提交兑换。");
            }catch(EndOfStreamException){
                ui.Home(sent?"结果待核实，请勿重复操作。":"Codex CLI 提前退出，未提交兑换。");
            }catch{
                ui.Home(sent?"结果或记录待核实，请勿重复提交。":"未能完成核对，本次未提交。请检查网络、登录和目录权限。");
            }finally{redeeming=false;ui.EndWorking();}
        }
    }

    internal sealed class CreditDialog : Form
    {
        readonly AccountMeta account;
        readonly DockContext context;
        readonly float scale;
        readonly bool demo;
        const int FooterButtonWidth=226;
        readonly Button action,back,previous,next,close,refresh;
        readonly Timer clock=new Timer{Interval=1000};
        bool history,working,retry,armed;
        int offset;
        RedemptionEntry acknowledgement;
        bool CanAcknowledge {get{return history && acknowledgement!=null && offset<Log.Count && Log[offset]==acknowledgement;}}
        internal void AllowAcknowledgement(RedemptionEntry entry){acknowledgement=entry;Render();}
        string status="";
        readonly Timer delay=new Timer{Interval=900};
        internal CreditSnapshot Approved {get;private set;}
        internal string SelectedCard {get;private set;}
        List<RedemptionEntry> Log {get{return account.Redemptions??new List<RedemptionEntry>();}}
        List<ResetCreditInfo> Cards {get{return (account.ResetCreditDetails??new List<ResetCreditInfo>()).OrderBy(c=>{DateTimeOffset d;return c.Date(out d)?d:DateTimeOffset.MaxValue;}).ToList();}}
        int Pages {get{return Math.Max(1,history?Log.Count:(Cards.Count+1)/2);}}
        bool Pending {get{return Log.Any(e=>e.State=="待核实");}}
        internal CreditDialog(AccountMeta a,DockContext ctx,Form owner,bool preview)
        {
            account=a;context=ctx;demo=preview;
            var area=Screen.FromControl(owner).WorkingArea;
            scale=Math.Min(DpiSupport.DpiForWindow(owner.Handle)/96f,Math.Min((area.Width-16)/516f,(area.Height-16)/482f));
            scale=Math.Max(.35f,scale);
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;DoubleBuffered=true;ShowInTaskbar=false;
            ClientSize=new Size(S(516),S(482));Text="重置卡";KeyPreview=true;
            using(var path=ReferenceGlass.Round(ClientRectangle,ReferenceGlass.WindowRadius(ClientSize)))Region=new Region(path);
            refresh=Make("刷新",346,22,90,36,false);
            refresh.Click+=async delegate{if(!working && Approved==null && context!=null && !demo)await context.CheckCredit(this,a,false,true);};
            clock.Tick+=delegate{
                if(working || history || IsDisposed)return;
                if(Approved!=null){
                    if(Approved.Pick(SelectedCard)==null)Home("所选卡已到期，请重新核对。");
                    return;
                }
                if(visibleExpiry==ExpiryKey())return;
                dirty=true;Invalidate();
            };
            Shown+=delegate{clock.Start();};
            close=Make("×",450,22,42,36,false);
            previous=Make("‹",350,192,40,32,false);next=Make("›",450,192,40,32,false);
            back=Make("使用记录",24,410,FooterButtonWidth,48,false);action=Make("核对额度  ›",266,410,FooterButtonWidth,48,true);
            close.Click+=delegate{if(!working)Close();};
            previous.Click+=delegate{Turn(-1);};next.Click+=delegate{Turn(1);};
            back.Click+=delegate{
                if(working)return;
                if(Approved!=null){Home("已取消，未提交兑换。");return;}
                history=!history;offset=0;Render();
            };
            action.Click+=async delegate{
                if(working || demo || context==null || (Approved!=null && !armed))return;
                if(history){if(CanAcknowledge)context.Acknowledge(this,a,acknowledgement);return;}
                await context.CheckCredit(this,a,Approved!=null);
            };
            delay.Tick+=delegate{delay.Stop();armed=true;Render();};
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(working && e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
            KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.KeyCode==Keys.Escape && !working){if(Approved!=null)Home("已取消，未提交兑换。");else Close();e.Handled=true;}
            };
            MouseWheel+=delegate(object sender,MouseEventArgs e){Turn(e.Delta<0?1:-1);};
            Home("");
        }
        protected override void Dispose(bool disposing){if(disposing){clock.Dispose();delay.Dispose();if(frame!=null){frame.Dispose();frame=null;}}base.Dispose(disposing);}
        int S(int v){return (int)Math.Round(v*scale);}
        Button Make(string text,int x,int y,int w,int h,bool primary)
        {
            var b=new GlassAction(primary){Text=text,Bounds=new Rectangle(S(x),S(y),S(w),S(h))};
            Controls.Add(b);return b;
        }
        sealed class GlassAction:Button
        {
            readonly bool emphasis;
            bool hot;
            internal GlassAction(bool strong)
            {
                emphasis=strong;FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;
                SetStyle(ControlStyles.UserPaint|ControlStyles.Opaque|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);

            }
            protected override void OnMouseEnter(EventArgs e){hot=true;Invalidate();base.OnMouseEnter(e);}
            protected override void OnMouseLeave(EventArgs e){hot=false;Invalidate();base.OnMouseLeave(e);}
            protected override void OnPaint(PaintEventArgs e)
            {
                var g=e.Graphics;
                var dialog=Parent as CreditDialog;
                if(dialog!=null)dialog.DrawFrame(g,Left,Top);
                else g.Clear(ThemeVisual.Current.PanelBottom);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                var r=new RectangleF(1,1,Width-3,Height-3);
                using(var path=ReferenceGlass.Round(r,Height*.38f)){
                    var theme=ThemeVisual.Current;
                    using(var fill=new LinearGradientBrush(r,emphasis && Enabled?theme.ButtonTop:theme.PanelTop,theme.ButtonBottom,90f))g.FillPath(fill,path);
                    if(hot && Enabled)using(var tint=new SolidBrush(Color.FromArgb(35,Color.White)))g.FillPath(tint,path);
                    using(var edge=new Pen(Color.FromArgb(Enabled?225:90,Color.White),Focused&&ShowFocusCues?2f:1f))g.DrawPath(edge,path);
                }
                float pixels=Height*(Text.Length<2?.64f:.38f);
                AppTypography.Draw(g,Text,pixels,FontStyle.Bold,r,Enabled?Color.White:Color.FromArgb(177,Color.White),
                    StringAlignment.Center,true,"华文楷体");
            }
        }
        void Turn(int n){
            if(Approved!=null||working)return;
            int page=Math.Max(0,Math.Min(Pages-1,offset+n));
            if(offset==page)return;
            offset=page;Render();
        }
        internal void SetWorking(string message){delay.Stop();working=true;status=message;Render();}
        internal void EndWorking(){working=false;Render();if(Approved!=null)back.Focus();}
        internal void Home(string message)
        {
            delay.Stop();acknowledgement=null;Approved=null;SelectedCard=null;history=false;retry=false;offset=0;armed=false;status=message;Render();
        }
        internal void Preview(CreditSnapshot snapshot,ResetCreditInfo card,bool again)
        {
            history=false;Approved=snapshot;SelectedCard=card.Id;retry=again;armed=false;
            status=again?"仅重试上次操作，沿用同一张卡和请求编号。":"确认后立即使用 1 次，提交后无法撤销。";
            Render();delay.Start();
        }
        void Render()
        {
            if(IsDisposed)return;
            bool confirm=Approved!=null;
            previous.Visible=next.Visible=!confirm && Pages>1;
            previous.Enabled=!working && offset>0;next.Enabled=!working && offset+1<Pages;
            close.Enabled=back.Enabled=!working;
            refresh.Visible=!confirm && !history;refresh.Enabled=!working && !demo;
            back.Text=confirm?"取消":history?"返回":"使用记录";
            action.Visible=!history || CanAcknowledge;
            if(history && !CanAcknowledge)back.SetBounds(S(24),S(410),S(468),S(48));
            else back.SetBounds(S(24),S(410),S(FooterButtonWidth),S(48));
            action.Text=CanAcknowledge?"我已在官方核对":working?"正在核对…":confirm?(retry?"确认重试原操作":"确认使用 1 次"):Pending?"核对上次结果  ›":account.ResetCredits==0?"刷新可用次数":"核对额度  ›";
            action.Enabled=!working && !demo && (!confirm || armed);
            dirty=true;Invalidate(true);
        }
        static string LocalTime(string value)
        {
            DateTimeOffset date;return DateTimeOffset.TryParse(value,out date)?date.ToLocalTime().ToString("MM-dd HH:mm"):"未查询";
        }
        static void Line(Graphics g,string text,int x,int y,int width,int height,float size,Color color,StringAlignment align=StringAlignment.Near)
        {
            AppTypography.Draw(g,text,size,FontStyle.Bold,new RectangleF(x,y,width,height),color,align,true,"华文楷体");
        }
        // Share the exact underlying pixels with child buttons, including hover and focus repaints.
        Bitmap frame;
        bool dirty=true;
        string visibleExpiry;
        string ExpiryKey()
        {
            return string.Join("|",Cards.Skip(offset*2).Take(2).Select(c=>c.Summary()+":"+c.Stage(DateTimeOffset.UtcNow)));
        }
        void DrawFrame(Graphics graphics,int left,int top)
        {
            if(frame==null || frame.Size!=ClientSize){
                if(frame!=null)frame.Dispose();
                frame=new Bitmap(ClientSize.Width,ClientSize.Height);
                dirty=true;
            }
            if(dirty){
                if(!history && Approved==null)visibleExpiry=ExpiryKey();
                using(var g=Graphics.FromImage(frame))PaintFrame(g);
                dirty=false;
            }
            graphics.DrawImageUnscaled(frame,-left,-top);
        }
        protected override void OnPaintBackground(PaintEventArgs e){DrawFrame(e.Graphics,0,0);}
        void PaintFrame(Graphics g)
        {
            var state=g.Save();
            GlassBackdrop.DrawReferenceBackground(g,ClientRectangle,false);
            g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;
            Color white=Color.White,warm=Color.FromArgb(255,224,148);
            Color bottom=ThemeVisual.Current.PanelBottom;
            using(var wash=new SolidBrush(Color.FromArgb(164,bottom)))g.FillRectangle(wash,0,0,516,482);
            ReferenceGlass.DrawOverview(g,new RectangleF(15,76,486,102));
            ReferenceGlass.DrawOverview(g,new RectangleF(15,183,486,164));
            var a=Approved??CreditSnapshot.Local(account);
            Line(g,history?"使用记录":Approved!=null?"确认使用重置卡":"重置卡",27,15,410,50,28,white);
            string workspace=account.AccountId??"";
            AppTypography.Draw(g,account.Email,21,FontStyle.Bold,new RectangleF(32,82,workspace.Length==0?452:310,33),white,StringAlignment.Near,true,"华文楷体",true);
            if(workspace.Length>0)Line(g,"工作区 · "+workspace.Substring(Math.Max(0,workspace.Length-6)),343,82,141,33,16,white,StringAlignment.Far);
            Line(g,"可用 "+(a.Count<0?"待核对":a.Count+" 次"),32,115,122,28,18,white);
            Line(g,"5 小时 "+CreditSnapshot.Pct(a.Short),161,115,167,28,18,white,StringAlignment.Center);
            Line(g,"周额度 "+CreditSnapshot.Pct(a.Week),337,115,147,28,18,white,StringAlignment.Far);
            Line(g,(Approved!=null?"实时核对  ":"上次查询  ")+LocalTime(a.Stamp)+"   ·   本机时间",32,143,452,28,16,white);
            string hint=status;
            if(Approved!=null){
                var c=Approved.Pick(SelectedCard);
                Line(g,retry?"核对上次操作":"本次使用  ·  优先使用临期卡",30,193,448,32,19,white);
                Line(g,c==null?"此卡已到期，请取消重新核对":"到期  "+c.LocalExpiry(),30,230,453,31,18,warm);
                Line(g,c==null?"":"发放  "+LocalTime(c.GrantedAt),30,262,453,30,17,white);
                Line(g,a.Plenty?"当前剩余额度较多，建议稍后再用。":"可重置的额度范围以官方结果为准。",30,301,454,31,17,a.Plenty?warm:white);
            }else{
                if(Pages>1)Line(g,(offset+1)+"/"+Pages,391,191,58,33,16,white,StringAlignment.Center);
                if(history){
                    Line(g,"本机记录",30,193,310,32,20,white);
                    if(Log.Count==0)Line(g,"还没有使用记录",30,248,453,35,18,white);
                    else{
                        var log=Log[offset];
                        Line(g,log.Time+"   "+log.State,30,229,453,32,18,warm);
                        Line(g,"使用前   "+log.Before,30,264,453,30,17,white);
                        Line(g,"使用后   "+(log.After??"待核实"),30,299,453,30,17,white);
                    }
                    hint=CanAcknowledge?"仅在官方确认操作已结束后解除锁定。":"仅保留此账号最近 30 条记录。";
                }else{
                    Line(g,"有效期",30,193,310,32,20,white);
                    int y=228;
                    var cards=Cards;
                    if(cards.Count==0)Line(g,a.Count==0?"暂无可用重置卡":"请先核对可用次数与有效期",30,250,453,32,18,white);
                    foreach(var c in cards.Skip(offset*2).Take(2)){
                        int urgency=c.Stage(DateTimeOffset.UtcNow);
                        var ink=urgency==1?Color.FromArgb(255,186,193):urgency>0?warm:white;
                        Line(g,c.Summary()+"  ·  "+c.LocalExpiry(),30,y,455,30,17,ink);
                        Line(g,"发放  "+LocalTime(c.GrantedAt),30,y+27,451,24,15,white);y+=55;
                    }
                    if(hint=="")hint=Pending?"上次结果待核实，暂不使用其他卡。":"到期前 3 天、1 天和 1 小时提醒。核对不会扣卡。";
                }
            }
            Color hintColor=Pending||Approved!=null?warm:white;
            if(hint.Length<=28)Line(g,hint,25,349,466,57,16,hintColor);
            else{
                int split=hint.LastIndexOfAny(new[]{'，','。',' '},26);
                if(split<12)split=23;
                Line(g,hint.Substring(0,split+1),25,352,466,25,16,hintColor);
                Line(g,hint.Substring(split+1),25,377,466,25,16,hintColor);
            }
            g.Restore(state);ReferenceGlass.DrawWindowRim(g,ClientSize);
        }
    }
}
