using System.Diagnostics;
using System.Globalization;
using Google.OrTools.Sat;
using Tkb.Data;

namespace Tkb.Engine;

public sealed record RegionalAttempt(string NativeStatus, int K, string[] VariableLessonIds, int FixedLessons,
    int Options, int Examined, int Accepted, long Branches, double Seconds, bool Exhausted, string Error){public int TeacherCuts {get;init;}}
public static partial class LayeredSolver
{
    // Keep native types behind a call boundary so a PC with a missing dependency can use managed search.
    static bool LoadFailure(Exception e) => e is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or FileNotFoundException or FileLoadException
        || e.InnerException is {} inner && LoadFailure(inner);
    static string LoadReason(Exception e) => e.GetBaseException().GetType().Name + ": " + e.GetBaseException().Message;
    static void ProbeNative() { var m = new CpModel(); m.NewBoolVar("probe"); _ = m.ModelStats(); }
    public static (int Sessions,int Singles,int Gaps) SessionShape(int mask)
    {
        var p=Enumerable.Range(1,5).Where(p=>(mask & (1<<(p-1)))!=0).ToArray();
        return p.Length==0 ? (0,0,0) : (1,p.Length==1?1:0,p[^1]-p[0]+1-p.Length);
    }
    static RegionalAttempt SearchRegion(Unit[] region, Dictionary<int,int[]> domains, int[] baseline, LessonPlacement[] old,
        Slot[] slots, string[][] resources, Func<string,int> capacity, Func<Unit,int,int,int> at,
        Dictionary<(string,int),int> fixedUse, TeacherImpact[] impacts, SchoolConfiguration school,
        CompiledRule[] rules, int week, int k, int nodeBudget, Func<double> remaining,
        IReadOnlyDictionary<string,int>? hint, Func<int[],bool> verify, CancellationToken ct)
    {
        var clock=Stopwatch.StartNew(); var model=new CpModel();
        var options=new List<(Unit Block,int Anchor,BoolVar Choice)>();
        var claims=new Dictionary<(string,int),List<BoolVar>>();
        var soft=new List<LinearExpr>(); var movedTerms=new List<LinearExpr>();
        var changedByPerson=new Dictionary<string,List<BoolVar>>();
        foreach(var u in region)
        {
            var choices=new List<BoolVar>();
            var baseAnchor=baseline[u.Members[0]];
            int preferred=hint?.GetValueOrDefault(old[u.Members[0]].LessonId,baseAnchor)??baseAnchor;
            foreach(int anchor in domains[u.Id])
            {
                var x=model.NewBoolVar("");choices.Add(x);options.Add((u,anchor,x));
                model.AddHint(x,anchor==preferred?1:0);
                int moved=0;
                for(int j=0;j<u.Members.Length;j++)
                {
                    int i=u.Members[j],s=at(u,anchor,j);
                    foreach(string r in resources[i])
                    {
                        if(!claims.TryGetValue((r,s),out var list))claims[(r,s)]=list=[];
                        list.Add(x);
                    }
                    if(s!=baseline[i])
                    {
                        moved++;
                        if(!changedByPerson.TryGetValue(old[i].TeacherId,out var list))changedByPerson[old[i].TeacherId]=list=[];
                        list.Add(x);
                    }
                    foreach(var rule in rules.Where(r=>r.Strength=="SOFT" && r.TeacherId==old[i].TeacherId && r.Predicate.Weeks.Contains(week)))
                    {
                        var p=rule.Predicate;var t=slots[s];
                        bool inScope=p.Days.Contains(t.Day)&&p.Sessions.Contains(t.Session)&&p.Periods.Contains(t.Period);
                        bool bad=p.Name switch{"CountLessons"=>inScope,"CountLessonsOutsideAllowedDays"=>!p.Days.Contains(t.Day),
                            "CountMisplacedSelectedLessons"=>p.LessonIds.Contains(old[i].LessonId)&&!inScope,
                            "CountMovedSelectedLessons"=>p.LessonIds.Contains(old[i].LessonId)&&s!=baseline[i],_=>false};
                        if(bad)soft.Add((rule.Priority??1)*x);
                    }
                }
                if(moved>0)movedTerms.Add(moved*x);
            }
            model.AddExactlyOne(choices);
        }
        foreach(var (cell,list) in claims)model.Add(LinearExpr.Sum(list)<=capacity(cell.Item1)-fixedUse.GetValueOrDefault(cell));
        var moves=LinearExpr.Sum(movedTerms);model.Add(moves<=k);
        var people=new List<LinearExpr>();
        foreach(var list in changedByPerson.Values){var b=model.NewBoolVar("");model.AddMaxEquality(b,list.Distinct());people.Add(b);}
        var originalMasks=old.GroupBy(l=>(l.TeacherId,l.Day,l.Session)).ToDictionary(g=>g.Key,g=>g.Aggregate(0,(m,l)=>m|(1<<(l.Period-1))));
        var peerSingles=new List<LinearExpr>();var peerGaps=new List<LinearExpr>();
        foreach(var person in impacts.Where(p=>changedByPerson.ContainsKey(p.TeacherId)))
        {
            var sessions=new List<LinearExpr>();var singles=new List<LinearExpr>();var gaps=new List<LinearExpr>();var lunches=new List<LinearExpr>();
            var occupied=new Dictionary<(int,string,int),LinearExpr>();
            foreach(var (t,s) in slots.Select((t,s)=>(t,s))){
                var key=("T:"+person.TeacherId,s);
                occupied[(t.Day,t.Session,t.Period)]=claims.TryGetValue(key,out var list)?LinearExpr.Sum(list)+fixedUse.GetValueOrDefault(key):LinearExpr.Constant(fixedUse.GetValueOrDefault(key));
            }
            LinearExpr Cell(int d,string ss,int p)=>occupied.GetValueOrDefault((d,ss,p))??LinearExpr.Constant(0);
            foreach(var day in slots.Select(t=>t.Day).Distinct()){
                foreach(var session in new[]{"AM","PM"}){
                    var cells=Enumerable.Range(1,5).Select(p=>Cell(day,session,p)).ToArray();
                    bool varies=slots.Select((slot,i)=>(slot,i)).Any(row=>row.slot.Day==day && row.slot.Session==session && claims.ContainsKey(("T:"+person.TeacherId,row.i)));
                    if(!varies){
                        int bits=slots.Select((slot,i)=>(slot,i)).Where(row=>row.slot.Day==day && row.slot.Session==session && fixedUse.GetValueOrDefault(("T:"+person.TeacherId,row.i))>0).Sum(row=>1<<(row.slot.Period-1));
                        var shape=SessionShape(bits);
                        sessions.Add(LinearExpr.Constant(shape.Sessions));singles.Add(LinearExpr.Constant(shape.Singles));gaps.Add(LinearExpr.Constant(shape.Gaps));continue;
                    }
                    var (teaches,single,gap)=AddShape(model,cells,originalMasks.GetValueOrDefault((person.TeacherId,day,session)));
                    sessions.Add(teaches);singles.Add(single);gaps.Add(gap);
                }
                lunches.Add(AddLunch(model,Cell(day,"AM",school.MorningLastPeriod),Cell(day,"PM",school.AfternoonFirstPeriod)));
            }
            model.Add(LinearExpr.Sum(sessions)<=person.Before.TeachingSessions);
            model.Add(LinearExpr.Sum(singles)<=person.Before.SingleSessions);
            model.Add(LinearExpr.Sum(lunches)<=person.Before.LunchBridges);
            model.Add(LinearExpr.Sum(gaps)<=person.Before.Gaps+(person.Requested?1:0));
            if(!person.Requested){peerSingles.AddRange(singles);peerGaps.AddRange(gaps);}
        }
        var disruption=moves*(changedByPerson.Count+1)+LinearExpr.Sum(people);
        var priorityHint=LinearExpr.Sum(soft);
        model.Minimize(priorityHint*1000000+disruption);
        int visited=0,accepted=0;long branches=0;
        bool exhausted=false;string status="UNKNOWN";bool switched=false;int learned=0;
        var originalByPerson=old.Select((lesson,i)=>(lesson,i)).GroupBy(x=>x.lesson.TeacherId).ToDictionary(g=>g.Key,g=>g.Select(x=>x.i).ToArray());
        var initial=impacts.ToDictionary(p=>p.TeacherId);
        while(!ct.IsCancellationRequested && remaining()>0.002 && branches+visited<nodeBudget && visited<(old.Length<=12?4096:48) && (old.Length<=12 || accepted<8))
        {
            var solver=new CpSolver{StringParameters=FormattableString.Invariant($"num_search_workers:1 random_seed:0 max_time_in_seconds:{Math.Max(.001,remaining()):0.000} max_number_of_conflicts:{Math.Max(1,nodeBudget-branches-visited)}")};
            using var stop=ct.Register(solver.StopSearch);
            var answer=solver.Solve(model);status=answer.ToString();branches+=solver.NumBranches();
            if(answer==CpSolverStatus.ModelInvalid)throw new InvalidDataException("CP-SAT: "+model.Validate()+" "+solver.ResponseStats());
            if(answer==CpSolverStatus.Infeasible){exhausted=true;break;}
            if(answer!=CpSolverStatus.Optimal && answer!=CpSolverStatus.Feasible)break;
            var chosen=options.Where(o=>solver.BooleanValue(o.Choice)).ToArray();var layout=(int[])baseline.Clone();
            foreach(var (u,a,_) in chosen)for(int j=0;j<u.Members.Length;j++)layout[u.Members[j]]=at(u,a,j);
            visited++;
            if(verify(layout))accepted++;
            else{
                // Any full assignment that preserves all this teacher's block starts has exactly the
                // same protected weekly metrics, regardless of where the other teachers move.
                foreach(var t in changedByPerson.Keys.Where(t=>originalByPerson[t].Any(i=>layout[i]!=baseline[i]))){
                    var person=initial[t];var after=SchoolVerifier.Measure(originalByPerson[t].Select(i=>old[i] with{
                        Day=slots[layout[i]].Day,Session=slots[layout[i]].Session,Period=slots[layout[i]].Period}).ToArray(),t,school);
                    if(SchoolVerifier.Harm([person with{After=after,ScoreIncrease=after.Score-person.Before.Score}],school).Length==0)continue;
                    model.AddBoolOr(chosen.Where(o=>o.Block.Members.Any(i=>old[i].TeacherId==t)).Select(o=>o.Choice.Not()));learned++;
                }
            }
            model.AddBoolOr(chosen.Select(o=>o.Choice.Not()));
            if(accepted>0 && !switched && old.Length>12)
            {
                // Search heuristic only. The hard floor and disruption envelope are enforced by the independent selector.
                model.Minimize(priorityHint*1000000+LinearExpr.Sum(peerSingles)*10000+LinearExpr.Sum(peerGaps)*100+disruption);
                switched=true;
            }
        }
        return new(status,k,region.SelectMany(u=>u.Members).Select(i=>old[i].LessonId).Order().ToArray(),
            old.Length-region.Sum(u=>u.Members.Length),options.Count,visited,accepted,branches,clock.Elapsed.TotalSeconds,exhausted,""){TeacherCuts=learned};
    }
    internal static (IntVar Sessions,IntVar Singles,IntVar Gaps) AddShape(CpModel model,LinearExpr[] cells,int? original=null)
    {
        var mask=model.NewIntVar(0,31,"");
        model.Add(mask==LinearExpr.WeightedSum(cells,new[]{1,2,4,8,16}));
        var teaches=model.NewBoolVar("");var single=model.NewBoolVar("");var gap=model.NewIntVar(0,3,"");
        model.AddAllowedAssignments(new LinearExpr[]{mask,teaches,single,gap}).AddTuples(original.HasValue?ProtectedShapes[original.Value]:ShapeRows);
        return (teaches,single,gap);
    }
    internal static IntVar AddLunch(CpModel model, LinearExpr am, LinearExpr pm)
    {
        var lunch=model.NewBoolVar("");model.Add(lunch<=am);model.Add(lunch<=pm);model.Add(lunch>=am+pm-1);return lunch;
    }
    static readonly int[,] ShapeRows=MakeRows();
    static readonly int[][,] ProtectedShapes=Enumerable.Range(0,32).Select(AllowedRows).ToArray();
    static int[,] AllowedRows(int original){
        static int Longest(int mask){
            var periods=Enumerable.Range(0,5).Where(i=>(mask&(1<<i))!=0).ToArray();
            return periods.Zip(periods.Skip(1),(a,b)=>b-a-1).DefaultIfEmpty().Max();
        }
        var baseline=SessionShape(original);
        var allowed=Enumerable.Range(0,32).Where(m=>SessionShape(m).Singles<=baseline.Singles&&
            SessionShape(m).Gaps<=baseline.Gaps&&Longest(m)<=Longest(original)).ToArray();
        var rows=new int[allowed.Length,4];
        for(int i=0;i<allowed.Length;i++)for(int j=0;j<4;j++)rows[i,j]=ShapeRows[allowed[i],j];
        return rows;
    }
    static int[,] MakeRows(){var rows=new int[32,4];for(int m=0;m<32;m++){var shape=SessionShape(m);rows[m,0]=m;rows[m,1]=shape.Sessions;rows[m,2]=shape.Singles;rows[m,3]=shape.Gaps;}return rows;}
}
