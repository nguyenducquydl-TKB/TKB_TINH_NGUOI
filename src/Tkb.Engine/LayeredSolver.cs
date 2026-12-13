using System.Diagnostics;
using Tkb.Data;
using TKBTinhNguoi;
namespace Tkb.Engine;

/// Finite-domain CSP: one anchor per ordered block. Occupancy is updated in place;
/// complete assignments must satisfy explicit integer predicates and an independent validator.
public static partial class LayeredSolver
{
 public const string Version="tkb.regional.v3.2";
 sealed record SwapBranch(int[] Path,int[] Pending,string[] People,int Rank,ChainStep[] Trace);
 sealed record Unit(int Id,int[] Members,int[] Offsets,int[] Domain,bool Locked);
 public static EngineResult Run(PreparedEngine prepared,SearchLimits budget,CancellationToken ct=default,Action<SearchObservation>? observe=null,Action<EngineCandidate[]>? checkpoint=null,Func<LessonPlacement[],bool>? additionalValidity=null,Func<LessonPlacement[],PlanValidationReport,long[]>? customObjective=null)
 {
  if(budget.Seconds is <1 or >600||budget.Nodes is <1 or >1000000||budget.MaxMovedLessons is <1 or >100||budget.MaxVariableLessons is <1 or >250||budget.MaxTeachers is <1 or >100||budget.MaxBlocks is <1 or >250||budget.MaxExpansions is <0 or >6||budget.MemoryMegabytes is <32 or >2048||budget.Alternatives is <1 or >3||budget.Seed!=0)throw new ArgumentException("Ngân sách CSP ngoài giới hạn.");
  if(prepared.Input.School.HarmMode!="STRICT_NO_HARM")throw new InvalidDataException("MODEL_INVALID: bộ giải RC12 yêu cầu STRICT_NO_HARM.");
  var input=prepared.Input;var data=input.Snapshot;var draft=input.Command.Draft;var school=input.School;int week=draft.Scope.Weeks.Single();
  var clock=Stopwatch.StartNew();observe?.Invoke(new(0,0,0,0,"INDEXING"));long startMemory=GC.GetTotalMemory(false),peakMemory=startMemory;int nodes=0,rejected=0;long leaves=0;double? first=null;
  var canonical=CanonicalProjection.Build(input.TenantId,draft.DatasetVersion.DatasetId,draft.DatasetVersion.DatasetId,data,school);
  if(canonical.Issues.Length>0)throw new EngineInputException(canonical.Issues.Select(i=>new EngineIssue(i.Code,"",i.Cell,i.Cause)).ToArray());
  if(input.Canonical!=null&&DataJson.Write(input.Canonical)!=DataJson.Write(canonical))throw new InvalidDataException("CanonicalTimetable không khớp snapshot và cấu hình.");
  // Legacy signed drafts are deterministically compiled once; operational CommandService supplies Compiled.
  var compiled=input.Command.Compiled??WishCompiler.Compile(draft with{Calendar=school.WishCalendar});
  var standing=SchoolVerifier.Standing(school,week);
  var standingDraft=draft with{Constraints=standing,Calendar=school.WishCalendar,UnresolvedQuestions=[]};
  var rules=compiled.Rules.Concat(standing.Length==0?[]:WishCompiler.Compile(standingDraft).Rules).ToArray();
  var old=SchoolVerifier.Original(data,week).OrderBy(l=>l.LessonId,StringComparer.Ordinal).ToArray();int n=old.Length;
  var source=data.Lessons.ToDictionary(l=>l.LessonId);var ids=old.Select((l,i)=>(l.LessonId,i)).ToDictionary(x=>x.LessonId,x=>x.i);
  var slots=school.AllowedSlots.OrderBy(t=>t.Day).ThenBy(t=>t.Session,StringComparer.Ordinal).ThenBy(t=>t.Period).ToArray();
  var slotIndex=slots.Select((t,i)=>(t,i)).ToDictionary(x=>x.t,x=>x.i);
  int SlotOf(LessonPlacement l)=>slotIndex.GetValueOrDefault(new Slot(l.Day,l.Session,l.Period),-1);
  var baseline=old.Select(SlotOf).ToArray();var current=(int[])baseline.Clone();
  var classOccupancy=old.Select((l,i)=>(l.ClassId,baseline[i])).ToHashSet();
  var classDomains=school.ClassDomains.ToDictionary(d=>d.ClassId,d=>d.Allowed.ToHashSet());
  var schoolBans=school.Bans.Where(b=>b.EntityType=="SCHOOL").Select(b=>b.Slot).ToHashSet();
  var entityBans=school.Bans.Select(b=>(b.EntityType,b.EntityId,b.Slot)).ToHashSet();
  var roomDomains=school.Rooms.ToDictionary(r=>r.ResourceId,r=>r.Allowed.ToHashSet());
  var equipment=school.Resources.ToDictionary(r=>r.ResourceId);
  var equipmentDomains=school.Resources.ToDictionary(r=>r.ResourceId,r=>r.Allowed.ToHashSet());
  var linkedEquipment=school.LessonResources.ToDictionary(r=>r.LessonId,r=>r.ResourceIds);
  var perTeacherHard=rules.Where(r=>r.Strength=="HARD").ToLookup(r=>r.TeacherId);
  var resources=old.Select(l=>new[]{"T:"+l.TeacherId,"C:"+l.ClassId}.Concat(source[l.LessonId].RoomId==""?[]:new[]{"R:"+source[l.LessonId].RoomId}).Concat((linkedEquipment.GetValueOrDefault(l.LessonId)??[]).Select(id=>"E:"+id)).ToArray()).ToArray();
  var roomCapacity=school.Rooms.ToDictionary(r=>r.ResourceId,r=>r.Capacity);
  int Capacity(string resource)=>resource.StartsWith("E:")?equipment[resource[2..]].Capacity:resource.StartsWith("R:")?roomCapacity[resource[2..]]:1;
  bool InScope(CompiledRule rule,int i,int s){var t=slots[s];return rule.TeacherId==old[i].TeacherId&&rule.Predicate.Weeks.Contains(week)&&rule.Predicate.Days.Contains(t.Day)&&rule.Predicate.Sessions.Contains(t.Session)&&rule.Predicate.Periods.Contains(t.Period);}
  var sourceRestrictions=(data.RestrictedCells??[]).Where(c=>c.Week==week).Select(c=>(c.ClassId,new Slot(c.Day,c.Session,c.Period))).ToHashSet();
  bool Unary(int i,int s){var l=old[i];var t=slots[s];
   if(sourceRestrictions.Contains((l.ClassId,t)))return false;
   if(!school.AllowCrossSession&&t.Session!=l.Session)return false;
   if(school.PreserveEveryBlank&&!classOccupancy.Contains((l.ClassId,s)))return false;
   if(classDomains.TryGetValue(l.ClassId,out var domain)&&!domain.Contains(t))return false;
   if(schoolBans.Contains(t)||entityBans.Contains(("CLASS",l.ClassId,t))||entityBans.Contains(("TEACHER",l.TeacherId,t)))return false;
   if(source[l.LessonId].RoomId is {Length:>0} room&&!roomDomains[room].Contains(t))return false;
   if((linkedEquipment.GetValueOrDefault(l.LessonId)??[]).Any(id=>!equipmentDomains[id].Contains(t)))return false;
   foreach(var r in perTeacherHard[l.TeacherId]){
    if(r.Predicate.Name=="CountLessons"&&InScope(r,i,s))return false;
    if(r.Predicate.Name=="CountLessonsOutsideAllowedDays"&&!r.Predicate.Days.Contains(t.Day))return false;
    if(r.Predicate.Name=="CountMisplacedSelectedLessons"&&r.Predicate.LessonIds.Contains(l.LessonId)&&!InScope(r,i,s))return false;
    if(r.Predicate.Name=="CountMovedSelectedLessons"&&r.Predicate.LessonIds.Contains(l.LessonId)&&s!=baseline[i])return false;
   }
   return true;
  }
  // Union all protected adjacency and explicit blocks; every connected component moves as one.
  var parent=Enumerable.Range(0,n).ToArray();int Root(int i){while(parent[i]!=i)i=parent[i];return i;}void Union(int a,int b){parent[Root(b)]=Root(a);}
  foreach(var b in school.LessonBlocks){var members=b.LessonIds.Where(ids.ContainsKey).Select(id=>ids[id]).ToArray();for(int j=1;j<members.Length;j++)Union(members[0],members[j]);}
  if(school.ProtectAdjacentPairs){
   var lessonsByPeriod=old.Select((l,i)=>(l,i)).ToDictionary(x=>(x.l.ClassId,x.l.Day,x.l.Session,x.l.Period),x=>x.i);
   for(int i=0;i<n;i++){
    var l=old[i];
    if(lessonsByPeriod.TryGetValue((l.ClassId,l.Day,l.Session,l.Period+1),out int adjacent)
       &&old[adjacent].SubjectId==l.SubjectId)Union(i,adjacent);
   }
  }
  var units=Enumerable.Range(0,n).GroupBy(Root).Select((g,id)=>{
   var members=g.OrderBy(i=>old[i].Period).ToArray();var offsets=members.Select(i=>old[i].Period-old[members[0]].Period).ToArray();
   bool locked=members.Any(i=>SchoolVerifier.Locked(source[old[i].LessonId],school)||rules.Any(r=>r.Strength=="HARD"&&r.Predicate.Name=="CountMovedSelectedLessons"&&r.Predicate.LessonIds.Contains(old[i].LessonId)));
   var domain=Enumerable.Range(0,slots.Length).Where(s=>(!locked||s==baseline[members[0]])&&members.Select((i,j)=>{var t=slots[s] with{Period=slots[s].Period+offsets[j]};int at=slotIndex.GetValueOrDefault(t,-1);return at>=0&&t.Period<=5&&Unary(i,at);}).All(x=>x)).ToArray();
   return new Unit(id,members,offsets,domain,locked);
  }).ToArray();
  var unitOf=new int[n];foreach(var u in units)foreach(int i in u.Members)unitOf[i]=u.Id;
  int At(Unit u,int anchor,int j)=>slotIndex.GetValueOrDefault(slots[anchor] with{Period=slots[anchor].Period+u.Offsets[j]},-1);
  var occupancy=new Dictionary<(string,int),int>();
  void Put(int i,int at,int delta){foreach(string r in resources[i]){var key=(r,at);int next=occupancy.GetValueOrDefault(key)+delta;if(next==0)occupancy.Remove(key);else occupancy[key]=next;}}
  foreach(int i in Enumerable.Range(0,n))Put(i,baseline[i],1);
  // Static graph indexes all lessons, including locked and out-of-region occupancy.
  var index=Enumerable.Range(0,n).SelectMany(i=>resources[i].Select(r=>(r,i))).GroupBy(x=>x.r).ToDictionary(g=>g.Key,g=>g.Select(x=>x.i).ToArray());
  var adjacency=units.Select(u=>u.Members.SelectMany(i=>resources[i]).Distinct().SelectMany(r=>index[r]).Select(i=>unitOf[i]).Distinct().Where(v=>v!=u.Id).ToArray()).ToArray();
  int Units(CompiledRule r,int[] state){
   int[] members=Enumerable.Range(0,n).Where(i=>r.TeacherId=="ALL"||old[i].TeacherId==r.TeacherId).ToArray();var p=r.Predicate;
   var selected=members.Where(i=>state[i]>=0&&InScope(r,i,state[i])).ToArray();
   int value=p.Name switch{
    "CountLessons"=>selected.Length,
    "CountLessonsOutsideAllowedDays"=>members.Count(i=>state[i]>=0&&!p.Days.Contains(slots[state[i]].Day)),
    "CountMisplacedSelectedLessons"=>p.LessonIds.Length-selected.Count(i=>p.LessonIds.Contains(old[i].LessonId)),
    "CountTeachingDays"=>selected.Select(i=>slots[state[i]].Day).Distinct().Count(),
    "MaxLessonsInSession"=>selected.GroupBy(i=>(slots[state[i]].Day,slots[state[i]].Session)).Select(g=>g.Count()).DefaultIfEmpty().Max(),
    "MaxConsecutiveLessons"=>selected.GroupBy(i=>(slots[state[i]].Day,slots[state[i]].Session)).SelectMany(g=>g.Select(i=>slots[state[i]].Period).Order().Select((p,index)=>p-index).GroupBy(key=>key).Select(run=>run.Count())).DefaultIfEmpty().Max(),
    "CountTeachingSessions"=>selected.Select(i=>(slots[state[i]].Day,slots[state[i]].Session)).Distinct().Count(),
    "CountMovedLessonsAllTeachers"=>Enumerable.Range(0,n).Count(i=>state[i]>=0&&state[i]!=baseline[i]),
    "CountMovedSelectedLessons"=>members.Count(i=>p.LessonIds.Contains(old[i].LessonId)&&state[i]!=baseline[i]),
    "CountInternalGaps"=>selected.GroupBy(i=>(slots[state[i]].Day,slots[state[i]].Session)).Sum(g=>Enumerable.Range(g.Min(i=>slots[state[i]].Period),g.Max(i=>slots[state[i]].Period)-g.Min(i=>slots[state[i]].Period)+1).Count(period=>!g.Any(i=>slots[state[i]].Period==period) && (p.ActiveSlots.Length==0||p.ActiveSlots.Contains(new(g.Key.Day,g.Key.Session,period))) && p.ProtectedBreaks?.Contains(new(g.Key.Day,g.Key.Session,period))!=true)),
    "CountSingleLessonSessions"=>selected.GroupBy(i=>(slots[state[i]].Day,slots[state[i]].Session)).Count(g=>g.Count()==1),
    "CountLunchConjunctions"=>selected.GroupBy(i=>slots[state[i]].Day).Count(g=>g.Any(i=>slots[state[i]].Session=="AM"&&slots[state[i]].Period==school.MorningLastPeriod)&&g.Any(i=>slots[state[i]].Session=="PM"&&slots[state[i]].Period==school.AfternoonFirstPeriod)),
    _=>throw new InvalidDataException("Predicate chưa được mô hình hóa: "+p.Name)};
   return Math.Max(0,value-p.Target);
  }
  var violated=rules.Where(r=>Units(r,baseline)>0).ToArray();
  // For a forbidden teaching slot the obstructing lessons are known. Spend
  // the first repair attempts there, even when this teacher has a large week.
  bool NeedsRepair(CompiledRule rule,int i){
   if(rule.TeacherId!="ALL"&&rule.TeacherId!=old[i].TeacherId)return false;
   return rule.Predicate.Name switch{
    "CountMisplacedSelectedLessons"=>rule.Predicate.LessonIds.Contains(old[i].LessonId)&&!InScope(rule,i,baseline[i]),
    "CountLessons"=>InScope(rule,i,baseline[i]),
    "CountLessonsOutsideAllowedDays"=>!rule.Predicate.Days.Contains(old[i].Day),
    _ when budget.FocusRegions=>InScope(rule,i,baseline[i]) && Contributes(rule,i),
    _=>true};
  }
  bool Contributes(CompiledRule r,int i){
   var p=r.Predicate;var l=old[i];
   var session=old.Where(x=>x.TeacherId==l.TeacherId&&x.Day==l.Day&&x.Session==l.Session&&p.Periods.Contains(x.Period)).Select(x=>x.Period).ToHashSet();
   return p.Name switch{
    "CountSingleLessonSessions"=>session.Count==1,
    "CountInternalGaps"=>session.Count>1&&Enumerable.Range(session.Min(),session.Max()-session.Min()+1).Any(t=>!session.Contains(t)&&(p.ActiveSlots.Length==0||p.ActiveSlots.Contains(new(l.Day,l.Session,t)))&&p.ProtectedBreaks?.Contains(new(l.Day,l.Session,t))!=true),
    "MaxLessonsInSession"=>session.Count>p.Target,
    "MaxConsecutiveLessons"=>session.Where(t=>!session.Contains(t-1)).Any(t=>t<=l.Period && Enumerable.Range(t,l.Period-t+1).All(session.Contains)&&Enumerable.Range(t,p.Target+1).All(session.Contains)),
    "CountLunchConjunctions"=>((l.Session=="AM"&&l.Period==school.MorningLastPeriod)||(l.Session=="PM"&&l.Period==school.AfternoonFirstPeriod)) && old.Any(x=>x.TeacherId==l.TeacherId&&x.Day==l.Day&&x.Session!=l.Session&&x.Period==(l.Session=="AM"?school.AfternoonFirstPeriod:school.MorningLastPeriod)),
    _=>true};
  }
  var directSeed=units.Where(u=>u.Members.Any(i=>violated.Any(r=>NeedsRepair(r,i)))).Select(u=>u.Id).ToHashSet();
  // The larger search may need to rearrange this teacher's other periods to
  // free a chain across classes, including lessons outside the requested slot.
  var seed=units.Where(u=>u.Members.Any(i=>violated.Any(r=>r.TeacherId==old[i].TeacherId||r.TeacherId=="ALL"))).Select(u=>u.Id).ToHashSet();
  if(seed.Count==0)seed=units.Where(u=>u.Members.Any(i=>draft.TeacherIds.Contains(old[i].TeacherId))).Select(u=>u.Id).ToHashSet();
  if(directSeed.Count==0)directSeed=seed;
  if(budget.FocusRegions)seed=directSeed;
  var distance=units.Select(_=>int.MaxValue).ToArray();var queue=new Queue<int>();foreach(int u in seed.Order()){distance[u]=0;queue.Enqueue(u);}while(queue.TryDequeue(out int u))foreach(int v in adjacency[u])if(distance[v]==int.MaxValue){distance[v]=distance[u]+1;queue.Enqueue(v);}
  var likelyBlockers=new HashSet<int>();
  if(budget.FocusRegions){
   var owners=Enumerable.Range(0,n).SelectMany(i=>resources[i].Select(r=>(key:(r,baseline[i]),unit:unitOf[i]))).ToLookup(x=>x.key,x=>x.unit);
   foreach(var root in directSeed)foreach(int a in units[root].Domain)
    for(int j=0;j<units[root].Members.Length;j++)foreach(var r in resources[units[root].Members[j]])
     likelyBlockers.UnionWith(owners[(r,At(units[root],a,j))]);
  }
  bool portfolio=budget.SolverMode is "HYBRID" or "REGIONAL";
  if(budget.SolverMode is not (null or "CHAIN" or "REGIONAL" or "HYBRID"))throw new ArgumentException("Chế độ tìm không hợp lệ.");
  bool useSat=portfolio;string? fallback=null;
  if(useSat){try{ProbeNative();}catch(Exception e) when(LoadFailure(e)){fallback=LoadReason(e);useSat=false;}}
  bool useChain=budget.SolverMode!="REGIONAL"||!useSat;
  var attempts=new List<RegionalAttempt>();var candidatePool=new List<EngineCandidate>();
  var best=new List<EngineCandidate>();var signatures=new HashSet<string>();var proofs=new List<SearchProof>();var phases=new List<string>();string stop="SCOPE_EXHAUSTED";SearchScope scope=new(0,0,0,0,n,0,0,0,[],[]);
  var context=new ValidationContext(input.TenantId,data,input.Command,school);
  var baseReport=PlanValidator.Check(context,PlanValidator.Document(context,[],old));
  if(!ct.IsCancellationRequested&&baseReport.Valid&&baseReport.Requirements.All(r=>r.After==0)&&customObjective==null){
   var unchangedScope=new SearchScope(0,0,0,0,n,0,0,0,[],baseReport.Independent!.Coverage.Where(c=>c.Status=="NOT_CHECKED").Select(c=>c.Dimension).ToArray());
   var unchangedEvidence=new SolverEvidence(Version,budget.Seed,canonical.Hash,compiled.JsonHash,school.Version,school.WishCalendar.Version,DataJson.Hash(DataJson.Write(new{input.TenantId,draft.DatasetVersion,input.Command.ContentHash,school.Hash,budget,Version})),null,GC.GetTotalMemory(false),Process.GetCurrentProcess().PeakWorkingSet64,0,unchangedScope,[],[],["BASELINE_VERIFIED_NO_CHANGE"]){BaselineVersion=draft.DatasetVersion,WishRevision=compiled.Revision,CompilerVersion=compiled.RuleVersion};
   return new("ALREADY_SATISFIED","NO_CHANGE_NEEDED",0,clock.Elapsed.TotalSeconds,0,true,[],school.Hash,data.NormalizedHash,input.Command.ContentHash){SolverStatus="FEASIBLE",Evidence=unchangedEvidence};
  }
  var teacherIndices=Enumerable.Range(0,n).GroupBy(i=>old[i].TeacherId).ToDictionary(g=>g.Key,g=>g.ToArray());
  var baselineImpacts=SchoolVerifier.Impacts(data,draft,school,old);var metricCache=new Dictionary<string,PersonMetrics>();
  TeacherImpact[] DeltaImpacts(LessonPlacement[] next)=>baselineImpacts.Select(p=>{
   var ii=teacherIndices[p.TeacherId];string key=p.TeacherId+":"+string.Join(',',ii.Select(i=>current[i]));
   if(!metricCache.TryGetValue(key,out var measured)){measured=SchoolVerifier.Measure(ii.Select(i=>next[i]).ToArray(),p.TeacherId,school);if(metricCache.Count>=5000)metricCache.Clear();metricCache[key]=measured;}
   var sr=rules.Where(r=>standing.Any(c=>c.ConstraintId==r.SourceConstraintId)&&r.TeacherId==p.TeacherId&&r.Strength=="SOFT").ToArray();
   return p with{After=measured,ScoreIncrease=measured.Score-p.Before.Score,MovedLessons=ii.Count(i=>current[i]!=baseline[i]),SoftAfter=sr.Sum(r=>Units(r,current)*(r.Priority??1)),SoftAvoidAfter=sr.Where(r=>r.RuleType=="AVOID_SLOT").Sum(r=>Units(r,current))};
  }).ToArray();
  int softBase=baseReport.Requirements.Where(r=>r.Strength=="soft").Sum(r=>r.After*r.Weight!.Value);
  var priorities=rules.Where(r=>r.Strength=="SOFT").Select(r=>r.Priority??1).Distinct().OrderDescending().ToArray();
  long[] Objective(int[] state,PlanValidationReport report)=>customObjective!=null?customObjective(Placements(),report):priorities.Select(p=>rules.Where(r=>r.Strength=="SOFT"&&(r.Priority??1)==p).Sum(r=>(long)Units(r,state))).Concat(portfolio?new long[]{report.Impacts.Sum(p=>p.MovedLessons),report.Impacts.Count(p=>p.MovedLessons>0)}:new long[]{report.Impacts.Count(p=>p.MovedLessons>0),report.Impacts.Sum(p=>p.MovedLessons),report.Impacts.Sum(p=>(long)p.After.Score),-report.Impacts.Count(SwapBenefit.HelpsColleague)}).ToArray();
  int Compare(long[] a,long[] b){for(int i=0;i<a.Length;i++){int c=a[i].CompareTo(b[i]);if(c!=0)return c;}return 0;}
  var baseObjective=Objective(baseline,baseReport);
  bool Budget(){if(ct.IsCancellationRequested){stop="STOPPED";return false;}if(clock.Elapsed.TotalSeconds>=budget.Seconds){stop="TIMEOUT";return false;}if(nodes>=budget.Nodes){stop="NODE_LIMIT";return false;}peakMemory=Math.Max(peakMemory,GC.GetTotalMemory(false));if(peakMemory-startMemory>budget.MemoryMegabytes*1024L*1024){stop="MEMORY_LIMIT";return false;}return true;}
  var phaseEntries=new List<PhaseEntry>();var rejections=new Dictionary<string,int>();
  bool Reject(string reason){rejections[reason]=rejections.GetValueOrDefault(reason)+1;return false;}
  void Observe(string phase,int depth){
   if(phaseEntries.Count==0 || phaseEntries[^1].Phase!=phase)phaseEntries.Add(new(phase,nodes,clock.Elapsed.TotalSeconds,
       phase=="RESOURCE_DISPLACEMENT"||phase=="CONFLICT_GUIDED_SWAPS"||phase=="DISPLACEMENT_CHAIN"?budget.MaxMovedLessons:scope.K,scope.VariableLessons));
   observe?.Invoke(new(nodes,clock.Elapsed.TotalSeconds,best.Count,depth,phase));
  }
  LessonPlacement[] Placements()=>old.Select((l,i)=>l with{Day=slots[current[i]].Day,Session=slots[current[i]].Session,Period=slots[current[i]].Period}).ToArray();
  string? missingTravel=null;
  bool FinalCheck(int expansion){
   leaves++;if(rules.Any(r=>r.Strength=="HARD"&&Units(r,current)>0))return Reject("WISH_HARD");
   var placements=Placements();
   if(additionalValidity!=null&&!additionalValidity(placements))return false;
   // Full schedule metrics, original baseline: never evaluate only a cut neighborhood.
   var impacts=DeltaImpacts(placements);if(SchoolVerifier.Harm(impacts,school).Length>0)return Reject("TEACHER_HARM");
   var violations=SchoolVerifier.Policies(data,school,placements);if(violations.Length>0)return Reject(violations[0].Code);
   var moved=Enumerable.Range(0,n).Where(i=>current[i]!=baseline[i]).ToArray();var steps=PlanOperationCompiler.Compile(old,placements,context);
   var report=PlanValidator.Check(context,PlanValidator.Document(context,steps.ToArray(),placements));
   if(!report.Valid){rejected++;
    if(report.Findings.Any(f=>f.Code=="IV_TRAVEL_DATA")&&report.Findings.All(f=>f.Code=="IV_TRAVEL_DATA")){
     missingTravel??=report.Findings.First(f=>f.Code=="IV_TRAVEL_DATA").Message;return Reject("IV_TRAVEL_DATA");
    }
    return Reject(report.Findings.FirstOrDefault()?.Code??"INDEPENDENT");}
   if(DataJson.Write(impacts)!=DataJson.Write(report.Impacts))throw new InvalidDataException("MODEL_INVALID: cache chỉ số khác evaluator độc lập.");
   if(moved.Length==0)return true;
   var objective=Objective(current,report);if(baseReport.Valid&&Compare(objective,baseObjective)>=0)return true;
   string signature=DataJson.Hash(string.Join(',',current));if(!signatures.Add(signature))return true;
   var candidate=EngineRunner.FromPlacements(prepared,placements,expansion) with{Classification=CandidateSemantics.Label(report),Metrics=CandidateSemantics.Metrics(data,draft,school,placements),LexicographicObjective=objective,MovedLessonIds=moved.Select(i=>old[i].LessonId).ToArray()};
   first??=clock.Elapsed.TotalSeconds;
   if(portfolio){
    var maps=best.Select(c=>c.FinalMapHash).ToArray();
    RegionalChoice.Retain(candidatePool,candidate with{FinalMapHash=MultiObjectiveScoring.Fingerprint(placements)});
    best=RegionalChoice.Select(candidatePool,budget.Alternatives).ToList();
    if(!maps.SequenceEqual(best.Select(c=>c.FinalMapHash)))checkpoint?.Invoke(best.ToArray());return true;
   }
   best.Add(candidate);best.Sort((a,b)=>{int c=Compare(a.LexicographicObjective,b.LexicographicObjective);return c!=0?c:StringComparer.Ordinal.Compare(a.PlanHash,b.PlanHash);});if(best.Count>budget.Alternatives)best.RemoveAt(best.Count-1);
   checkpoint?.Invoke(best.ToArray());return true;
  }
  bool AnyFeasible=false;bool lastExhausted=false;
  // Direct exchanges use the same units/domains and immutable full-schedule
  // verifier as CSP. Keep fixed resources in occupancy, including activities.
  // Use independently repaired wishes as a starting point. Only the complete schedule
  // checked against the original combined command can be offered or checkpointed.
  if(useChain && draft.Constraints.Length is >=2 and <=6 && violated.Length>=2 && Budget()){
   phases.Add("COMBINE_WISH_REPAIRS");Observe("COMBINE_WISH_REPAIRS",0);
   var partials=new List<EngineCandidate[]>();
   double until=Math.Min(budget.Seconds*0.35,clock.Elapsed.TotalSeconds+20);
   int allowance=Math.Max(1,(budget.Nodes-nodes)/3);
   foreach(var constraint in draft.Constraints){
    if(!baseReport.Requirements.Any(r=>r.ConstraintId==constraint.ConstraintId && r.After>0))continue;
    int seconds=(int)Math.Floor(until-clock.Elapsed.TotalSeconds);
    if(seconds<1 || allowance<100 || !Budget()){partials.Clear();break;}
    var subDraft=draft with{Calendar=school.WishCalendar,Constraints=[constraint],TeacherIds=constraint.TeacherIds.Distinct().Order().ToArray()};
    var command=input.Command with{Draft=subDraft,Compiled=WishCompiler.Compile(subDraft),ContentHash=""};
    command=command with{ContentHash=DataJson.Hash(DataJson.Write(command))};
    var subBudget=budget with{Seconds=Math.Min(6,seconds),Nodes=Math.Min(allowance,Math.Max(100,budget.Nodes/(3*draft.Constraints.Length))),ReturnFirstRepair=true};
    var sub=Run(EngineRunner.Prepare(input with{Command=command,BatchCommands=[],Budget=subBudget,Canonical=null}),subBudget,ct);
    nodes+=sub.Nodes;allowance-=sub.Nodes;
    if(sub.Alternatives.Length==0){partials.Clear();break;}
    partials.Add(sub.Alternatives);
   }
   void Combine(int index,Dictionary<int,int> next){
    if(!Budget())return;
    if(index==partials.Count){
     if(next.Count>Math.Min(budget.MaxVariableLessons,budget.MaxMovedLessons) ||
        next.Keys.Select(i=>unitOf[i]).Distinct().Count()>budget.MaxBlocks ||
        next.Keys.Select(i=>old[i].TeacherId).Distinct().Count()>budget.MaxTeachers)return;
     nodes++;foreach(var (i,slot) in next)current[i]=slot;
     try{AnyFeasible|=FinalCheck(0);}finally{foreach(int i in next.Keys)current[i]=baseline[i];}
     return;
    }
    foreach(var option in partials[index]){
     var merged=new Dictionary<int,int>(next);bool compatible=true;
     foreach(var l in option.Placements){
      int i=ids[l.LessonId],slot=SlotOf(l);if(slot==baseline[i])continue;
      if(merged.TryGetValue(i,out int other)&&other!=slot){compatible=false;break;}merged[i]=slot;
     }
     if(compatible)Combine(index+1,merged);
    }
   }
   if(partials.Count>=2)Combine(0,new());
  }
  int directLimit=Math.Min(budget.Nodes,Math.Max(1,budget.Nodes/8));
  phases.Add("DIRECT_SAME_CLASS_SWAP");Observe("DIRECT_SAME_CLASS_SWAP",0);
  if(useChain)foreach(var a in units.Where(u=>!u.Locked&&directSeed.Contains(u.Id)).OrderBy(u=>u.Id)){
   foreach(var b in units.Where(u=>!u.Locked&&u.Id!=a.Id&&u.Members.Length==a.Members.Length&&old[u.Members[0]].ClassId==old[a.Members[0]].ClassId&&old[u.Members[0]].Session==old[a.Members[0]].Session).OrderBy(u=>u.Id)){
    if(!Budget()||nodes>=directLimit)break;nodes++;
    if(a.Members.Length+b.Members.Length>budget.MaxMovedLessons||a.Members.Length+b.Members.Length>budget.MaxVariableLessons||budget.MaxBlocks<2||a.Members.Concat(b.Members).Select(i=>old[i].TeacherId).Distinct().Count()>budget.MaxTeachers)continue;
    int aa=baseline[b.Members[0]],bb=baseline[a.Members[0]];if(!a.Domain.Contains(aa)||!b.Domain.Contains(bb))continue;
    var moved=a.Members.Concat(b.Members).ToArray();foreach(int i in moved)Put(i,baseline[i],-1);
    bool occupied=false;
    foreach(var pair in new[]{(Unit:a,Anchor:aa),(Unit:b,Anchor:bb)})for(int j=0;j<pair.Unit.Members.Length;j++){
     int i=pair.Unit.Members[j],at=At(pair.Unit,pair.Anchor,j);if(resources[i].Any(r=>occupancy.GetValueOrDefault((r,at))>=Capacity(r)))occupied=true;current[i]=at;Put(i,at,1);
    }
    if(!occupied){scope=new(moved.Length,moved.Select(i=>old[i].TeacherId).Distinct().Count(),1,moved.Select(i=>source[old[i].LessonId].RoomId).Where(r=>r!="").Distinct().Count(),n-moved.Length,2,0,moved.Length,moved.Select(i=>old[i].LessonId).Order().ToArray(),baseReport.Independent!.Coverage.Where(c=>c.Status=="NOT_CHECKED").Select(c=>c.Dimension).ToArray());AnyFeasible|=FinalCheck(0);}
    foreach(int i in moved){Put(i,current[i],-1);current[i]=baseline[i];Put(i,baseline[i],1);}
    if(budget.FollowBlockers && budget.ReturnFirstRepair && customObjective==null && best.Count>0)break;
   }
   if(!Budget()||nodes>=directLimit||budget.FollowBlockers&&budget.ReturnFirstRepair&&customObjective==null&&best.Count>0)break;
  }
  // Interactive searches may stop after the first independently verified repair.
  // The larger/background budget must continue through its bounded scope so a
  // proof is never replaced by an early-review shortcut.
  bool fastReview=budget.ReturnFirstRepair || (customObjective==null && school.PreserveEveryBlank && budget.Seconds<=5 && budget.Nodes<=3000);
  bool directReview=best.Count>0&&fastReview;
  var chainEvidence=budget.FollowBlockers?new ChainEvidence():null;
  // Blockers observed while trying actual swaps, grouped by the requested block and destination.
  var collisions=new Dictionary<(int Root,int Anchor),Dictionary<int,int>>();
  var exhaustedModels=new Dictionary<string,RegionalAttempt>(StringComparer.Ordinal);
  RegionalAttempt SolveWindow(Unit[] region,Dictionary<int,int[]> domain,int cap,int nodeLimit,
      Func<double> remaining,IReadOnlyDictionary<string,int>? hint,Func<int[],bool> verify) {
   // Static claims outside these blocks are always the same baseline. The two-session
   // probe may give identical blocks a smaller domain, so include every block's anchors.
   string key=cap+"|"+string.Join(";",region.OrderBy(u=>u.Id).Select(u=>u.Id+":"+string.Join(",",domain[u.Id].Order())));
   if(exhaustedModels.TryGetValue(key,out var prior)){
    chainEvidence?.Count("REUSED_EXHAUSTED_DOMAIN");
    return prior with {Branches=0,Examined=0,Seconds=0};
   }
   var attempt=SearchRegion(region,domain,baseline,old,slots,resources,Capacity,At,occupancy,baselineImpacts,school,rules,week,cap,nodeLimit,remaining,hint,verify,ct);
   attempts.Add(attempt);
   if(attempt.Exhausted)exhaustedModels.Add(key,attempt);
   return attempt;
  }
  // Free the two class timetables meeting at a requested time. All other lessons
  // continue to occupy their original resources, including teachers in other classes.
  if(useSat && best.Count==0 && n>100 && directSeed.Count>0 && budget.Seconds>5 && Budget()){
   phases.Add("TWO_SESSION_REPAIR");Observe("TWO_SESSION_REPAIR",0);
   int probeLimit=nodes+Math.Max(1,(budget.Nodes-nodes)/4);
   double probeEnd=clock.Elapsed.TotalSeconds+Math.Min(9,(budget.Seconds-clock.Elapsed.TotalSeconds)*0.24);
   var seen=new HashSet<string>(StringComparer.Ordinal);
   foreach(int seedId in directSeed.Order()){
    var seedUnit=units[seedId];var seedLesson=old[seedUnit.Members[0]];
    var sourceSlot=slots[baseline[seedUnit.Members[0]]];
    var mySessions=old.Where(l=>l.TeacherId==seedLesson.TeacherId).Select(l=>(l.Day,l.Session)).ToHashSet();
    var possible=seedUnit.Domain.Where(a=>a!=baseline[seedUnit.Members[0]]).Select(a=>slots[a]).DistinctBy(t=>(t.Day,t.Session))
     .OrderBy(t=>mySessions.Contains((t.Day,t.Session))?0:1).ThenBy(t=>t.Session==sourceSlot.Session?0:1).ThenBy(t=>t.Day).ToArray();
    var neighborhoods=new List<(Unit[] Region,Slot Dest,int Rank,int Shared)>();
    foreach(var dest in possible){
     bool InWindow(int i)=>(old[i].Day==sourceSlot.Day&&old[i].Session==sourceSlot.Session)||(old[i].Day==dest.Day&&old[i].Session==dest.Session);
     var local=units.Where(u=>!u.Locked&&u.Members.All(InWindow)).GroupBy(u=>old[u.Members[0]].ClassId).ToDictionary(g=>g.Key,g=>g.ToArray());
     if(!local.TryGetValue(seedLesson.ClassId,out var primary))continue;
     var staff=primary.SelectMany(u=>u.Members).Select(i=>old[i].TeacherId).ToHashSet();
     int rank=mySessions.Contains((dest.Day,dest.Session))?0:2;
     neighborhoods.Add((primary,dest,rank,0));
     foreach(var (cl,other) in local.Where(g=>g.Key!=seedLesson.ClassId)){
      // A colleague whose time blocks an exchange can be teaching another class,
      // even if the original applicant is already free at the proposed destination.
      int bridges=other.SelectMany(u=>u.Members).Select(i=>old[i].TeacherId).Distinct().Count(staff.Contains);
      if(bridges>0)neighborhoods.Add(([..primary,..other],dest,rank+1,bridges));
     }
    }
    foreach(var (region,dest,_,_) in neighborhoods.OrderBy(x=>x.Rank).ThenByDescending(x=>x.Shared)){
     if(!useSat||!Budget()||nodes>=probeLimit||clock.Elapsed.TotalSeconds>=probeEnd||best.Count>0)break;
     bool Inside(Slot t)=>(t.Day==sourceSlot.Day && t.Session==sourceSlot.Session)||(t.Day==dest.Day && t.Session==dest.Session);
     var members=region.SelectMany(u=>u.Members).ToArray();
     if(members.Length==0||members.Length>budget.MaxVariableLessons||region.Length>budget.MaxBlocks||members.Select(i=>old[i].TeacherId).Distinct().Count()>budget.MaxTeachers)continue;
     string key=seedId+"|"+dest.Day+dest.Session+"|"+string.Join(",",region.Select(u=>u.Id));if(!seen.Add(key))continue;
     foreach(int i in members)Put(i,baseline[i],-1);
     try{
      var domains=region.ToDictionary(u=>u.Id,u=>u.Domain.Where(a=>u.Members.Select((i,j)=>At(u,a,j)).All(s=>Inside(slots[s]))&&u.Members.Select((i,j)=>(i,at:At(u,a,j))).All(x=>resources[x.i].All(r=>occupancy.GetValueOrDefault((r,x.at))<Capacity(r)))).ToArray());
      double end=Math.Min(probeEnd,clock.Elapsed.TotalSeconds+0.45);
      var attempt=SolveWindow(region,domains,budget.MaxMovedLessons,
       Math.Max(1,probeLimit-nodes),()=>Math.Max(0,end-clock.Elapsed.TotalSeconds),null,layout=>{Array.Copy(layout,current,n);return FinalCheck(0);});
      nodes+=(int)Math.Min(int.MaxValue-nodes,1+attempt.Branches+attempt.Examined);
      if(best.Count>0){directReview=fastReview;AnyFeasible=true;scope=RepairScope(members,region.Length);}
     }catch(Exception e) when(LoadFailure(e)){fallback=LoadReason(e);useSat=false;}
     finally{Array.Copy(baseline,current,n);foreach(int i in members)Put(i,baseline[i],1);}
    }
   }
  }
  bool attemptedResourceChain=false;
  void TryResourceChain(){
   if(!useChain || attemptedResourceChain || directReview || chainEvidence==null || !Budget())return;
   attemptedResourceChain=true;
   phases.Add("RESOURCE_DISPLACEMENT");Observe("RESOURCE_DISPLACEMENT",0);
   int chainStart=nodes;
   int chainBudget=Math.Max(1,(budget.Nodes-nodes)/3);
   double chainEnd=clock.Elapsed.TotalSeconds+(budget.Seconds-clock.Elapsed.TotalSeconds)*0.35;
   bool ChainTime()=>Budget()&&nodes-chainStart<chainBudget&&clock.Elapsed.TotalSeconds<chainEnd;
   void VisitChain(){nodes++;if(nodes%128==0)Observe("RESOURCE_DISPLACEMENT",0);}
   string? VerifyChain(Dictionary<int,int> assignments){
     foreach(var (id,anchor) in assignments){var u=units[id];for(int j=0;j<u.Members.Length;j++)current[u.Members[j]]=At(u,anchor,j);}
     try{
      bool ok=FinalCheck(0);AnyFeasible|=ok;
      if(!ok || best.Count==0)return null;
      var accepted=best.FirstOrDefault(c=>c.MovedLessonIds.Length==assignments.Keys.Sum(id=>units[id].Members.Count(i=>current[i]!=baseline[i]))&&c.Placements.All(l=>current[ids[l.LessonId]]==SlotOf(l)));
      if(accepted==null)return null;
      scope=RepairScope(assignments.Keys.SelectMany(id=>units[id].Members).ToArray(),assignments.Count);
      directReview=fastReview;return accepted.PlanHash;
     }finally{foreach(int id in assignments.Keys)foreach(int i in units[id].Members)current[i]=baseline[i];}
   }
   var roots=directSeed.Order().ToArray();
   // First try short simultaneous exchanges, before exploring longer compensating chains.
   if(fastReview){
    int shortCap=Math.Min(512,Math.Max(1,chainBudget/8));
    RepairDisplacements(units,unitOf,baseline,old,slots,resources,Capacity,At,roots,budget,
     ()=>ChainTime()&&nodes-chainStart<shortCap,VisitChain,positions=>{
       var hash=VerifyChain(positions.ToDictionary(x=>x.Key,x=>x.Value));
       if(hash==null)return false;
       chainEvidence.PlanHash=hash;chainEvidence.Exit="VERIFIED_SHORT_EXCHANGE";return true;
     });
   }
   bool solved=directReview || RepairWindowComponents(units,unitOf,baseline,old,slots,resources,Capacity,At,roots,budget,school.MorningLastPeriod,school.AfternoonFirstPeriod,
    ()=>ChainTime()&&nodes-chainStart<Math.Max(1,chainBudget/2),VisitChain,VerifyChain,chainEvidence);
   if(!solved && ChainTime())FollowDisplacements(units,unitOf,baseline,old,slots,resources,Capacity,At,roots,budget,
    ChainTime,VisitChain,VerifyChain,chainEvidence);
  }
  // A direct exchange can leave a colleague with a new gap even when
  // there is no collision. Try a second exchange touching that colleague.
  if(useChain && !directReview && budget.MaxMovedLessons>=4 && budget.MaxBlocks>=4 && budget.Nodes>=64 && Budget()){
   phases.Add("COORDINATED_SWAPS");Observe("COORDINATED_SWAPS",0);
   var byClass=units.Where(u=>!u.Locked).GroupBy(u=>old[u.Members[0]].ClassId);
   var exchanges=byClass.SelectMany(group=>group.SelectMany(a=>group.Where(b=>a.Id<b.Id && a.Members.Length==b.Members.Length
       && a.Domain.Contains(baseline[b.Members[0]]) && b.Domain.Contains(baseline[a.Members[0]])
       && a.Offsets.SequenceEqual(b.Offsets))
      .Select(b=>(A:a,B:b,Members:a.Members.Concat(b.Members).ToArray())))).ToArray();
   var exchangesByTeacher=exchanges.SelectMany(pair=>pair.Members.Select(i=>old[i].TeacherId).Distinct().Select(t=>(t,pair))).ToLookup(x=>x.t,x=>x.pair);
   void Toggle(int[] members, bool apply){
    int half=members.Length/2;
    for(int j=0;j<members.Length;j++){
     int i=members[j];Put(i,current[i],-1);current[i]=apply?baseline[members[(j+half)%members.Length]]:baseline[i];Put(i,current[i],1);
    }
   }
   bool Collides(int i)=>resources[i].Any(r=>occupancy.GetValueOrDefault((r,current[i]))>Capacity(r));
   var baseImpact=baselineImpacts.ToDictionary(t=>t.TeacherId);
   int pairLimit=nodes+budget.Nodes/4;
   double pairDeadline=clock.Elapsed.TotalSeconds+Math.Max(0,budget.Seconds-clock.Elapsed.TotalSeconds)*0.30;
   foreach(var primary in exchanges.Where(x=>directSeed.Contains(x.A.Id)||directSeed.Contains(x.B.Id))){
    if(!Budget() || nodes>=pairLimit || clock.Elapsed.TotalSeconds>=pairDeadline)break;
    Toggle(primary.Members,true);
    try{
     var touched=primary.Members.Select(i=>old[i].TeacherId).Distinct().ToArray();
     var needs=touched.Where(t=>teacherIndices[t].Any(i=>occupancy.GetValueOrDefault(("T:"+t,current[i]))>1)).ToHashSet();
     foreach(string t in touched.Where(t=>!needs.Contains(t))){
      var next=teacherIndices[t].Select(i=>old[i] with{Day=slots[current[i]].Day,Session=slots[current[i]].Session,Period=slots[current[i]].Period}).ToArray();
      var before=baseImpact[t];var after=SchoolVerifier.Measure(next,t,school);
      if(SchoolVerifier.Harm([before with{After=after,ScoreIncrease=after.Score-before.Before.Score}],school).Length>0)needs.Add(t);
     }
     foreach(var rule in rules.Where(r=>r.Strength=="HARD"&&r.TeacherId!="ALL"&&Units(r,current)>0))needs.Add(rule.TeacherId);
     var partners=needs.Count>0?exchangesByTeacher[needs.MinBy(t=>exchangesByTeacher[t].Count())!]:touched.SelectMany(t=>exchangesByTeacher[t]).DistinctBy(x=>(x.A.Id,x.B.Id));
     foreach(var other in partners){
      if(!Budget() || nodes>=pairLimit || clock.Elapsed.TotalSeconds>=pairDeadline)break;
      if(primary.Members.Intersect(other.Members).Any())continue;
      var people=other.Members.Select(i=>old[i].TeacherId).ToHashSet();
      if(!needs.IsSubsetOf(people)||touched.Union(people).Count()>budget.MaxTeachers)continue;
      var moved=primary.Members.Concat(other.Members).ToArray();
      if(moved.Length>Math.Min(budget.MaxVariableLessons,budget.MaxMovedLessons))continue;
      nodes++;Toggle(other.Members,true);
      try{
       if(moved.Any(Collides))continue;
       AnyFeasible|=FinalCheck(0);
       if(best.Count>0 && fastReview){
        scope=RepairScope(moved,4);directReview=true;break;
       }
      }finally{Toggle(other.Members,false);}
     }
    }finally{Toggle(primary.Members,false);}
    if(directReview)break;
   }
   TryResourceChain();
   if(!directReview && budget.FollowBlockers && Budget()){
    phases.Add("CONFLICT_GUIDED_SWAPS");Observe("CONFLICT_GUIDED_SWAPS",0);
    int maxNodes=nodes+Math.Max(1,(budget.Nodes-nodes)*2/3);
    double until=clock.Elapsed.TotalSeconds+(budget.Seconds-clock.Elapsed.TotalSeconds)*0.55;
    var baseOwners=Enumerable.Range(0,n).SelectMany(i=>resources[i].Select(r=>(key:(r,baseline[i]),i))).ToLookup(x=>x.key,x=>x.i);
    var byUnit=Enumerable.Range(0,exchanges.Length).SelectMany(k=>new[]{(exchanges[k].A.Id,k),(exchanges[k].B.Id,k)}).ToLookup(x=>x.Id,x=>x.k);
    var peopleEx=Enumerable.Range(0,exchanges.Length).SelectMany(k=>exchanges[k].Members.Select(i=>old[i].TeacherId).Distinct().Select(t=>(t,k))).ToLookup(x=>x.t,x=>x.k);
    var baseMasks=new Dictionary<(string,int,string),int>();
    foreach(var l in old){var key=(l.TeacherId,l.Day,l.Session);baseMasks[key]=baseMasks.GetValueOrDefault(key)|(1<<l.Period);}
    static (int single,int gap,int longest) Shape(int mask){
     int count=0,gaps=0,longest=0,last=0;
     for(int i=1;i<=5;i++)if((mask&(1<<i))!=0){if(last>0){gaps+=i-last-1;longest=Math.Max(longest,i-last-1);}last=i;count++;}
     return(count==1?1:0,gaps,longest);
    }
    var shapes=Enumerable.Range(0,64).Select(Shape).ToArray();
    var frontier=new List<SwapBranch>{new([],[],[],0,[])};
    var seenPairs=new HashSet<string>();
    int width=Math.Max(12,budget.Beam*2);
    bool Room()=>Budget()&&nodes<maxNodes&&clock.Elapsed.TotalSeconds<until&&!directReview;
    for(int depth=1;depth<=budget.MaxMovedLessons/2 && frontier.Count>0 && Room();depth++){
     var children=new List<SwapBranch>();
     foreach(var parentBranch in frontier){
      if(!Room())break;
      var prior=parentBranch.Path.SelectMany(k=>exchanges[k].Members).ToArray();var priorSet=prior.ToHashSet();
      foreach(int k in parentBranch.Path)Toggle(exchanges[k].Members,true);
      try{
       IEnumerable<int> options=parentBranch.Pending.Length>0?parentBranch.Pending.SelectMany(id=>byUnit[id]):
         parentBranch.Path.Length==0?directSeed.SelectMany(id=>byUnit[id]):parentBranch.People.SelectMany(t=>peopleEx[t]);
       foreach(int k in options.Distinct()){
        if(!Room())break;
        var pair=exchanges[k];if(pair.Members.Any(priorSet.Contains))continue;
        var moved=prior.Concat(pair.Members).ToArray();
        if(moved.Length>Math.Min(budget.MaxVariableLessons,budget.MaxMovedLessons)||2*depth>budget.MaxBlocks)continue;
        var people=moved.Select(i=>old[i].TeacherId).Distinct().ToArray();if(people.Length>budget.MaxTeachers)continue;
        int[] path=[..parentBranch.Path,k];
        // Disjoint permutations commute. Sorted swaps uniquely specify all final placements and blockers.
        string key=string.Join(',',path.Order());if(!seenPairs.Add(key))continue;
        nodes++;if(nodes%128==0)Observe("CONFLICT_GUIDED_SWAPS",depth);
        Toggle(pair.Members,true);
        try{
         var atCapacity=new HashSet<(string,int)>();var masks=new Dictionary<(string,int,string),int>();
         foreach(int i in moved){
          foreach(string r in resources[i])if(occupancy.GetValueOrDefault((r,current[i]))>Capacity(r))atCapacity.Add((r,current[i]));
          foreach(int s in new[]{baseline[i],current[i]}){var t=slots[s];masks.TryAdd((old[i].TeacherId,t.Day,t.Session),baseMasks.GetValueOrDefault((old[i].TeacherId,t.Day,t.Session)));}
         }
         foreach(int i in moved){var t=slots[baseline[i]];masks[(old[i].TeacherId,t.Day,t.Session)]&=~(1<<t.Period);}
         foreach(int i in moved){var t=slots[current[i]];masks[(old[i].TeacherId,t.Day,t.Session)]|=1<<t.Period;}
         var blocked=new HashSet<int>();var why=new List<BlockedBy>();bool dead=false;
         foreach(var (r,s) in atCapacity){
          var free=baseOwners[(r,s)].Where(i=>current[i]==baseline[i]&&!units[unitOf[i]].Locked).ToArray();
          if(free.Length<occupancy[(r,s)]-Capacity(r)){dead=true;break;}
          foreach(int i in free){blocked.Add(unitOf[i]);why.Add(new(r,slots[s],old[i].LessonId,old[i].ClassId,old[i].TeacherId,units[unitOf[i]].Members.Select(j=>old[j].LessonId).ToArray()));}
         }
         // A collision rejects this branch. It identifies relevant blocks, not a proof of infeasibility.
         if(atCapacity.Count>0 && depth<=3) {
          var firstPair=exchanges[path[0]];
          foreach(var root in new[]{firstPair.A,firstPair.B}.Where(u=>directSeed.Contains(u.Id))) {
           int anchor=current[root.Members[0]];
           if(!collisions.TryGetValue((root.Id,anchor),out var counts))
               collisions[(root.Id,anchor)]=counts=new();
           foreach(var (resource,at) in atCapacity)
            foreach(int occupant in baseOwners[(resource,at)].Where(i=>current[i]==baseline[i])){
             var block=units[unitOf[occupant]];
             if(!block.Locked)counts[block.Id]=counts.GetValueOrDefault(block.Id)+1;
             if(chainEvidence!.BranchSamples.Count<32 && !chainEvidence.BranchSamples.Any(x=>x.Root==old[root.Members[0]].LessonId && x.To==slots[anchor] && x.Occupant.Lesson==old[occupant].LessonId && x.Occupant.Resource==resource)){
              var hit=new BlockedBy(resource,slots[at],old[occupant].LessonId,old[occupant].ClassId,old[occupant].TeacherId,block.Members.Select(i=>old[i].LessonId).ToArray());
              chainEvidence.BranchSamples.Add(new(old[root.Members[0]].LessonId,slots[anchor],hit,block.Locked,block.Locked?"FIXED_OCCUPANCY":"CAPACITY"));
             }
            }
          }
         }
         if(dead)continue;
         foreach(int id in directSeed.Where(id=>!units[id].Domain.Contains(current[units[id].Members[0]])))blocked.Add(id);
         int penalty=0;var hurt=new HashSet<string>();
         foreach(var (cell,mask) in masks){
          int originalMask=baseMasks.GetValueOrDefault(cell);var was=shapes[originalMask];var now=shapes[mask];
          int harm=8*Math.Max(0,now.single-was.single)+4*Math.Max(0,now.gap-was.gap)+2*Math.Max(0,now.longest-was.longest)+(mask!=0&&originalMask==0?5:0);
          if(harm>0){hurt.Add(cell.Item1);penalty+=harm;}
         }
         var addedTrace=new List<ChainStep>();
         foreach(var unit in new[]{pair.A,pair.B}){
          var indices=unit.Members;
          var keep=why.Where(w=>indices.Any(i=>resources[i].Contains(w.Resource)&&slots[current[i]]==w.Time)).ToList();
          int firstMember=indices[0];
          foreach(int i in indices){var target=slots[current[i]];foreach(int j in baseOwners[("C:"+old[i].ClassId,current[i])])
            keep.Add(new("C:"+old[i].ClassId,target,old[j].LessonId,old[j].ClassId,old[j].TeacherId,units[unitOf[j]].Members.Select(m=>old[m].LessonId).ToArray()));}
          addedTrace.Add(new(indices.Select(i=>old[i].LessonId).ToArray(),slots[baseline[firstMember]],slots[current[firstMember]],keep.ToArray(),blocked.SelectMany(b=>units[b].Members).Select(i=>old[i].LessonId).ToArray()));
         }
         ChainStep[] trace=[..parentBranch.Trace,..addedTrace];
         if(blocked.Count==0 && penalty==0){
          int count=signatures.Count;
          if(FinalCheck(0) && signatures.Count>count){
           scope=RepairScope(moved,depth*2);AnyFeasible=true;
           chainEvidence!.Exit="VERIFIED_SWAPS";chainEvidence.PlanHash=best.FirstOrDefault(c=>c.Placements.All(l=>current[ids[l.LessonId]]==SlotOf(l)))?.PlanHash;
           chainEvidence.Solution=trace;directReview=fastReview;if(directReview)break;
          }
          hurt.UnionWith(people);
         }
         int rank=10*blocked.Count+penalty+moved.Length;
         children.Add(new(path,blocked.Order().ToArray(),hurt.ToArray(),rank,trace));
        }finally{Toggle(pair.Members,false);}
       }
      }finally{foreach(int k in parentBranch.Path.Reverse())Toggle(exchanges[k].Members,false);}
     }
     var ranked=children.OrderBy(b=>b.Rank).ToArray();
     frontier=ranked.DistinctBy(b=>b.Path[0]).Take(width/3).Concat(ranked).Distinct().Take(width).ToList();
    }
   }
  }
  TryResourceChain();
  SearchScope RepairScope(int[] moved,int blocks)=>new(moved.Length,moved.Select(i=>old[i].TeacherId).Distinct().Count(),moved.Select(i=>old[i].ClassId).Distinct().Count(),moved.Select(i=>source[old[i].LessonId].RoomId).Where(r=>r!="").Distinct().Count(),n-moved.Length,blocks,0,moved.Length,moved.Select(i=>old[i].LessonId).Order().ToArray(),baseReport.Independent!.Coverage.Where(c=>c.Status=="NOT_CHECKED").Select(c=>c.Dimension).ToArray());
  if(useChain && !directReview && Budget() && budget.Nodes>=16){
   phases.Add("DISPLACEMENT_CHAIN");Observe("DISPLACEMENT_CHAIN",0);
   int chainLimit=nodes+Math.Max(1,(budget.Nodes-nodes)/2);
   double deadline=clock.Elapsed.TotalSeconds+Math.Max(0,budget.Seconds-clock.Elapsed.TotalSeconds)*0.6;
   RepairDisplacements(units,unitOf,baseline,old,slots,resources,Capacity,At,directSeed.Order().ToArray(),budget,
    ()=>Budget()&&nodes<chainLimit&&clock.Elapsed.TotalSeconds<deadline,()=>nodes++,assignments=>{
     var moved=assignments.Keys.SelectMany(id=>units[id].Members).ToArray();
     foreach(var (id,anchor) in assignments){
      var u=units[id];for(int j=0;j<u.Members.Length;j++)current[u.Members[j]]=At(u,anchor,j);
     }
     try{
      bool ok=FinalCheck(0);AnyFeasible|=ok;
      if(ok && best.Count>0 && fastReview){
       scope=RepairScope(moved,assignments.Count);
       directReview=true;return true;
      }
      return best.Count>=budget.Alternatives;
     }finally{foreach(int i in moved)current[i]=baseline[i];}
    });
  }
  if(useSat)directReview=customObjective!=null && budget.ReturnFirstRepair && best.Count>0 && n>100;
  if(directReview)stop="FAST_REPAIR_FOUND";
  // Fast K<=3 captures empty moves, exchanges and 3-cycles. Wider CSP repairs can move many teachers/classes.
  int extraCorridors=useSat && n>100?4:0;
  int initialLast=budget.MaxExpansions+extraCorridors;
  int additionalWindows=useSat && budget.FollowBlockers && n>100 && budget.Seconds>5 ? Math.Min(32,Math.Max(0,slots.Length-1)) : 0;
  int lastPass=initialLast+additionalWindows;
  var triedWindows=new HashSet<string>(StringComparer.Ordinal);
  var windowVisits=new Dictionary<int,int>();
  for(int pass=-1;!directReview&&pass<=lastPass&&Budget();pass++){
   if(budget.ReturnFirstRepair && best.Count>0 && (pass>budget.MaxExpansions || n>100 && first.HasValue && clock.Elapsed.TotalSeconds-first.Value>3.0)){
    stop="FAST_REPAIR_FOUND";break;
   }
   int expansion=Math.Clamp(pass,0,budget.MaxExpansions);int k=pass<0?Math.Min(3,budget.MaxMovedLessons):Math.Min(budget.MaxMovedLessons,3+expansion*3);
   if(pass>=budget.MaxExpansions)k=budget.MaxMovedLessons;
   var selected=new List<Unit>();var teachers=new HashSet<string>();int lessonCount=0;
   var choices=units.Where(u=>!u.Locked&&distance[u.Id]<=expansion+1);
   var corridor=new HashSet<int>();
   var observed=new Dictionary<int,int>();
   if(useSat && directSeed.Count>0 && n>100 && pass!=budget.MaxExpansions){
    var root=units[directSeed.Order().ElementAt(Math.Max(0,pass)%directSeed.Count)];
    int start=baseline[root.Members[0]];
    var targetOwners=Enumerable.Range(0,n).Where(i=>resources[i].Intersect(root.Members.SelectMany(j=>resources[j])).Any()).SelectMany(i=>resources[i].Select(r=>(r,s:baseline[i],i))).ToLookup(x=>(x.r,x.s),x=>x.i);
    bool LockedTarget(int a)=>root.Members.SelectMany((i,j)=>resources[i].Select(r=>(r,s:At(root,a,j)))).Any(cell=>targetOwners[cell].Count(i=>units[unitOf[i]].Locked)>=Capacity(cell.r));
    var targets=root.Domain.Where(a=>a!=start&&!LockedTarget(a)).OrderBy(a=>slots[a].Day==slots[start].Day?0:1).ThenBy(a=>Math.Abs(slots[a].Period-slots[start].Period)).ThenBy(a=>a).ToArray();
    if(targets.Length>0){
     int target;
     if(pass<=initialLast)target=targets[(Math.Max(0,pass+1)*3)%targets.Length];
     else{
      int visit=windowVisits.GetValueOrDefault(root.Id);if(visit>=targets.Length)continue;
      // In the extension phase, reserve alternate windows for targets with observed blockers.
      var rankedTargets=targets.OrderByDescending(t=>collisions.GetValueOrDefault((root.Id,t))?.Count??0).ToArray();
      target=rankedTargets[visit];windowVisits[root.Id]=visit+1;
      if(collisions.TryGetValue((root.Id,target),out var found)){
       observed=found;
       chainEvidence?.Count("OBSERVED_BLOCKER_WINDOW");
      }
     }
     var window=root.Members.SelectMany((i,j)=>new[]{baseline[i],At(root,target,j)}).ToHashSet();
     var frontier=new Queue<int>();frontier.Enqueue(root.Id);corridor.Add(root.Id);
     while(frontier.TryDequeue(out int u))foreach(int v in adjacency[u])
      if(!units[v].Locked && units[v].Members.Any(i=>window.Contains(baseline[i])) && corridor.Add(v))frontier.Enqueue(v);
     if(pass>budget.MaxExpansions){
      // Reopen the two teaching sessions around the selected bottleneck for compensating moves.
      var localPeople=corridor.SelectMany(u=>units[u].Members).Select(i=>old[i].TeacherId).ToHashSet();
      var localClasses=corridor.SelectMany(u=>units[u].Members).Select(i=>old[i].ClassId).ToHashSet();
      var times=window.Select(s=>(slots[s].Day,slots[s].Session)).ToHashSet();
      var halo=units.Where(u=>u.Members.Any(i=>times.Contains((old[i].Day,old[i].Session))&&(localPeople.Contains(old[i].TeacherId)||localClasses.Contains(old[i].ClassId)))).Select(u=>u.Id);
      likelyBlockers=halo.ToHashSet();
     }
    }
   }
   if(pass>initialLast && best.Count>0)break;
   var incumbentUnits=best.FirstOrDefault()?.MovedLessonIds.Select(id=>unitOf[ids[id]]).ToHashSet()??[];
   foreach(var u in choices.OrderBy(u=>useSat?(directSeed.Contains(u.Id)?0:incumbentUnits.Contains(u.Id)?1:observed.ContainsKey(u.Id)?2:corridor.Contains(u.Id)?3:4):0).ThenByDescending(u=>observed.GetValueOrDefault(u.Id)).ThenBy(u=>directSeed.Contains(u.Id)?0:budget.FocusRegions&&likelyBlockers.Contains(u.Id)?1:adjacency[u.Id].Any(directSeed.Contains)?2:3).ThenBy(u=>distance[u.Id]).ThenBy(u=>budget.FocusRegions?(u.Id+Math.Max(0,pass)*17)%units.Length:u.Id)){
    var ts=u.Members.Select(i=>old[i].TeacherId).ToArray();if(lessonCount+u.Members.Length>budget.MaxVariableLessons||selected.Count>=budget.MaxBlocks||teachers.Union(ts).Count()>budget.MaxTeachers)continue;
    selected.Add(u);lessonCount+=u.Members.Length;teachers.UnionWith(ts);
   }
   var variable=selected.SelectMany(u=>u.Members).ToHashSet();
   string regionKey=k+"|"+string.Join(",",selected.Select(u=>u.Id).Order());
   if(!triedWindows.Add(regionKey) && pass>initialLast)continue;
   scope=new(variable.Count,teachers.Count,variable.Select(i=>old[i].ClassId).Distinct().Count(),variable.Select(i=>source[old[i].LessonId].RoomId).Where(r=>r!="").Distinct().Count(),n-variable.Count,selected.Count,expansion,k,variable.Select(i=>old[i].LessonId).Order().ToArray(),baseReport.Independent!.Coverage.Where(c=>c.Status=="NOT_CHECKED").Select(c=>c.Dimension).ToArray());
   string phase=pass<0?"FAST_REPAIR":pass==0?"SPARSE_CSP":"LNS_EXPAND_"+expansion;phases.Add(phase);Observe(phase,expansion);
   // Independent phases always start against the same baseline. Incumbent is only a value-ordering hint.
   foreach(int i in variable){Put(i,baseline[i],-1);current[i]=-1;}
   var sparse=selected.ToDictionary(u=>u.Id,u=>u.Domain.Where(a=>CanPlace(u,a)).ToArray());
   var ordered=selected.OrderBy(u=>sparse[u.Id].Length).ThenBy(u=>distance[u.Id]).ThenBy(u=>u.Id).ToArray();
   double passEnd=budget.FocusRegions && pass<budget.MaxExpansions ? clock.Elapsed.TotalSeconds+(budget.Seconds-clock.Elapsed.TotalSeconds)/Math.Max(1,budget.MaxExpansions-pass+1):budget.Seconds;
   int phaseStart=nodes;int phaseLimit=pass<0?Math.Min(budget.Nodes,Math.Max(1,budget.Nodes/8)):pass<budget.MaxExpansions?Math.Min(budget.Nodes,phaseStart+Math.Max(1,budget.Nodes/(budget.MaxExpansions+2))):budget.Nodes;
   if(budget.ShareStateBudget){
    int passesLeft=Math.Max(1,(pass<=initialLast?initialLast:lastPass)-pass+1);
    phaseLimit=nodes+Math.Max(1,(budget.Nodes-nodes)/passesLeft);
   }
   bool interrupted=false,feasible=false,stagnated=false;long startLeaves=leaves;
   int lastImprovement=nodes;
   int patience=Math.Max(512,(phaseLimit-phaseStart)/2);
   bool AdvanceRegion(){
    if(!Budget()||nodes>=phaseLimit||clock.Elapsed.TotalSeconds>=passEnd)return true;
    if(budget.FocusRegions && pass<budget.MaxExpansions && nodes-lastImprovement>=patience){
      stagnated=true;return true;
    }
    return false;
   }
   var hint=best.FirstOrDefault()?.Placements.ToDictionary(l=>l.LessonId,SlotOf);
   bool CanPlace(Unit u,int anchor){
    for(int j=0;j<u.Members.Length;j++){int i=u.Members[j],at=At(u,anchor,j);if(resources[i].Any(r=>occupancy.GetValueOrDefault((r,at))>=Capacity(r)))return false;}
    return true;
   }
   void Dfs(int depth,int moved){
    if(AdvanceRegion()){interrupted=true;return;}
    if(depth==ordered.Length){
     var prior=best.FirstOrDefault()?.PlanHash;feasible|=FinalCheck(expansion);
     if(best.FirstOrDefault()?.PlanHash!=prior)lastImprovement=nodes;
     return;
    }
    var u=ordered[depth];
    foreach(int anchor in sparse[u.Id].OrderBy(s=>s==(hint?.GetValueOrDefault(old[u.Members[0]].LessonId)??baseline[u.Members[0]])?0:s==baseline[u.Members[0]]?1:2).ThenBy(s=>s)){
     if(AdvanceRegion()){interrupted=true;return;}
     nodes++;int delta=u.Members.Select((i,j)=>At(u,anchor,j)!=baseline[i]?1:0).Sum();if(moved+delta>k||!CanPlace(u,anchor))continue;
     for(int j=0;j<u.Members.Length;j++){int i=u.Members[j];current[i]=At(u,anchor,j);Put(i,current[i],1);}
     Dfs(depth+1,moved+delta);
     foreach(int i in u.Members){Put(i,current[i],-1);current[i]=-1;}
     if(nodes%128==0)Observe(phase,expansion);
     if(interrupted)return;
    }
   }
   if(useSat){
    phase="CP_SAT_REGION_"+(pass+1);phases.Add(phase);Observe(phase,expansion);
    // Reserve a turn for other corridors even when this one yields many assignments.
    double until=Math.Min(passEnd,clock.Elapsed.TotalSeconds+(n<=12?8:pass>budget.MaxExpansions?4:2.5));
    try{
     var a=SolveWindow(selected.ToArray(),sparse,k,
       Math.Max(1,phaseLimit-nodes),()=>Math.Max(0,until-clock.Elapsed.TotalSeconds),hint,
       layout=>{Array.Copy(layout,current,n);return FinalCheck(expansion);});
     nodes+=(int)Math.Min(int.MaxValue-nodes,a.Branches+a.Examined);
     interrupted=!a.Exhausted;feasible=a.Accepted>0;
    }catch(Exception e) when(LoadFailure(e)){fallback=LoadReason(e);useSat=false;phases.Add("NATIVE_FALLBACK");}
   }
   if(!useSat)Dfs(0,0);
   if(stagnated){phases.Add(phase+"_NO_IMPROVEMENT");Observe(phase+"_NO_IMPROVEMENT",expansion);}
   foreach(int i in variable){current[i]=baseline[i];Put(i,baseline[i],1);}
   AnyFeasible=feasible;lastExhausted=!interrupted;
   if(pass>=0)proofs.Add(new(scope,!interrupted,feasible,leaves-startLeaves,DataJson.Hash(DataJson.Write(new{scope,budget,CanonicalHash=canonical.Hash,compiled.JsonHash,PolicyHash=school.Hash}))));
   Observe(phase,expansion);
   // Exhaustion with all movable units and full K is a complete certificate for this bounded model.
   if(pass>=0&&!interrupted&&k==budget.MaxMovedLessons&&selected.Count==units.Count(u=>!u.Locked))break;
  }
  if(ct.IsCancellationRequested)stop="STOPPED";else if(clock.Elapsed.TotalSeconds>=budget.Seconds)stop="TIMEOUT";
  if(useSat && (!lastExhausted || proofs.Count==0) && stop=="SCOPE_EXHAUSTED")stop="REGION_LIMIT";
  if(missingTravel!=null && best.Count==0 && stop!="STOPPED" && stop!="TIMEOUT")stop="INPUT_BLOCKED";
  bool proved=missingTravel==null&&lastExhausted&&proofs.Count>0&&stop=="SCOPE_EXHAUSTED";
  bool outsideProof=proved && best.Any(c=>c.MovedLessonIds.Length>scope.K || c.MovedLessonIds.Except(scope.VariableLessonIds).Any());
  string status=outsideProof?"FEASIBLE":proved?(AnyFeasible?"OPTIMAL":"INFEASIBLE"):best.Count>0||baseReport.Valid?"FEASIBLE":"UNKNOWN";
  string outcome=best.Count>0?"FEASIBLE_FOR_REVIEW":baseReport.Valid&&softBase==0?"NO_CHANGE_NEEDED":baseReport.Valid?"NO_IMPROVEMENT_FOUND":"NO_FEASIBLE_FOUND";
  var evidence=new SolverEvidence(Version,budget.Seed,canonical.Hash,compiled.JsonHash,school.Version,school.WishCalendar.Version,DataJson.Hash(DataJson.Write(new{input.TenantId,draft.DatasetVersion,input.Command.ContentHash,school.Hash,compiled.JsonHash,budget,Version})),first,peakMemory,Process.GetCurrentProcess().PeakWorkingSet64,rejected,scope,proofs.ToArray(),best.FirstOrDefault()?.LexicographicObjective??(baseReport.Valid?baseObjective:[]),phases.ToArray()){MissingData=missingTravel,RegionalAttempts=attempts.ToArray(),FallbackReason=fallback,Chain=chainEvidence,PhaseEntries=phaseEntries.ToArray(),Rejections=rejections,BaselineVersion=draft.DatasetVersion,WishRevision=compiled.Revision,CompilerVersion=compiled.RuleVersion};
  Observe(stop,scope.Expansion);
  return new(stop,outcome,nodes,clock.Elapsed.TotalSeconds,scope.Expansion,baseReport.Valid,best.ToArray(),school.Hash,data.NormalizedHash,input.Command.ContentHash){ActualEngineId=attempts.Count>0?(useChain?"CHAIN+CP-SAT":"CP-SAT"):"CSP",BaselineSoftPenalty=softBase,SolverStatus=status,Evidence=evidence};
 }
}

