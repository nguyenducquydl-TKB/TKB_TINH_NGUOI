using System.Diagnostics;
using System.Reflection;
using System.Text;
using Tkb.Data;
using Tkb.Engine;
using TKBTinhNguoi;

namespace Tkb.Web.Security;

public sealed record ChildRequest(EngineInput Input,long DeadlineUtcTicks,SearchLimits Limits);
public sealed record ChildEvent(string Kind,SearchObservation? Observation=null,EngineCandidate[]? Best=null,EngineResult? Result=null,BatchSearchReport? Batch=null){public EngineIssue[]? Issues{get;init;}}

public static class SearchChild
{
    public static EngineResult Solve(ChildRequest request,CancellationToken token,Action<SearchObservation> observe,Action<EngineCandidate[]> checkpoint,Action<BatchSearchReport>? batchCheckpoint=null)
    {
        var watch=Stopwatch.StartNew();
        var window=new SearchTimeWindow(request.DeadlineUtcTicks);
        var left=window.Remaining;
        if(left<=TimeSpan.Zero)throw new TimeoutException();
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        stop.CancelAfter(left);
        var input=request.Input;
        var prepared=EngineRunner.Prepare(input);
        int seconds=(int)Math.Floor(window.Remaining.TotalSeconds);
        if(seconds<1)throw new TimeoutException();
        var limits=request.Limits with{Seconds=Math.Min(request.Limits.Seconds,seconds)};
        if(input.BatchCommands.Length==0)return EngineRunner.Run(prepared,limits,stop.Token,observe,checkpoint);
        var batch=BatchWishOptimizer.Run(input,input.BatchCommands,limits,stop.Token,observe,batchCheckpoint);
        return new("BATCH_COMPLETED",batch.AllWeeksValid?"BATCH_VALID":"BATCH_REVIEW_REQUIRED",batch.Weeks.Sum(w=>w.Search?.Nodes??0),watch.Elapsed.TotalSeconds,0,false,[],input.School.Hash,input.Snapshot.NormalizedHash,input.Command.ContentHash){Batch=batch};
    }

    public static async Task<int> MainPipe()
    {
        Console.InputEncoding=Encoding.UTF8;Console.OutputEncoding=new UTF8Encoding(false);
        string? line=await Console.In.ReadLineAsync();
        if(line==null)return 1;
        var request=DataJson.Read<ChildRequest>(line);
        // The parent keeps stdin open while it owns the job. If it crashes, end this solver too.
        _=Task.Run(async()=>{await Console.In.ReadLineAsync();Environment.Exit(2);});
        void Emit(ChildEvent message){Console.WriteLine(DataJson.Write(message));Console.Out.Flush();}
        try{
            var watch=Stopwatch.StartNew();string last="";long sent=0;
            void Observe(SearchObservation o){
                if(o.Phase==last && watch.ElapsedMilliseconds-sent<180)return;
                last=o.Phase;sent=watch.ElapsedMilliseconds;Emit(new("progress",o));
            }
            Emit(new("final",Result:Solve(request,CancellationToken.None,Observe,b=>Emit(new("best",Best:b)),batch=>Emit(new("batch",Batch:batch)))));return 0;
        }catch(TimeoutException){return 4;}catch(OperationCanceledException){return 2;}catch(EngineInputException e){Emit(new ChildEvent("input"){Issues=e.Issues});return 3;}
    }

    public static async Task<EngineResult> Run(ChildRequest request,CancellationToken token,Action<SearchObservation> observe,Action<EngineCandidate[]> checkpoint,Action<BatchSearchReport>? batchCheckpoint=null)
    {
        var entry=Assembly.GetEntryAssembly();
        var entryName=entry?.GetName().Name;
        string? path=entryName is "Tkb.Web" or "Tkb.Worker"?entry!.Location:Environment.GetEnvironmentVariable("TKB_TEST_SOLVER_DLL");
        if(string.IsNullOrEmpty(path))return await Task.Run(()=>Solve(request,token,observe,checkpoint,batchCheckpoint),token);
        string exe=Path.ChangeExtension(path,OperatingSystem.IsWindows()?".exe":null);
        var info=new ProcessStartInfo{UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8};
        if(File.Exists(exe))info.FileName=exe;
        else{info.FileName="dotnet";info.ArgumentList.Add(path);}
        info.ArgumentList.Add("--solve-job");
        token.ThrowIfCancellationRequested();
        using var child=Process.Start(info)??throw new IOException("Không thể khởi chạy tiến trình tìm lịch.");
        void Stop(){try{if(!child.HasExited)child.Kill(entireProcessTree:true);}catch(InvalidOperationException){}}
        using var interrupt=token.Register(Stop);
        try{
            await child.StandardInput.WriteLineAsync(DataJson.Write(request));await child.StandardInput.FlushAsync();
            EngineResult? final=null;EngineIssue[]? issues=null;
            while(await child.StandardOutput.ReadLineAsync() is {} line){
                var ev=DataJson.Read<ChildEvent>(line);
                if(ev.Issues!=null)issues=ev.Issues;
                if(ev.Observation!=null)observe(ev.Observation);
                if(ev.Best!=null)checkpoint(ev.Best);
                if(ev.Batch!=null)batchCheckpoint?.Invoke(ev.Batch);
                if(ev.Result!=null)final=ev.Result;
            }
            await child.WaitForExitAsync();
            token.ThrowIfCancellationRequested();
            if(child.ExitCode==2)throw new OperationCanceledException();
            if(child.ExitCode==4)throw new TimeoutException();
            if(child.ExitCode==3)throw new EngineInputException(issues??[new("INPUT","","","Dữ liệu tìm kiếm chưa hợp lệ.")]);
            return child.ExitCode==0&&final!=null?final:throw new IOException("Tiến trình tìm lịch kết thúc trước khi báo kết quả.");
        }catch(IOException)when(token.IsCancellationRequested){throw new OperationCanceledException(token);}
        finally{Stop();await child.WaitForExitAsync();}
    }
}
