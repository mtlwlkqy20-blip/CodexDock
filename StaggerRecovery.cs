using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace CodexAccountDock
{
    internal static partial class StaggerPlan
    {
        // Only an explicit CLI rejection is eligible. A lost reply is never permission to resend.
        private static bool QuotaRejected(PlanEvent e)
        {
            return e!=null && e.Status=="failed" && !IsAuthorizationFailure(e.Detail) &&
                Regex.IsMatch(e.Detail??"", @"\busage limit\b|usage_limit_reached", RegexOptions.IgnoreCase);
        }

        private static bool RecoveryTime(PlanEvent e, out DateTimeOffset recovery)
        {
            recovery=default(DateTimeOffset);
            DateTimeOffset when;
            if(!QuotaRejected(e) || !DateTimeOffset.TryParse(e.ScheduledAt,CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,out when))return false;
            // The CLI formats times in the host's local timezone. Convert once to the plan timezone.
            var match=Regex.Match(e.Detail??"", @"\btry again at\s+(?:(?<date>[A-Za-z]+ \d{1,2})(?:st|nd|rd|th)?,?\s+(?<year>\d{4})\s+)?(?<time>\d{1,2}:\d{2}\s*[AP]M)\b",RegexOptions.IgnoreCase);
            if(!match.Success)return false;
            var local=when.ToLocalTime();
            string date=match.Groups["date"].Success ? match.Groups["date"].Value+" "+match.Groups["year"].Value :
                local.ToString("MMM d yyyy",CultureInfo.InvariantCulture);
            DateTime parsed;
            if(!DateTime.TryParseExact(date+" "+match.Groups["time"].Value,
                new[]{"MMM d yyyy h:mm tt","MMMM d yyyy h:mm tt","MMM d yyyy h:mmtt","MMMM d yyyy h:mmtt"},
                CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out parsed))return false;
            if(!match.Groups["date"].Success && parsed<local.DateTime)parsed=parsed.AddDays(1);
            if(TimeZoneInfo.Local.IsInvalidTime(parsed) || TimeZoneInfo.Local.IsAmbiguousTime(parsed))return false;
            recovery=Planner.Taiwan(new DateTimeOffset(parsed,TimeZoneInfo.Local.GetUtcOffset(parsed)));
            return recovery>=when;
        }

        private static string RecoveryHint(PlanEvent e)
        {
            DateTimeOffset reset;
            return RecoveryTime(e,out reset) ? "额度不足，预计 "+reset.ToString("MM月dd日 HH:mm")+" 恢复（台湾时间）。" :
                "额度不足，未能确定恢复时间。请先刷新额度。";
        }

        // Scheduling a replacement is opt-in and bound to one occurrence. Keep the original
        // rejection in Events. Completion, timeout and restart use the ordinary claim ledger.
        private static class Recovery
        {
            internal static string Key(PlanOccurrence item)
            {return OccurrenceKey(item.AccountId,item.When);}

            internal static List<PlanOccurrence> Apply(PlanSettings plan,List<PlanOccurrence> items)
            {
                if(plan.Events==null || plan.Events.Count==0)return items;
                foreach(var item in items)
                {
                    string key=Key(item);
                    // Preserve the result across pause / re-enable, even when pending changes were cleared.
                    var claimed=plan.Events.LastOrDefault(ev=>ev.OriginalKey==key && ev.AccountId==item.AccountId);
                    string text;
                    if(claimed!=null)text=claimed.ScheduledAt;
                    else if(plan.Deferrals==null || !plan.Deferrals.TryGetValue(key,out text))continue;
                    var e=plan.Events.LastOrDefault(x=>EventMatchesOccurrence(x,item));
                    DateTimeOffset when,reset;
                    if(!RecoveryTime(e,out reset) ||
                        !DateTimeOffset.TryParseExact(text,"o",CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out when) ||
                        when.Offset!=item.When.Offset || when.Date!=item.When.Date || when<=item.When || when<reset)continue;
                    item.OriginalTime=item.When;
                    item.When=when;
                }
                return items;
            }

            internal static string Set(PlanSettings plan,PlanOccurrence item,DateTimeOffset at,DateTimeOffset now,bool commit)
            {
                if(plan==null || !plan.Enabled || item.OriginalTime.HasValue)return "计划已变化，请重新查看。";
                var slots=Planner.Build(plan,now);
                var original=slots.FirstOrDefault(x=>x.AccountId==item.AccountId && x.When==item.When && x.Message==item.Message);
                if(original==null || original.Slot!=item.Slot)return "时间或内容已变化，请重新查看。";
                DateTimeOffset reset;
                var rejected=plan.Events.LastOrDefault(e=>EventMatchesOccurrence(e,original));
                if(!RecoveryTime(rejected,out reset))return "没有明确的额度恢复时间，本次不安排延后。";
                if(plan.Events.Any(e=>e.OriginalKey==Key(item)))return "这次延后已有执行记录，不会重复安排。";
                if(plan.Deferrals!=null && plan.Deferrals.ContainsKey(Key(item)))return "这次发送已安排延后。";
                if(at<=now || at<=item.When || at<reset || at.Offset!=now.Offset || at.Second!=0)
                    return "请选择恢复后的未来时间。";
                var end=new DateTimeOffset(item.When.Date,item.When.Offset).AddMinutes(plan.CutoffMinutes);
                if(at.Date!=item.When.Date || at.Date!=now.Date || at>end)
                    return "请在当天停止时间前安排，跨天不补发。";
                var next=slots.Where(x=>x.Slot>item.Slot).OrderBy(x=>x.RoundStart).FirstOrDefault();
                if(next!=null && at>=next.RoundStart)return "已经接近下一轮，请保留原计划。";
                if(plan.Events.Any(e=>e.AccountId==item.AccountId && SameOccurrenceTime(e.ScheduledAt,at)))
                    return "该时间已有执行记录，不会重复发送。";
                foreach(var other in Apply(plan,slots))
                {
                    if(other==original)continue;
                    if(Math.Abs((at-other.When).TotalMinutes)<plan.IntervalMinutes)
                        return "请与其他发送时间至少间隔 "+plan.IntervalMinutes+" 分钟。";
                }
                if(commit)
                {
                    if(plan.Deferrals==null)plan.Deferrals=new Dictionary<string,string>();
                    plan.Deferrals[Key(item)]=at.ToString("o",CultureInfo.InvariantCulture);
                }
                return "";
            }

            internal static bool Cancel(PlanSettings plan,PlanOccurrence item,DateTimeOffset now)
            {
                if(!item.OriginalTime.HasValue || item.When<=now || plan.Deferrals==null ||
                    plan.Events.Any(e=>EventMatchesOccurrence(e,item)))return false;
                var key=OccurrenceKey(item.AccountId,item.OriginalTime.Value);
                string saved;
                return plan.Deferrals.TryGetValue(key,out saved) && SameOccurrenceTime(saved,item.When) && plan.Deferrals.Remove(key);
            }

            internal static bool Pending(PlanSettings plan,DateTimeOffset now)
            {
                if(plan.Deferrals==null || plan.Deferrals.Count==0)return false;
                return Apply(plan,Planner.Build(plan,now)).Any(item=>item.OriginalTime.HasValue &&
                    item.When.AddMinutes(2)>=now && !plan.Events.Any(e=>EventMatchesOccurrence(e,item)));
            }

            internal static bool Suggest(PlanSettings plan,PlanOccurrence original,DateTimeOffset reset,
                DateTimeOffset now,out DateTimeOffset at)
            {
                at=reset.AddMinutes(5);
                if(now.Date!=original.When.Date || at.Date!=now.Date || !plan.Enabled)return false;
                if(at<=now.AddMinutes(1))at=new DateTimeOffset(now.Year,now.Month,now.Day,now.Hour,now.Minute,0,now.Offset).AddMinutes(2);
                var other=Apply(plan,Planner.Build(plan,now)).OrderBy(x=>x.When);
                foreach(var x in other)
                    if((x.AccountId!=original.AccountId || x.When!=original.When) &&
                        Math.Abs((at-x.When).TotalMinutes)<plan.IntervalMinutes)at=x.When.AddMinutes(plan.IntervalMinutes);
                return Set(plan,original,at,now,false)=="";
            }
        }

        private sealed class RecoveryEntry
        {
            internal PlanOccurrence Item;
            internal PlanEvent Event;
        }

        private sealed partial class PlanWindow
        {
            private DateTimeOffset? diagnosticTime;
            private DateTimeOffset RecoveryNow()
            {
                return storage is MemoryPlanStorage && diagnosticTime.HasValue ? diagnosticTime.Value :
                    Planner.Taiwan(DateTimeOffset.UtcNow);
            }

            private void DiagnosticRecoveryDialog(MemoryPlanStorage memory,PlanOccurrence first,string theme)
            {
                var limited=new PlanEvent { AccountId=first.AccountId,Key=Recovery.Key(first),
                    ScheduledAt=first.When.ToString("o"),Status="failed",Detail="ERROR: usage limit. Try again at "+
                        first.When.AddHours(1).ToLocalTime().ToString("h:mm tt",CultureInfo.InvariantCulture) };
                memory.Value.Events.Add(limited);
                diagnosticTime=first.When.AddMinutes(1);
                DiagnosticPreviewPage(0);
                try
                {
                    foreach(bool cancel in new[]{false,true})
                    {
                        Assert(previewStates[0].Text==(cancel?"已延后 ›":"额度不足 ›"),"quota recovery preview state");
                        bool clicked=false;
                        BeginInvoke(new Action(delegate{
                            var dialog=OwnedForms.Single();
                            var panel=dialog.Controls.OfType<Panel>().FirstOrDefault();
                            var button=panel==null?null:panel.Controls.OfType<Button>().FirstOrDefault(b=>b.Text==(cancel?"取消本次延后":"确认延后一次"));
                            if(button==null){dialog.Close();return;}
                            var box=dialog.Controls.OfType<PairedTextBox>().Single();
                            box.FlushFormattingForDiagnostic();
                            SaveUiShot(dialog,(cancel?"stagger-cancel-":"stagger-defer-")+theme+".png");
                            clicked=panel.ClientRectangle.Contains(button.Bounds) && box.Bottom<=panel.Top;
                            button.PerformClick();
                        }));
                        ShowRecovery((RecoveryEntry)previewCards[0].Tag);
                        Assert(clicked && (memory.Value.Deferrals.Count==(cancel?0:1)),"schedule / cancel a single occurrence");
                    }
                }
                finally{memory.Value.Events.Remove(limited); diagnosticTime=null;}
            }

            private void ShowRecovery(RecoveryEntry entry)
            {
                var item=entry.Item;
                var now=RecoveryNow();
                var current=storage.Load();
                var meta=store.Settings.Accounts.FirstOrDefault(a=>a.Id==item.AccountId);
                if(meta==null || current==null){RefreshSchedulePreview();return;}
                bool cancel=item.OriginalTime.HasValue;
                DateTimeOffset target=item.When,reset;
                bool canSet=cancel ? target>now && current.Enabled :
                    RecoveryTime(entry.Event,out reset) && Recovery.Suggest(current,item,reset,now,out target);
                string title=cancel?"已延后一次":"本次额度不足";
                string info=cancel?"仅此账号延至 "+target.ToString("MM月dd日 HH:mm")+"（台湾时间）。":
                    RecoveryHint(entry.Event);
                using(var dialog=new PlanDialog {
                    Text=title,StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,
                    ClientSize=new Size(456,canSet && !cancel?288:234),MinimumSize=new Size(350,230),
                    Padding=new Padding(16),BackColor=ThemeVisual.Current.PanelBottom
                })
                {
                    var panel=new Panel {Dock=DockStyle.Bottom,Height=canSet && !cancel?94:44,Width=dialog.ClientSize.Width-dialog.Padding.Horizontal};
                    var close=ActionButton("关闭",150);
                    close.SetBounds(0,panel.Height-40,canSet?(panel.Width-12)/2:panel.Width,38);
                    close.DialogResult=DialogResult.Cancel;
                    panel.Controls.Add(close);
                    dialog.CancelButton=close;
                    var text=new PairedTextBox(16,true){ReadOnly=true,Multiline=true,WordWrap=true,DetectUrls=false,
                        ScrollBars=RichTextBoxScrollBars.Vertical,Dock=DockStyle.Fill,ForeColor=Color.White,
                        BackColor=ThemeVisual.Current.PanelBottom,BorderStyle=BorderStyle.None};
                    text.Text=meta.Email+"\r\n原计划  "+(item.OriginalTime??item.When).ToString("MM月dd日 HH:mm")+
                        "\r\n"+info+"\r\n"+(canSet ?
                        "后续轮次时间不变，发送会占用额度。\r\n暂停或重新启用会取消待执行的延后。\r\n发送内容  "+item.Message :
                        "没有合适的延后时段，保留原计划，不会自动补发。");
                    if(canSet)
                    {
                        var time=TimePicker();
                        time.Value=target.DateTime;
                        time.SetBounds(0,0,174,38);
                        if(!cancel)
                        {
                            var caption=KaiLabel("台湾时间 · 仅本次",14,true);
                            caption.SetBounds(184,2,212,32);
                            panel.Controls.AddRange(new Control[]{time,caption});
                        }
                        else time.Dispose();
                        var ok=ActionButton(cancel?"取消本次延后":"确认延后一次",160);
                        ok.SetBounds(panel.Width-close.Width,panel.Height-40,close.Width,38);
                        panel.Resize+=delegate{
                            close.Width=(panel.Width-12)/2;
                            ok.SetBounds(panel.Width-close.Width,panel.Height-40,close.Width,38);
                        };
                        panel.Controls.Add(ok);
                        ok.Click+=delegate{
                            string error="";
                            try
                            {
                                storage.Update(delegate(PlanSettings latest){
                                    var stamp=RecoveryNow();
                                    if(cancel)
                                    {
                                        if(!Recovery.Cancel(latest,item,stamp))error="计划已变化，请重新查看。";
                                    }
                                    else
                                    {
                                        var chosen=new DateTimeOffset(item.When.Date.AddHours(time.Value.Hour).AddMinutes(time.Value.Minute),item.When.Offset);
                                        error=Recovery.Set(latest,item,chosen,stamp,true);
                                    }
                                    return latest;
                                });
                            }
                            catch{error="未能保存，请检查本机目录后重新查看。";}
                            if(error!=""){MessageBox.Show(dialog,error,title);return;}
                            previewSnapshot=null;
                            if(planEngine!=null)planEngine.Reload();
                            dialog.DialogResult=DialogResult.OK;
                        };
                    }
                    else close.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom;
                    dialog.Controls.Add(text);
                    dialog.Controls.Add(panel);
                    dialog.ShowDialog(this);
                }
                RefreshSchedulePreview();
            }
        }

        private static void VerifyRecovery()
        {
            var day=new DateTimeOffset(2026,12,30,5,20,0,TimeSpan.FromHours(8));
            var plan=new PlanSettings {Enabled=true,DailyRepeat=true,FiveHourRounds=true,StartMinutes=320,
                CutoffMinutes=1350,IntervalMinutes=30,PlanDate="2026-12-01",CutoffDate="2027-01-01",UniformMessage=true,CommonMessage="sample"};
            plan.Accounts.Add(new PlanAccount{Id="sample",Selected=true});
            plan.Accounts.Add(new PlanAccount{Id="sample2",Selected=true});
            var first=Planner.Build(plan,day).First();
            var limited=new PlanEvent{AccountId=first.AccountId,ScheduledAt=day.ToString("o"),Key=Recovery.Key(first),
                Status="failed",Detail="ERROR: You've hit your usage limit. Try again at "+
                    day.AddMinutes(192).ToLocalTime().ToString("h:mm tt",CultureInfo.InvariantCulture)};
            plan.Events.Add(limited);
            DateTimeOffset reset,at;
            Assert(RecoveryTime(limited,out reset) && reset==day.AddMinutes(192),"CLI local recovery time");
            string original=limited.Detail;
            var later=day.AddDays(2).ToLocalTime();
            limited.Detail="usage limit / try again at "+later.ToString("MMM d",CultureInfo.InvariantCulture)+"th, "+later.ToString("yyyy h:mm tt",CultureInfo.InvariantCulture);
            Assert(RecoveryTime(limited,out at) && at==later,"dated usage reset");
            Assert(!Recovery.Suggest(plan,first,at,day,out reset),"no cross-day recovery");
            limited.Detail="usage limit, no recovery supplied";
            Assert(!RecoveryTime(limited,out at),"undated unknown");
            limited.Detail=original;
            limited.Status="unknown";
            Assert(!RecoveryTime(limited,out at),"uncertain result must never be rescheduled");
            limited.Status="failed";
            Assert(RecoveryTime(limited,out reset) && Recovery.Suggest(plan,first,reset,day,out at),"suggest once");
            Assert(!Recovery.Pending(plan,day),"suggestion is read only");
            Assert(Recovery.Set(plan,first,day.AddMinutes(5),day,true)!="","reject too early");
            Assert(Recovery.Set(plan,first,day.AddMinutes(305),day,true)!="","do not overlap next round");
            at=day.AddMinutes(197);
            Assert(Recovery.Set(plan,first,at,day,true)=="","explicit deferral");
            Assert(Recovery.Set(plan,first,at,day,true)!="","no double confirmation");
            var moved=Recovery.Apply(plan,Planner.Build(plan,day));
            Assert(moved[0].When==at && moved[1].When==day.AddMinutes(30) && moved[2].When==day.AddMinutes(305),"other accounts and rounds unchanged");
            Assert(Recovery.Cancel(plan,moved[0],day) && !Recovery.Pending(plan,day),"cancel deferred occurrence");
            Assert(Recovery.Set(plan,first,at,day,true)=="","re-confirm after cancel");
            var memory=new MemoryPlanStorage(plan);
            var sender=new FakeSender();
            var clock=new FakeClock(day.AddSeconds(40));
            using(var engine=new PlanEngine(null,clock,sender,memory))
            {
                engine.EvaluateAsync().Wait();
                Assert(sender.Count==0,"no early dispatch");
                clock.NowValue=at.AddSeconds(2);
                engine.EvaluateAsync().Wait();engine.EvaluateAsync().Wait();
                Assert(sender.Count==1 && plan.Events.Any(e=>e.Status=="success" && SameOccurrenceTime(e.ScheduledAt,at)) &&
                    plan.Events.Contains(limited),"one replacement, original failure retained");
                Assert(!Recovery.Cancel(plan,moved[0],at.AddSeconds(3)),"never cancel sent occurrence");
                memory.SaveConfiguration(plan);
                var completed=plan.Events.Single(e=>e.OriginalKey==Recovery.Key(first));
                completed.Status="unknown";
                Assert(Recovery.Set(plan,first,at.AddMinutes(20),at.AddMinutes(1),true)!="" &&
                    Recovery.Apply(plan,Planner.Build(plan,day)).First().When==at,"no replay after re-enable");
                completed.Key=OccurrenceKey(first.AccountId,day.AddMinutes(300));
                completed.ScheduledAt=day.AddMinutes(300).ToString("o");
                Assert(Planner.Build(plan,day)[2].When==day.AddMinutes(305),"deferred send must not consume a legacy slot");
            }
        }
    }
}
