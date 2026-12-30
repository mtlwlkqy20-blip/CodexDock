using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace CodexAccountDock
{
    internal sealed class QuotaHttpError : HttpRequestException
    {
        internal readonly int Status;
        internal readonly bool RetryAfter;
        internal QuotaHttpError(int status,bool retryAfter) : base("HTTP "+status)
        { Status=status; RetryAfter=retryAfter; }
    }

    internal static class QuotaPolicy
    {
        internal static string Classify(Exception ex)
        {
            if(ex==null)return "ok";
            var http=ex as QuotaHttpError;
            if(http!=null)return "http-"+http.Status.ToString(CultureInfo.InvariantCulture);
            // Legacy callers may provide only the numeric HTTP code, without a typed response.
            int status;
            if(ex is HttpRequestException && Int32.TryParse(ex.Message,NumberStyles.None,CultureInfo.InvariantCulture,out status)
                && status>=400 && status<=599)return "http-"+status.ToString(CultureInfo.InvariantCulture);
            if(ex is TimeoutException || ex is OperationCanceledException)return "timeout";
            if(ex is FormatException || ex is InvalidDataException || ex is ArgumentException)return "data";
            if(ex is CryptographicException || ex is UnauthorizedAccessException || ex is FileNotFoundException)return "local";
            for(var cause=ex;cause!=null;cause=cause.InnerException)
            {
                var web=cause as WebException;
                if(web!=null)
                {
                    if(web.Status==WebExceptionStatus.Timeout)return "timeout";
                    if(web.Status==WebExceptionStatus.TrustFailure || web.Status==WebExceptionStatus.SecureChannelFailure)return "tls";
                    if(web.Status==WebExceptionStatus.NameResolutionFailure || web.Status==WebExceptionStatus.ProxyNameResolutionFailure)return "dns";
                    if(web.Status==WebExceptionStatus.ProtocolError)return "protocol";
                }
                if(cause is System.Security.Authentication.AuthenticationException)return "tls";
                if(cause is SocketException)return "connection";
            }
            if(ex is HttpRequestException || ex is WebException)return "connection";
            return "other";
        }

        internal static string Explain(Exception ex)
        {
            switch(Classify(ex))
            {
                case "http-401":return "登录已过期，请重新登录";
                case "http-403":return "访问被拒绝，请核对权限";
                case "http-407":return "代理需要验证";
                case "http-429":return "请求受限，请稍后刷新";
                case "http-408":case "http-504":case "timeout":return "请求超时，请稍后重试";
                case "tls":return "安全连接失败，请检查网络";
                case "connection":case "dns":return "连接失败，请检查网络";
                case "data":return "返回数据不完整，请稍后重试";
                case "local":return "本地账号读取失败，请核对";
            }
            var http=ex as QuotaHttpError;
            if(http!=null)return "查询失败（HTTP "+http.Status+"）";
            return "额度暂时无法刷新";
        }

        internal static string Caption(string message)
        {
            if(String.IsNullOrEmpty(message))return "刷新失败";
            if(message.Contains("超时"))return "请求超时";
            if(message.Contains("受限"))return "请求受限";
            if(message.Contains("过期"))return "需要重登";
            if(message.Contains("拒绝"))return "访问受限";
            if(message.Contains("网络") || message.Contains("代理"))return "连接失败";
            if(message.Contains("HTTP"))return "服务异常";
            return "刷新失败";
        }

        internal static bool Retryable(Exception ex)
        {
            var http=ex as QuotaHttpError;
            if(http!=null)
                return !http.RetryAfter && (http.Status==408 || http.Status==500 || http.Status==502 || http.Status==503 || http.Status==504);
            if(ex is OperationCanceledException)return false;
            string code=Classify(ex);
            return code=="connection" || code=="dns" || code=="timeout";
        }

        // Only the idempotent usage GET is eligible. No replay of sends or redemptions.
        internal static async Task<QuotaResult> ReadAsync(Func<int,Task<QuotaResult>> read,Action retry,int index)
        {
            for(int attempt=1;;attempt++)
            {
                var clock=Stopwatch.StartNew();
                try
                {
                    var value=await read(attempt==1?9500:10000);
                    Record("quota",index,attempt,clock.ElapsedMilliseconds,"response");
                    return value;
                }
                catch(Exception ex)
                {
                    Record("quota",index,attempt,clock.ElapsedMilliseconds,Classify(ex));
                    if(attempt!=1 || !Retryable(ex))throw;
                }
                retry();
                await Task.Delay(280+index%8*30);
            }
        }

        // Never pass identifiers, endpoints, exception text or response bodies to this log.
        private static readonly object logLock=new object();
        internal static void Record(string stage,int index,int attempt,long ms,string code)
        {
            if(index<=0)return;
            string line=String.Format(CultureInfo.InvariantCulture,"{0:o} {1} slot={2} attempt={3} ms={4} result={5}\r\n",
                DateTimeOffset.Now,stage,index,attempt,ms,code);
            lock(logLock)try
            {
                string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CodexDock");
                Directory.CreateDirectory(folder);
                string path=Path.Combine(folder,"refresh.log");
                if(File.Exists(path) && new FileInfo(path).Length>=128*1024)File.WriteAllText(path,line);
                else File.AppendAllText(path,line);
            }
            catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        }
    }

    internal sealed partial class DockContext
    {
        // Owned by the UI thread. Replacing a job invalidates both queued and in-flight results.
        private readonly SemaphoreSlim detailsGate=new SemaphoreSlim(2);
        private readonly Dictionary<AccountMeta,Supplement> supplements=new Dictionary<AccountMeta,Supplement>();
        private bool stoppingSupplements;
        private sealed class Supplement
        {
            internal readonly CancellationTokenSource Stop=new CancellationTokenSource();
            internal readonly Stopwatch Elapsed=Stopwatch.StartNew();
            internal readonly AccountMeta Account;
            internal readonly int Index, Generation, Subscription;
            internal bool Succeeded;
            internal Supplement(AccountMeta a,int index)
            {Account=a;Index=index;Generation=a.ReadGeneration;Subscription=a.SubscriptionGeneration;}
            internal bool Matches(bool subscription)
            {
                return !Stop.IsCancellationRequested && Generation==Account.ReadGeneration &&
                    (!subscription || (!Account.ReadingSubscription && Subscription==Account.SubscriptionGeneration));
            }
        }

        private static byte[] ReadAccount(AccountStore source,AccountMeta a)
        {
            byte[] raw=source.LoadRaw(a);
            try
            {
                if(AuthCodec.Parse(raw).StableId!=a.Id)throw new InvalidDataException("账号标识不一致");
                return raw;
            }
            catch{Array.Clear(raw,0,raw.Length);throw;}
        }

        private Task<QuotaResult> ReadQuotaAsync(AccountMeta a,int timeout)
        {
            return Task.Run(async delegate {
                var raw=ReadAccount(store,a);
                try{return await QuotaClient.FetchAsync(raw,timeout).ConfigureAwait(false);}
                finally{Array.Clear(raw,0,raw.Length);}
            });
        }

        private void CancelSupplement(AccountMeta a)
        {
            Supplement job;
            if(!supplements.TryGetValue(a,out job))return;
            supplements.Remove(a);
            try{job.Stop.Cancel();}catch(AggregateException){}
        }
        private void CancelSupplements()
        {foreach(var a in supplements.Keys.ToArray())CancelSupplement(a);}
        private void StopSupplements()
        {stoppingSupplements=true;CancelSupplements();}

        private Supplement[] BeginSupplementBatch(AccountMeta[] targets)
        {
            return targets.Select((a,i)=>{
                CancelSupplement(a);
                var job=new Supplement(a,i+1);
                supplements[a]=job;
                return job;
            }).ToArray();
        }
        private bool Current(Supplement job,bool subscription)
        {
            Supplement active;
            return !stoppingSupplements && !switching && !popup.IsDisposed && job.Matches(subscription) &&
                supplements.TryGetValue(job.Account,out active) && active==job &&
                store.Settings.Accounts.Contains(job.Account) && (!subscription || store.Settings.SubscriptionReadConsent);
        }

        private void FinishPrimaryBatch(Supplement[] batch,bool saved)
        {
            foreach(var job in batch)
            {
                if(saved && job.Succeeded && Current(job,false))StartSupplement(job);
                else EndSupplement(job);
            }
        }

        private void EndSupplement(Supplement job)
        {
            Supplement active;
            if(supplements.TryGetValue(job.Account,out active) && active==job)supplements.Remove(job.Account);
            job.Stop.Dispose();
        }

        private async void StartSupplement(Supplement job)
        {
            bool entered=false;
            try
            {
                await Task.Yield();
                await detailsGate.WaitAsync(job.Stop.Token);
                entered=true;
                if(!Current(job,false))return;
                var a=job.Account;
                var reads=new List<Task>();
                if(!Palette.IsFree(a))
                    reads.Add(ReadDetail<QuotaResult>(job,"cards",QuotaClient.FetchCreditsAsync,
                        result=>{
                            if(result.ResetCredits<0)return;
                            a.ResetCredits=result.ResetCredits;
                            a.ResetCreditDetails=result.ResetCreditDetails;
                        },null));
                if(store.Settings.AccountUsageConsent)
                    reads.Add(ReadDetail<AccountUsageResult>(job,"tokens",async (raw,token)=>{
                        var value=await AccountUsageClient.FetchAsync(raw,a.Id,token).ConfigureAwait(false);
                        if(!value.LifetimeTokens.HasValue)throw new InvalidDataException();
                        return value;
                    },result=>{
                        a.AccountLifetimeTokens=result.LifetimeTokens.Value;
                        a.AccountTokenUpdatedAt=result.FetchedAtUtc;
                        a.AccountTokenError="";
                    },()=>a.AccountTokenError="累计 Token 未更新，保留上次记录"));
                if(Current(job,true))
                    reads.Add(ReadDetail<SubscriptionSnapshot>(job,"subscription",
                        (raw,token)=>AccountOnlineClient.ReadSubscription(raw,a.Id,token),
                        result=>{a.SubscriptionRead=result;a.SubscriptionReadError="";},
                        ()=>a.SubscriptionReadError="订阅读取未完成，保留已有记录。"));
                await Task.WhenAll(reads);
            }
            catch(OperationCanceledException){}
            catch(Exception ex){QuotaPolicy.Record("supplement",job.Index,1,0,QuotaPolicy.Classify(ex));}
            finally{if(entered)detailsGate.Release();EndSupplement(job);}
        }

        private async Task ReadDetail<T>(Supplement job,string stage,Func<byte[],CancellationToken,Task<T>> read,Action<T> apply,Action failed)
        {
            var sw=Stopwatch.StartNew();
            var token=job.Stop.Token;
            bool subscription=stage=="subscription";
            T result=default(T);
            Exception failure=null;
            try
            {
                result=await Task.Run(async delegate {
                    token.ThrowIfCancellationRequested();
                    var raw=ReadAccount(store,job.Account);
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        return await read(raw,token).ConfigureAwait(false);
                    }
                    finally{Array.Clear(raw,0,raw.Length);}
                },token);
            }
            catch(Exception ex){failure=ex;}
            if(!Current(job,subscription))return;
            QuotaPolicy.Record(stage,job.Index,1,sw.ElapsedMilliseconds,QuotaPolicy.Classify(failure));
            if(failure==null)apply(result);
            else if(failed!=null)failed();
            else return;
            try{store.Save();}
            catch(Exception){QuotaPolicy.Record("save",job.Index,1,0,"failed");popup.SupplementSaveFailed();return;}
            popup.RefreshDetails();
        }

        internal static void VerifyRefreshPolicy()
        {
            int attempts=0,updates=0;
            var response=new QuotaResult { PrimaryRemaining=43 };
            var read=QuotaPolicy.ReadAsync(delegate(int ms){
                if(++attempts==1)throw new TimeoutException();
                return Task.FromResult(response);
            },delegate{updates++;},0).GetAwaiter().GetResult();
            if(read!=response || attempts!=2 || updates!=1)throw new Exception("Transient quota retry");
            foreach(var error in new Exception[]{new HttpRequestException("401"),new QuotaHttpError(401,false),new QuotaHttpError(403,false),
                new QuotaHttpError(429,false),new QuotaHttpError(503,true),new FormatException(),new OperationCanceledException()})
                if(QuotaPolicy.Retryable(error))throw new Exception("Unsafe retry");
            if(!QuotaPolicy.Retryable(new QuotaHttpError(502,false)) ||
                QuotaPolicy.Caption(QuotaPolicy.Explain(new TimeoutException()))!="请求超时" ||
                QuotaPolicy.Caption(QuotaPolicy.Explain(new QuotaHttpError(429,false)))!="请求受限")
                throw new Exception("Refresh feedback categories");
            attempts=0;
            try
            {
                QuotaPolicy.ReadAsync(delegate(int ms){attempts++;throw new QuotaHttpError(503,false);},delegate{},0).GetAwaiter().GetResult();
                throw new Exception("Missing terminal failure");
            }
            catch(QuotaHttpError){if(attempts!=2)throw new Exception("Retry bound");}
            var account=new AccountMeta();
            var first=new Supplement(account,1);
            account.SubscriptionGeneration++;
            if(first.Matches(true) || !first.Matches(false))throw new Exception("Manual subscription guard");
            account.ReadGeneration++;
            if(first.Matches(false))throw new Exception("Credential refresh guard");
            first.Stop.Dispose();
            var second=new Supplement(account,2);
            second.Stop.Cancel();
            if(second.Matches(false))throw new Exception("Canceled details guard");
            second.Stop.Dispose();
        }
    }
}
