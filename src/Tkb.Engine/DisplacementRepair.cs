using Tkb.Data;
using TKBTinhNguoi;

namespace Tkb.Engine;

public static partial class LayeredSolver
{
    public sealed record BlockedBy(string Resource,Slot Time,string Lesson,string Class,string Teacher,string[] Block);
    public sealed record ChainStep(string[] Block,Slot From,Slot To,BlockedBy[] Occupants,string[] Waiting);
    public sealed record BranchObservation(string Root,Slot To,BlockedBy Occupant,bool Locked,string Rejection);
    public sealed class ChainEvidence
    {
        public Dictionary<string,int> Counts {get;init;}=new();
        public List<BranchObservation> BranchSamples {get;init;}=[];
        public List<BlockedBy> Examples {get;init;}=[];
        public ChainStep[] Solution {get;set;}=[];
        public string? PlanHash {get;set;}
        public int PeakFrontier {get;set;}
        public int PatchEntries {get;set;}
        public int WholeScheduleCopiesDuringExpansion {get;set;}
        public string Exit {get;set;}="NOT_ENTERED";
        public void Count(string key)=>Counts[key]=Counts.GetValueOrDefault(key)+1;
    }
    sealed record WindowBranch(Dictionary<int,int> Positions,int[] Focus,int Penalty,ChainStep[] Trace);
    // A completed exchange can free the requested hour and still leave a colleague with
    // an isolated lesson. Re-index just the changed units, then start a second exchange
    // against that actual schedule. A unit may participate in more than one round.
    static bool RepairWindowComponents(Unit[] units,int[] unitOf,int[] baseline,LessonPlacement[] lessons,Slot[] slots,
        string[][] resources,Func<string,int> capacity,Func<Unit,int,int,int> at,int[] seeds,SearchLimits limits,int morningLast,int afternoonFirst,
        Func<bool> available,Action visit,Func<Dictionary<int,int>,string?> verify,ChainEvidence evidence)
    {
        var owners=Enumerable.Range(0,lessons.Length).SelectMany(i=>resources[i].Select(r=>(key:(r,baseline[i]),i))).ToLookup(x=>x.key,x=>x.i);
        var people=Enumerable.Range(0,lessons.Length).ToLookup(i=>lessons[i].TeacherId);
        var cap=Math.Min(limits.MaxMovedLessons,limits.MaxVariableLessons);
        var seen=new HashSet<string>();
        var frontier=new List<WindowBranch>{new(new(),seeds,0,[])};
        int[] places=(int[])baseline.Clone();
        (int sessions,int singles,int gaps,int days,int longest,int noon,int split,int weekend) Quality(IEnumerable<int> times){
            var rows=times.Select(s=>slots[s]).ToArray();var groups=rows.GroupBy(s=>(s.Day,s.Session)).ToArray();
            var lengths=groups.Select(g=>g.Select(s=>s.Period).Distinct().Order().ToArray()).ToArray();
            var days=rows.GroupBy(s=>s.Day).ToArray();
            return(groups.Length,lengths.Count(p=>p.Length==1),lengths.Sum(p=>p[^1]-p[0]+1-p.Length),days.Length,
                lengths.SelectMany(p=>p.Zip(p.Skip(1),(a,b)=>b-a-1)).DefaultIfEmpty().Max(),
                days.Count(g=>g.Any(s=>s.Session=="AM"&&s.Period==morningLast)&&g.Any(s=>s.Session=="PM"&&s.Period==afternoonFirst)),days.Count(g=>g.Select(s=>s.Session).Distinct().Count()>1),rows.Count(s=>s.Day==7));
        }
        var originalQuality=people.ToDictionary(g=>g.Key,g=>Quality(g.Select(i=>baseline[i])));
        var originalSessions=lessons.GroupBy(l=>(l.TeacherId,l.Day,l.Session)).ToDictionary(g=>g.Key,g=>g.Select(l=>l.Period).ToArray());
        static int Gap(int[] periods)=>periods.Length<2?0:periods.Max()-periods.Min()+1-periods.Length;
        for(int round=0;round<4 && frontier.Count>0 && available();round++){
            var children=new List<WindowBranch>();
            foreach(var parent in frontier){
                if(!available())break;
                foreach(var (id,pos) in parent.Positions)for(int j=0;j<units[id].Members.Length;j++)places[units[id].Members[j]]=at(units[id],pos,j);
                var changed=parent.Positions.Keys.SelectMany(id=>units[id].Members).ToArray();
                var additional=changed.SelectMany(i=>resources[i].Select(r=>(key:(r,places[i]),i))).ToLookup(x=>x.key,x=>x.i);
                foreach(var root in parent.Focus.Distinct().Where(id=>!units[id].Locked)){
                    var seed=units[root];int origin=places[seed.Members[0]];
                    foreach(var dest in seed.Domain){
                        if(!available())break;
                        if(origin==dest)continue;
                        var permutation=new Dictionary<int,int>();bool ok=true;
                        for(int j=0;j<seed.Members.Length;j++){
                            int a=places[seed.Members[j]],b=at(seed,dest,j);
                            if(!permutation.TryAdd(a,b)||!permutation.TryAdd(b,a)){ok=false;break;}
                        }
                        if(!ok)continue;
                        var next=new Dictionary<int,int>(parent.Positions);
                        var queue=new Queue<int>();queue.Enqueue(root);var collect=new HashSet<int>{root};var trail=new List<ChainStep>();
                        while(queue.TryDequeue(out int id)){
                            if(!available()){ok=false;break;}visit();
                            var u=units[id];int from=places[u.Members[0]];
                            if(u.Locked||!permutation.TryGetValue(from,out int to)||!u.Domain.Contains(to)){ok=false;break;}
                            if(to==baseline[u.Members[0]])next.Remove(id);else next[id]=to;
                            var blockers=new List<BlockedBy>();
                            for(int j=0;j<u.Members.Length&&ok;j++){
                                int i=u.Members[j],s=at(u,to,j);
                                if(!permutation.TryGetValue(places[i],out int map)||map!=s){ok=false;break;}
                                foreach(string r in resources[i]){
                                    if(capacity(r)!=1){ok=false;break;}
                                    foreach(int other in owners[(r,s)].Where(x=>places[x]==baseline[x]).Concat(additional[(r,s)]).Distinct()){
                                        int occupant=unitOf[other];
                                        blockers.Add(new(r,slots[s],lessons[other].LessonId,lessons[other].ClassId,lessons[other].TeacherId,units[occupant].Members.Select(x=>lessons[x].LessonId).ToArray()));
                                        if(collect.Add(occupant))queue.Enqueue(occupant);
                                    }
                                }
                            }
                            if(collect.Sum(b=>units[b].Members.Length)>cap*2){ok=false;break;}
                            trail.Add(new(u.Members.Select(i=>lessons[i].LessonId).ToArray(),slots[from],slots[to],blockers.ToArray(),queue.SelectMany(b=>units[b].Members.Select(i=>lessons[i].LessonId)).ToArray()));
                            if(!ok)break;
                        }
                        int size=next.Keys.Sum(b=>units[b].Members.Length);
                        if(!ok||size==0||size>cap||next.Count>limits.MaxBlocks)continue;
                        var affected=next.Keys.SelectMany(b=>units[b].Members).Select(i=>lessons[i].TeacherId).Distinct().ToArray();
                        if(affected.Length>limits.MaxTeachers||!seen.Add(string.Join(",",next.OrderBy(x=>x.Key).Select(x=>$"{x.Key}:{x.Value}"))))continue;
                        int SlotFor(int i)=>next.TryGetValue(unitOf[i],out int anchor)?at(units[unitOf[i]],anchor,Array.IndexOf(units[unitOf[i]].Members,i)):baseline[i];
                        var needs=new HashSet<int>();int penalty=0;
                        foreach(var t in affected){
                            var rows=people[t].Select(SlotFor).ToArray();var q=Quality(rows);var b=originalQuality[t];
                            int cost=Math.Max(0,q.sessions-b.sessions)*8+Math.Max(0,q.singles-b.singles)*6+Math.Max(0,q.gaps-b.gaps)*5+Math.Max(0,q.days-b.days)*6+
                                Math.Max(0,q.longest-b.longest)*4+Math.Max(0,q.noon-b.noon)*3+Math.Max(0,q.split-b.split)*2+Math.Max(0,q.weekend-b.weekend);
                            foreach(var g in rows.Select(i=>slots[i]).GroupBy(s=>(t,s.Day,s.Session))){
                                var previous=originalSessions.GetValueOrDefault(g.Key)??[];var now=g.Select(s=>s.Period).ToArray();
                                cost+=Math.Max(0,Gap(now)-Gap(previous))*4+(now.Length==1&&previous.Length!=1?8:0);
                            }
                            if(cost>0){penalty+=cost;needs.UnionWith(people[t].Select(i=>unitOf[i]));}
                        }
                        var trace=parent.Trace.Concat(trail).ToArray();
                        // Even a positive heuristic can be valid for the requesting teacher.
                        if(penalty<=4 || needs.Count==0){
                            string? hash=verify(next);
                            if(hash!=null){evidence.PlanHash=hash;evidence.Solution=trace;evidence.Exit="VERIFIED_WINDOW_"+(round+1);return true;}
                        }
                        if(needs.Count==0)needs.UnionWith(affected.SelectMany(t=>people[t]).Select(i=>unitOf[i]));
                        foreach(int mandatory in seeds.Where(id=>!units[id].Domain.Contains(next.GetValueOrDefault(id,baseline[units[id].Members[0]]))))needs.Add(mandatory);
                        if(needs.Count>0)children.Add(new(next,needs.Order().ToArray(),penalty*4+size,trace));
                    }
                }
                foreach(int i in changed)places[i]=baseline[i];
            }
            frontier=children.OrderBy(b=>b.Penalty).Take(Math.Clamp(limits.Beam,8,32)).ToList();
        }
        return false;
    }

