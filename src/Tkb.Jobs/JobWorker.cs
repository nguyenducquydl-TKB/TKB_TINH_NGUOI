using System.Diagnostics;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tkb.Data;
using Tkb.Engine;
using Tkb.Security;
using TKBTinhNguoi;
namespace Tkb.Web.Security;

public sealed class JobWorker(IDbContextFactory<SecurityDb> factory,CommandSearch search,TenantResources resources,ILogger<JobWorker> logger)
{
    async Task Recover()
    {
        long now=DateTimeOffset.UtcNow.UtcTicks, before=now-TimeSpan.FromSeconds(45).Ticks;
        await using var db=await factory.CreateDbContextAsync();
        var waiting=db.SearchJobs.Where(j=>j.State=="QUEUED" || j.State=="RUNNING"&&j.HeartbeatUtcTicks<before);
        long legacyBefore=now-TimeSpan.FromSeconds(30).Ticks;
        await waiting.Where(j=>j.StopRequested).ExecuteUpdateAsync(s=>s.SetProperty(j=>j.State,"STOPPED").SetProperty(j=>j.FinishedUtcTicks,now));
        await waiting.Where(j=>j.DeadlineUtcTicks>0?j.DeadlineUtcTicks<=now:j.CreatedUtcTicks<=legacyBefore)
            .ExecuteUpdateAsync(s=>s.SetProperty(j=>j.State,"TIMEOUT").SetProperty(j=>j.FinishedUtcTicks,now));
        await db.SearchJobs.Where(j=>j.State=="RUNNING"&&j.InputProtected!=""&&j.HeartbeatUtcTicks<before)
            .ExecuteUpdateAsync(s=>s.SetProperty(j=>j.State,"QUEUED").SetProperty(j=>j.WorkerToken,Guid.Empty));
    }
    async Task<Guid?> Lease()
    {
        await using var db=await factory.CreateDbContextAsync();var lease=await db.WorkerLeases.FindAsync(1);long now=DateTimeOffset.UtcNow.UtcTicks;
        if(lease==null){db.WorkerLeases.Add(new(){Id=1});try{await db.SaveChangesAsync();}catch(DbUpdateException){return null;}lease=await db.WorkerLeases.FindAsync(1);}
        if(lease!.ExpiresUtcTicks>now)return null;
        lease.Token=Guid.NewGuid();lease.JobId=null;lease.ExpiresUtcTicks=now+TimeSpan.FromSeconds(45).Ticks;
        try{await db.SaveChangesAsync();return lease.Token;}catch(DbUpdateConcurrencyException){return null;}
    }
    public async Task<bool> ProcessOne(CancellationToken stopping=default)
    {
        await Recover();var token=await Lease();if(token==null)return false;Guid? jobId=null;
        try{
            await using(var db=await factory.CreateDbContextAsync()){
                var job=await db.SearchJobs.Where(j=>j.State=="QUEUED"&&j.InputProtected!="").OrderBy(j=>j.CreatedUtcTicks).ThenBy(j=>j.Id).FirstOrDefaultAsync();
                if(job==null)return false;
                job.State="RUNNING";job.WorkerToken=token.Value;job.StartedUtcTicks=job.HeartbeatUtcTicks=DateTimeOffset.UtcNow.UtcTicks;
                try{await db.SaveChangesAsync();}catch(DbUpdateConcurrencyException){return false;}
                jobId=job.Id;
                await db.WorkerLeases.Where(l=>l.Id==1&&l.Token==token.Value).ExecuteUpdateAsync(s=>s.SetProperty(l=>l.JobId,job.Id));
            }
            await Execute(jobId.Value,token.Value,stopping);return true;
        }finally{
            await using var db=await factory.CreateDbContextAsync();
            await db.WorkerLeases.Where(l=>l.Id==1&&l.Token==token.Value).ExecuteUpdateAsync(s=>s.SetProperty(l=>l.ExpiresUtcTicks,0).SetProperty(l=>l.JobId,(Guid?)null));
        }
    }
    async Task Execute(Guid id,Guid token,CancellationToken stopping)
    {
        var clock=Stopwatch.StartNew();SearchJob job;
        await using(var db=await factory.CreateDbContextAsync())job=await db.SearchJobs.AsNoTracking().SingleAsync(j=>j.Id==id&&j.WorkerToken==token);
        var principal=CommandSearch.Principal(job);EngineResult? output=null;EngineCandidate[] best=[];double jobSeconds=Math.Max(0,TimeSpan.FromTicks(job.EffectiveDeadline()-DateTimeOffset.UtcNow.UtcTicks).TotalSeconds);
        // Reserve final validation, checkpoint encryption and commit within the same accepted deadline.
        double acceptedSeconds=TimeSpan.FromTicks(job.EffectiveDeadline()-job.CreatedUtcTicks).TotalSeconds;
        double reserve=Math.Min(jobSeconds,Math.Clamp(acceptedSeconds*0.04,0.8,3));
        double searchSeconds=Math.Max(0,jobSeconds-reserve);
        var searchDeadline=job.EffectiveDeadline()-TimeSpan.FromSeconds(reserve).Ticks;
        var window=new SearchTimeWindow(searchDeadline);
        if(job.ResultProtected.Length>0){
            output=DataJson.Read<EngineResult>(search.Protector(job).Unprotect(job.ResultProtected));best=output.Alternatives;
        }
        SearchObservation observation=new(0,0,0,0,"STARTING");bool monitorFailed=false;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(stopping);cancel.CancelAfter(window.Remaining);
        using var monitorEnd=new CancellationTokenSource();
        async Task Monitor(){try{
            using var timer=new PeriodicTimer(TimeSpan.FromMilliseconds(180));
            while(await timer.WaitForNextTickAsync(monitorEnd.Token)){

                var current=Volatile.Read(ref observation);var feasible=Volatile.Read(ref best);
                await using var db=await factory.CreateDbContextAsync();var row=await db.SearchJobs.SingleAsync(j=>j.Id==id&&j.WorkerToken==token);
                if(row.State!="RUNNING"||row.StopRequested){cancel.Cancel();return;}
                await resources.WorkerCheck(id);await search.Authorized(principal,id);
                row.Phase=current.Phase;row.Nodes=current.Nodes;row.ElapsedSeconds=clock.Elapsed.TotalSeconds;row.Depth=current.Depth;row.HeartbeatUtcTicks=DateTimeOffset.UtcNow.UtcTicks;

                await db.SaveChangesAsync();
                int held=await db.WorkerLeases.Where(l=>l.Id==1&&l.Token==token&&l.JobId==id).ExecuteUpdateAsync(s=>s.SetProperty(l=>l.ExpiresUtcTicks,DateTimeOffset.UtcNow.UtcTicks+TimeSpan.FromSeconds(45).Ticks));
                if(held!=1){monitorFailed=true;cancel.Cancel();return;}
            }
        }catch(OperationCanceledException){}catch(Exception){monitorFailed=true;cancel.Cancel();}}
        Task monitor=Task.CompletedTask;
        string state="ERROR";
        try{
            await search.Authorized(principal,id);var json=search.Protector(job).Unprotect(job.InputProtected);
            if(DataJson.Hash(json)!=job.InputHash)throw new InvalidDataException("Hash đầu vào job không khớp.");
            using(var payload=System.Text.Json.JsonDocument.Parse(json)){
                var root=payload.RootElement;
                if(!root.TryGetProperty("payloadSchema",out var schema)||schema.GetString()!=EngineInput.CurrentPayloadSchema||!root.TryGetProperty("engineId",out _)||!root.TryGetProperty("engineVersion",out _))
                    throw new EngineInputException([new("JOB_SCHEMA_OBSOLETE","","Job","Job theo cấu trúc cũ; tạo lại từ bản chốt còn hiệu lực sau nâng cấp.")]);
            }
            var input=DataJson.Read<EngineInput>(json);
            if(input.TenantId!=job.TenantId||input.Command.ConfirmedBy!=job.UserId||input.Command.Draft.DatasetVersion.Revision!=job.DataRevision||input.School.Hash!=job.PolicyHash)throw new InvalidDataException("Ngữ cảnh job không khớp.");
            output??=new("RUNNING","NO_FEASIBLE_FOUND",0,0,0,false,[],input.School.Hash,input.Snapshot.NormalizedHash,input.Command.ContentHash);
            var shell=output;
            var limits=input.Budget??new SearchLimits();
            EngineCandidate[] Merge(EngineCandidate[] a,EngineCandidate[] b)=>a.Concat(b).Any() && a.Concat(b).All(c=>c.FinalMapHash.Length>0)?RegionalChoice.Select(a.Concat(b),limits.Alternatives):a.Concat(b).DistinctBy(c=>c.PlanHash)
                .OrderBy(c=>c.LexicographicObjective,Comparer<long[]>.Create((x,y)=>{
                   for(int i=0;i<Math.Min(x.Length,y.Length);i++){int order=x[i].CompareTo(y[i]);if(order!=0)return order;}
                   return x.Length.CompareTo(y.Length);
                })).ThenBy(c=>c.PlanHash,StringComparer.Ordinal).Take(limits.Alternatives).ToArray();
            void Persist(EngineCandidate[] found){
                if(found.Length==0 || cancel.IsCancellationRequested||!window.Open)return;
                var chosen=Merge(best,found);
                if(chosen.Select(c=>c.PlanHash).SequenceEqual(best.Select(c=>c.PlanHash)))return;
                var progress=Volatile.Read(ref observation);
                var partial=shell with{Termination="RUNNING",Outcome="FEASIBLE_FOR_REVIEW",Nodes=progress.Nodes,ElapsedSeconds=clock.Elapsed.TotalSeconds,Alternatives=chosen};
                string encrypted=search.Protector(job).Protect(DataJson.Write(partial));
                using var db=factory.CreateDbContext();
                if(!window.Open||cancel.IsCancellationRequested)return;
                int saved=db.SearchJobs.Where(j=>j.Id==id&&j.WorkerToken==token&&j.State=="RUNNING"&&!j.StopRequested)
                    .ExecuteUpdate(s=>s.SetProperty(j=>j.ResultProtected,encrypted).SetProperty(j=>j.FeasibleCount,chosen.Length));
                if(saved==1)Volatile.Write(ref best,chosen);
            }
            BatchSearchReport MergeWeeks(BatchSearchReport next){
                if(output?.Batch is not {} previous)return next;
                var weeks=next.Weeks.Select(w=>{
                    var old=previous.Weeks.FirstOrDefault(p=>p.Week==w.Week);
                    if(old?.Search?.Alternatives.FirstOrDefault() is not {} prior)return w;
                    if(w.Search?.Alternatives.FirstOrDefault() is not {} newer)return old;
                    return newer.PlanHash!=prior.PlanHash && Merge([prior],[newer])[0].PlanHash==prior.PlanHash?old:w;
                }).ToArray();
                return next with{Weeks=weeks};
            }
            void PersistBatch(BatchSearchReport found){
                if(cancel.IsCancellationRequested||!window.Open)return;
                var combined=MergeWeeks(found);
                var next=shell with{Batch=combined,Termination="RUNNING",Outcome="BATCH_REVIEW_REQUIRED",ElapsedSeconds=clock.Elapsed.TotalSeconds};
                var encrypted=search.Protector(job).Protect(DataJson.Write(next));int count=combined.Weeks.Count(w=>w.Status=="VALID_SOLUTION");
                using var db=factory.CreateDbContext();
                if(!window.Open||cancel.IsCancellationRequested)return;
                if(db.SearchJobs.Where(j=>j.Id==id&&j.WorkerToken==token&&j.State=="RUNNING"&&!j.StopRequested)
                    .ExecuteUpdate(s=>s.SetProperty(j=>j.ResultProtected,encrypted).SetProperty(j=>j.FeasibleCount,count))==1)output=next;
            }
            monitor=Monitor();
            var finished=await SearchChild.Run(new(input,searchDeadline,limits),cancel.Token,o=>Volatile.Write(ref observation,o),Persist,PersistBatch);
            if(!window.Open)throw new TimeoutException();
            output=finished.Batch is {} batch?finished with{Batch=MergeWeeks(batch)}:finished;
            if(best.Length>0)output=output with{Alternatives=Merge(best,output.Alternatives),Outcome="FEASIBLE_FOR_REVIEW"};
            await search.Authorized(principal,id);
            state=output.Termination switch{"INPUT_BLOCKED"=>"INPUT_BLOCKED","MODEL_INVALID"=>"ERROR","TIMEOUT"=>"TIMEOUT","NODE_LIMIT"=>"NODE_LIMIT","STOPPED"=>"STOPPED",_=>output.Alternatives.Length>0||output.Batch is {AllWeeksValid:true} validGroup && validGroup.Weeks.Any(w=>w.Search?.Alternatives.Length>0)?"CANDIDATE":output.Outcome=="NO_CHANGE_NEEDED"?"NO_CHANGE":"NO_RESULT"};
        }catch(TimeoutException){state="TIMEOUT";}
        catch(OperationCanceledException){state=clock.Elapsed.TotalSeconds>=searchSeconds || DateTimeOffset.UtcNow.UtcTicks>=searchDeadline?"TIMEOUT":"INTERRUPTED";}
        catch(AccessDeniedException){state="STALE";output=null;}
        catch(EngineInputException e){state="INPUT_BLOCKED";if(output!=null)output=output with{FailureDetail=e.Message,Alternatives=[]};best=[];}
        catch(Exception e){state="ERROR";logger.LogWarning("Search job {JobId} terminated with {ExceptionType}; no source text logged",id,e.GetType().Name);}
        finally{
            monitorEnd.Cancel();await monitor;clock.Stop();
            for(int attempt=0;attempt<3;attempt++){
            await using var db=await factory.CreateDbContextAsync();var row=await db.SearchJobs.SingleAsync(j=>j.Id==id);
            if(row.WorkerToken!=token||row.State!="RUNNING")break;
            {
            try{await search.Authorized(principal,id);}catch{state="STALE";output=null;}
            if(state!="STALE"){
                if(row.StopRequested)state="STOPPED";
                else if(stopping.IsCancellationRequested||monitorFailed)state="INTERRUPTED";
                else if(clock.Elapsed.TotalSeconds>=searchSeconds || DateTimeOffset.UtcNow.UtcTicks>=searchDeadline)state="TIMEOUT";
            }
            row.Phase=state is "STOPPED" or "TIMEOUT"?Volatile.Read(ref observation).Phase:output?.StopReason??state;row.State=state;row.ElapsedSeconds=clock.Elapsed.TotalSeconds;row.FinishedUtcTicks=row.HeartbeatUtcTicks=DateTimeOffset.UtcNow.UtcTicks;
            row.Nodes=Math.Clamp(Math.Max(output?.Nodes??0,Volatile.Read(ref observation).Nodes),0,ContestOptions.MaxSearchNodes);
            if(output!=null){
                if(output.Alternatives.Length==0&&best.Length>0 && state is not ("INPUT_BLOCKED" or "ERROR"))output=output with{Alternatives=best,Outcome="FEASIBLE_FOR_REVIEW"};
                if(output.Alternatives.Length>0 && output.SolverStatus=="UNKNOWN" && state=="TIMEOUT")output=output with{SolverStatus="FEASIBLE"};
                row.FeasibleCount=output.Batch?.Weeks.Count(w=>w.Status=="VALID_SOLUTION")??output.Alternatives.Length;row.Depth=output.MaxDepthReached;
                row.ResultProtected=search.Protector(row).Protect(DataJson.Write(output with{ElapsedSeconds=clock.Elapsed.TotalSeconds,Nodes=row.Nodes,Termination=state is "CANDIDATE" or "NO_CHANGE" or "NO_RESULT"?output.Termination:state}));
            }else{row.ResultProtected="";row.FeasibleCount=0;}
            try{await db.SaveChangesAsync();break;}catch(DbUpdateConcurrencyException){/* Reload: an accepted late stop wins; stale data can never be resurrected. */}
            }
            }
        }
    }
}

public sealed class SearchBackgroundService(IServiceScopeFactory scopes,ILogger<SearchBackgroundService> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested){
            bool worked=false;
            try{using var scope=scopes.CreateScope();worked=await scope.ServiceProvider.GetRequiredService<JobWorker>().ProcessOne(stoppingToken);}
            catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception e){logger.LogWarning("Worker unavailable: {ExceptionType}; retrying without logging payloads",e.GetType().Name);}
            if(!worked)try{await Task.Delay(500,stoppingToken);}catch(OperationCanceledException){break;}
        }
    }
}