    sealed record Reservation(int Unit,int Anchor,BlockedBy[] Blockers,int[] Waiting);
    sealed record Branch(Reservation[] Moves,int[] Pending,int Cost,int Harm,int Moved,bool Compensation);

    private static void FollowDisplacements(Unit[] units,int[] unitOf,int[] baseline,LessonPlacement[] lessons,Slot[] slots,
        string[][] resources,Func<string,int> capacity,Func<Unit,int,int,int> at,int[] seeds,SearchLimits limits,
        Func<bool> available,Action visit,Func<Dictionary<int,int>,string?> verify,ChainEvidence evidence)
    {
        var owners=Enumerable.Range(0,lessons.Length).SelectMany(i=>resources[i].Select(r=>(key:(r,baseline[i]),i))).ToLookup(x=>x.key,x=>x.i);
        var teacherRows=Enumerable.Range(0,lessons.Length).ToLookup(i=>lessons[i].TeacherId);
        var footprints=new Dictionary<(int,int),(string resource,int slot)[]>();
        (string resource,int slot)[] Footprint(int id,int anchor){
            if(!footprints.TryGetValue((id,anchor),out var value))
                footprints[(id,anchor)]=value=units[id].Members.SelectMany((i,j)=>resources[i].Select(r=>(r,at(units[id],anchor,j)))).ToArray();
            return value;
        }
        (int single,int gaps) Shape(IEnumerable<int> times){
            var ps=times.Distinct().Order().ToArray();
            return(ps.Length==1?1:0,ps.Length==0?0:ps[^1]-ps[0]+1-ps.Length);
        }
        var originalShape=lessons.GroupBy(l=>(l.TeacherId,l.Day,l.Session)).ToDictionary(g=>g.Key,g=>Shape(g.Select(l=>l.Period)));
        string[] Harmed(Reservation[] moves,int[] pending,out int penalty){
            var positions=new Dictionary<int,int>();
            foreach(var m in moves)for(int j=0;j<units[m.Unit].Members.Length;j++)positions[units[m.Unit].Members[j]]=at(units[m.Unit],m.Anchor,j);
            foreach(int u in pending)foreach(int i in units[u].Members)positions[i]=-1;
            var people=new List<string>();penalty=0;
            foreach(string t in positions.Keys.Select(i=>lessons[i].TeacherId).Distinct()){
                int delta=0;
                var times=teacherRows[t].Select(i=>positions.GetValueOrDefault(i,baseline[i])).Where(s=>s>=0).Select(s=>slots[s]);
                foreach(var g in times.GroupBy(s=>(t,s.Day,s.Session))){
                    var was=originalShape.GetValueOrDefault(g.Key);var now=Shape(g.Select(s=>s.Period));
                    delta+=8*Math.Max(0,now.single-was.single)+4*Math.Max(0,now.gaps-was.gaps);
                }
                if(delta>0)people.Add(t);penalty+=delta;
            }
            return people.ToArray();
        }
        string Key(Branch b)=>string.Join(",",b.Moves.OrderBy(m=>m.Unit).Select(m=>$"{m.Unit}:{m.Anchor}"))+"|"+string.Join(",",b.Pending.Order())+"|"+b.Compensation;
        string[] Ids(int unit)=>units[unit].Members.Select(i=>lessons[i].LessonId).ToArray();
        var mandatory=units.Where(u=>!u.Domain.Contains(baseline[u.Members[0]])).Select(u=>u.Id).ToArray();
        var roots=mandatory.Length>0?[mandatory]:seeds.Where(u=>!units[u].Locked).Select(u=>new[]{u}).ToArray();
        var frontier=roots.Select(r=>new Branch([],r,0,0,0,false)).ToList();
        var seen=new HashSet<string>();int width=Math.Clamp(limits.Beam,4,48);
        var cap=Math.Min(limits.MaxMovedLessons,limits.MaxVariableLessons);
        evidence.Exit="FRONTIER_EXHAUSTED";
        while(frontier.Count>0 && available()){
            var next=new List<Branch>();
            foreach(var branch in frontier){
                if(!available())break;
                var active=branch.Moves.Select(m=>m.Unit).Concat(branch.Pending).ToHashSet();
                var reserved=branch.Moves.SelectMany(m=>Footprint(m.Unit,m.Anchor)).ToLookup(k=>k);
                var pending=branch.Pending;
                if(pending.Length==0){
                    var verified=verify(branch.Moves.ToDictionary(m=>m.Unit,m=>m.Anchor));
                    if(verified!=null){
                        evidence.PlanHash=verified;
                        evidence.Solution=branch.Moves.Select(m=>new ChainStep(Ids(m.Unit),slots[baseline[units[m.Unit].Members[0]]],slots[m.Anchor],m.Blockers,m.Waiting.SelectMany(Ids).ToArray())).ToArray();
                        evidence.Exit="VERIFIED";return;
                    }
                    evidence.Count("complete-rejected");
                    if(branch.Compensation || branch.Moved>=cap)continue;
                    var harmed=Harmed(branch.Moves,[],out _);
                    foreach(var id in harmed.SelectMany(t=>teacherRows[t]).Select(i=>unitOf[i]).Distinct().Where(i=>!active.Contains(i)&&!units[i].Locked)){
                        var repair=branch with{Pending=[id],Compensation=true};
                        if(seen.Add(Key(repair))){next.Add(repair);evidence.Count("colleague-repair");}
                    }
                    continue;
                }
                int idToPlace=pending.OrderBy(i=>units[i].Domain.Length).ThenBy(i=>i).First();
                var unit=units[idToPlace];
                foreach(var anchor in unit.Domain){
                    if(!available())break;
                    if(anchor==baseline[unit.Members[0]] && !branch.Moves.Any())continue;
                    visit();
                    var variants=new List<HashSet<int>>{new()};
                    var reasons=new List<(int unit,BlockedBy reason)>();
                    foreach(var group in Footprint(unit.Id,anchor).GroupBy(x=>x)){
                        var key=group.Key;int room=capacity(key.resource)-reserved[key].Count()-group.Count();
                        if(room<0){evidence.Count("reserved:"+key.resource[..1]);variants.Clear();break;}
                        var occupants=owners[key].Where(i=>!active.Contains(unitOf[i])).ToArray();
                        if(occupants.Length<=room)continue;
                        foreach(int i in occupants){
                            var blocker=new BlockedBy(key.resource,slots[key.slot],lessons[i].LessonId,lessons[i].ClassId,lessons[i].TeacherId,Ids(unitOf[i]));
                            reasons.Add((unitOf[i],blocker));evidence.Count((units[unitOf[i]].Locked?"locked:":"occupied:")+key.resource[..1]);
                            if(evidence.Examples.Count<16 && !evidence.Examples.Any(b=>b.Lesson==blocker.Lesson&&b.Resource==key.resource))evidence.Examples.Add(blocker);
                        }
                        var choices=new List<HashSet<int>>();
                        var candidates=occupants.Select(i=>unitOf[i]).Distinct().Where(i=>!units[i].Locked).OrderBy(i=>units[i].Domain.Length).ToArray();
                        void Choose(int start,HashSet<int> selected){
                            if(choices.Count>=width || !available())return;
                            if(occupants.Count(i=>!selected.Contains(unitOf[i]))<=room){choices.Add(new(selected));return;}
                            for(int k=start;k<candidates.Length;k++)if(selected.Add(candidates[k])){
                                Choose(k+1,selected);selected.Remove(candidates[k]);if(choices.Count>=width)break;
                            }
                        }
                        foreach(var v in variants)Choose(0,v);
                        variants=choices;if(variants.Count==0)break;
                    }
                    foreach(var add in variants){
                        var activeNext=active.Concat(add).ToArray();
                        int moved=activeNext.Sum(i=>units[i].Members.Length);
                        if(moved>cap || activeNext.Length>limits.MaxBlocks || activeNext.SelectMany(id=>units[id].Members).Select(i=>lessons[i].TeacherId).Distinct().Count()>limits.MaxTeachers){evidence.Count("scope-or-K");continue;}
                        var waiting=pending.Where(i=>i!=unit.Id).Concat(add.Order()).ToArray();
                        var step=new Reservation(unit.Id,anchor,reasons.Where(r=>add.Contains(r.unit)).Select(r=>r.reason).ToArray(),waiting);
                        var moves=branch.Moves.Append(step).ToArray();
                        Harmed(moves,waiting,out int harm);
                        var child=new Branch(moves,waiting,waiting.Length*12+harm+moved,harm,moved,branch.Compensation);
                        if(!seen.Add(Key(child))){evidence.Count("duplicate");continue;}
                        evidence.PatchEntries+=moves.Length;
                        next.Add(child);
                    }
                }
            }
            // Retain the best continuation of distinct root destinations first, then fill by quality.
            var ranked=next.OrderBy(b=>b.Cost).ThenBy(b=>b.Harm).ThenBy(b=>b.Moved).ToArray();
            var diverse=ranked.DistinctBy(b=>(b.Moves.FirstOrDefault()?.Unit,b.Moves.FirstOrDefault()?.Anchor)).Take(width/2);
            frontier=diverse.Concat(ranked).Distinct().Take(width).ToList();
            evidence.PeakFrontier=Math.Max(evidence.PeakFrontier,frontier.Count);
        }
        // Try a common three-window permutation. Following owners recursively keeps all other
        // lessons fixed and can exchange a double with several independent single periods.
        foreach(int root in seeds){
            var seed=units[root];int orig=baseline[seed.Members[0]];
            foreach(int dest in seed.Domain.Where(s=>s!=orig)){
                for(int via=0;via<slots.Length && available();via++){
                    if(via==orig||via==dest)continue;
                    var permutation=new Dictionary<int,int>();bool ok=true;
                    for(int j=0;j<seed.Members.Length;j++){
                        int a=baseline[seed.Members[j]],b=at(seed,dest,j),c=at(seed,via,j);
                        if(c<0 || !permutation.TryAdd(a,b) || !permutation.TryAdd(b,c) || !permutation.TryAdd(c,a)){ok=false;break;}
                    }
                    if(!ok)continue;
                    var queue=new Queue<int>(mandatory.Prepend(root).Distinct());var active=queue.ToHashSet();
                    var anchors=new Dictionary<int,int>();var trace=new List<ChainStep>();
                    while(ok && queue.TryDequeue(out int id)){
                        if(!available()){evidence.Exit="PHASE_BUDGET";return;}
                        visit();var u=units[id];int start=baseline[u.Members[0]];
                        if(u.Locked || !permutation.TryGetValue(start,out int to) || !u.Domain.Contains(to)){ok=false;break;}
                        anchors[id]=to;var ties=new List<BlockedBy>();
                        for(int j=0;j<u.Members.Length&&ok;j++){
                            int i=u.Members[j],s=at(u,to,j);
                            if(!permutation.TryGetValue(baseline[i],out int expected)||expected!=s){ok=false;break;}
                            foreach(var r in resources[i]){
                                // The general branch search above handles alternative shared-capacity holders.
                                if(capacity(r)!=1){ok=false;break;}
                                foreach(int holder in owners[(r,s)]){
                                    int next=unitOf[holder];ties.Add(new(r,slots[s],lessons[holder].LessonId,lessons[holder].ClassId,lessons[holder].TeacherId,Ids(next)));
                                    if(active.Add(next))queue.Enqueue(next);
                                }
                            }
                        }
                        if(active.Count>limits.MaxBlocks || active.Sum(b=>units[b].Members.Length)>cap ||
                           active.SelectMany(b=>units[b].Members).Select(i=>lessons[i].TeacherId).Distinct().Count()>limits.MaxTeachers)ok=false;
                        if(ok)trace.Add(new(Ids(id),slots[start],slots[to],ties.ToArray(),queue.SelectMany(Ids).ToArray()));
                    }
                    if(!ok)continue;
                    var hash=verify(anchors);
                    if(hash!=null){evidence.PlanHash=hash;evidence.Solution=trace.ToArray();evidence.Exit="VERIFIED_CYCLE";return;}
                }
                if(!available())break;
            }
            if(!available())break;
        }
        if(!available())evidence.Exit="PHASE_BUDGET";
    }

    // A unit is either at its original anchor, waiting to be placed, or assigned
    // to a new anchor. Placing a unit can displace the original occupants of all
    // of its resources, including a teacher who is teaching a different class.
    private static void RepairDisplacements(Unit[] units, int[] unitOf, int[] baseline,
        LessonPlacement[] lessons, Slot[] slots, string[][] resources, Func<string, int> capacity,
        Func<Unit, int, int, int> slotAt, int[] seeds, SearchLimits limits,
        Func<bool> available, Action visit, Func<IReadOnlyDictionary<int, int>, bool> accept)
    {
        var mandatory = units.Where(u => !u.Domain.Contains(baseline[u.Members[0]])).Select(u => u.Id).ToArray();
        if (mandatory.Any(id => units[id].Locked || units[id].Domain.Length == 0)) return;
        var original = Enumerable.Range(0, lessons.Length)
            .SelectMany(i => resources[i].Select(r => (Key: (r, baseline[i]), Lesson: i)))
            .ToLookup(x => x.Key, x => x.Lesson);
        var reserved = new Dictionary<(string, int), int>();
        var assignments = new Dictionary<int, int>();
        var destinations = new Dictionary<(int, int), (string, int)[]>();
        (string, int)[] Footprint(Unit unit, int anchor)
        {
            if (!destinations.TryGetValue((unit.Id, anchor), out var keys))
            {
                keys = unit.Members.SelectMany((i, j) => resources[i].Select(r => (r, slotAt(unit, anchor, j)))).ToArray();
                destinations[(unit.Id, anchor)] = keys;
            }
            return keys;
        }
        var cap = Math.Min(limits.MaxMovedLessons, limits.MaxVariableLessons);
        bool InBudget(HashSet<int> active, int depth) =>
            active.Count <= limits.MaxBlocks && active.Sum(id => units[id].Members.Length) <= depth &&
            active.SelectMany(id => units[id].Members).Select(i => lessons[i].TeacherId).Distinct().Count() <= limits.MaxTeachers;

        // Rank edges by the change to that teacher's day. A placement in an
        // existing teaching session is usually easier to repair than a new trip.
        var teacherRows = Enumerable.Range(0, lessons.Length).ToLookup(i => lessons[i].TeacherId);
        var ranks = new Dictionary<(int, int), int>();
        int Rank(Unit u, int anchor)
        {
            if (ranks.TryGetValue((u.Id, anchor), out int value)) return value;
            int Score(IEnumerable<int> times)
            {
                int score = 0;
                foreach (var g in times.Select(s => slots[s]).Distinct().GroupBy(t => (t.Day, t.Session)))
                {
                    var ps = g.Select(t => t.Period).ToArray();
                    score += 20 + (ps.Length == 1 ? 16 : 0) + 10 * (ps.Max() - ps.Min() + 1 - ps.Length);
                }
                return score;
            }
            foreach (var members in u.Members.Select((i,j)=>(i,j)).GroupBy(x=>lessons[x.i].TeacherId))
            {
                var rows = teacherRows[members.Key].ToArray();
                var next = rows.Except(u.Members).Select(i=>baseline[i])
                    .Concat(members.Select(x=>slotAt(u,anchor,x.j)));
                value += Score(next) - Score(rows.Select(i=>baseline[i]));
            }
            return ranks[(u.Id,anchor)] = value;
        }
        bool Place(int[] pending, HashSet<int> active, int depth, ref int allowance)
        {
            if (!available() || allowance <= 0) return false;
            if (pending.Length == 0) return accept(assignments);
            int id = pending[0];
            var unit = units[id];
            var options = new List<(int Anchor, int[] Blockers, int Cost, int FillsHole, int Quality)>();
            foreach (int anchor in unit.Domain)
            {
                if (anchor == baseline[unit.Members[0]]) continue;
                var blockers = new HashSet<int>();
                bool possible = true;
                foreach (var group in Footprint(unit, anchor).GroupBy(key => key))
                {
                    var key = group.Key;
                    int room = capacity(key.Item1) - reserved.GetValueOrDefault(key) - group.Count();
                    if (room < 0) { possible = false; break; }
                    var occupants = original[key].Where(i => !active.Contains(unitOf[i])).ToArray();
                    int excess = occupants.Length - room;
                    if (excess <= 0) continue;
                    // For a shared resource, displace only the required capacity.
                    foreach (int i in occupants.OrderByDescending(i => blockers.Contains(unitOf[i])))
                    {
                        if (units[unitOf[i]].Locked) continue;
                        blockers.Add(unitOf[i]);
                        if (--excess == 0) break;
                    }
                    if (excess > 0) { possible = false; break; }
                }
                if (!possible) continue;
                int cost = blockers.Sum(b => units[b].Members.Length);
                if (cost + active.Sum(b => units[b].Members.Length) > depth) continue;
                int hole = active.Any(b => oldClass(b) == oldClass(id) && baseline[units[b].Members[0]] == anchor) ? 0 : 1;
                options.Add((anchor, blockers.OrderBy(b => units[b].Domain.Length).ThenBy(b => b).ToArray(), cost, hole, Rank(unit,anchor)));
            }
            foreach (var opt in options.OrderBy(o => o.FillsHole).ThenBy(o => o.Quality + o.Cost * 5).ThenBy(o => o.Cost).ThenBy(o => o.Anchor))
            {
                if (!available() || allowance <= 0) break;
                var next = active.Union(opt.Blockers).ToHashSet();
                if (!InBudget(next, depth)) continue;
                visit();
                allowance--;
                assignments.Add(id, opt.Anchor);
                var target = Footprint(unit, opt.Anchor);
                foreach (var key in target) reserved[key] = reserved.GetValueOrDefault(key) + 1;
                var tail = pending.Skip(1).Concat(opt.Blockers).ToArray();
                bool done = Place(tail, next, depth, ref allowance);
                foreach (var key in target) if (--reserved[key] == 0) reserved.Remove(key);
                assignments.Remove(id);
                if (done) return true;
            }
            return false;
        }
        string oldClass(int id) => lessons[units[id].Members[0]].ClassId;
        var roots = mandatory.Length > 0 ? mandatory.Take(1) : seeds.Where(id => !units[id].Locked);
        // Exchange two equal time windows, following teacher, class and room
        // occupancy across classes. Each displaced block has one corresponding
        // destination, so a long alternating chain costs only one probe per block.
        foreach (int root in roots)
        {
            var seed = units[root];
            int origin = baseline[seed.Members[0]];
            foreach (int target in seed.Domain.Where(s=>s!=origin).OrderBy(s=>Rank(seed,s)))
            {
                if (!available()) return;
                var exchange = new Dictionary<int,int>();
                bool disjoint = true;
                for (int j=0;j<seed.Members.Length;j++)
                {
                    int a=baseline[seed.Members[j]], b=slotAt(seed,target,j);
                    if (!exchange.TryAdd(a,b) || !exchange.TryAdd(b,a)) { disjoint=false;break; }
                }
                if (!disjoint) continue;
                var moves=new Dictionary<int,int>();
                var pending=new Queue<int>(mandatory.Prepend(root).Distinct());
                var active=pending.ToHashSet();
                bool possible=InBudget(active,cap);
                while (possible && pending.TryDequeue(out int next))
                {
                    if (!available()) return;
                    visit();
                    var unit=units[next];
                    if(unit.Locked || !exchange.TryGetValue(baseline[unit.Members[0]],out int dest) ||
                        !unit.Domain.Contains(dest)) {possible=false;break;}
                    moves.Add(next,dest);
                    for(int j=0;j<unit.Members.Length;j++)
                    {
                        int i=unit.Members[j], at=slotAt(unit,dest,j);
                        if(!exchange.TryGetValue(baseline[i],out int mapped) || mapped!=at){possible=false;break;}
                        foreach(string resource in resources[i])
                        {
                            // Shared capacities are handled by the general displacement search.
                            if(capacity(resource)!=1){possible=false;break;}
                            foreach(int other in original[(resource,at)])
                                if(active.Add(unitOf[other]))pending.Enqueue(unitOf[other]);
                        }
                    }
                    possible &= InBudget(active,cap);
                }
                if(possible && accept(moves))return;
            }
        }
        for (int depth = Math.Max(1, mandatory.Sum(id => units[id].Members.Length)); depth <= cap && available(); depth++)
        {
            foreach (int root in roots)
            {
                if (!available()) return;
                var pending = mandatory.Prepend(root).Distinct().ToArray();
                var active = pending.ToHashSet();
                if (!InBudget(active, depth)) continue;
                int allowance = Math.Max(96, Math.Min(2400, limits.Nodes / 5));
                if (Place(pending, active, depth, ref allowance)) return;
            }
        }
    }
}