using Tkb.Data;
namespace Tkb.Engine;

public static class PlanOperationCompiler
{
    public const string Version="tkb.operations.v2";
    public static PlanStep[] Compile(LessonPlacement[] baseline, LessonPlacement[] candidate, ValidationContext? context=null)
    {
        var original=baseline.ToDictionary(l=>l.LessonId);
        var final=candidate.ToDictionary(l=>l.LessonId);
        if(!original.Keys.ToHashSet().SetEquals(final.Keys))throw new InvalidDataException("Sai tập mã tiết.");
        foreach(var l in candidate){
            var b=original[l.LessonId];
            if(l with{Day=b.Day,Session=b.Session,Period=b.Period}!=b)throw new InvalidDataException("Tiết đã đổi phân công hoặc tuần.");
        }
        var changed=baseline.Where(l=>l!=final[l.LessonId]).OrderBy(l=>l.LessonId,StringComparer.Ordinal).ToArray();
        var groups=context==null?new[]{changed}:Dependencies(changed,context);
        var steps=new List<PlanStep>(changed.Length*2);
        foreach(var group in groups){
            foreach(var l in group) steps.Add(new(steps.Count+1,"GỠ",l.LessonId,l.TeacherId,l.ClassId,l.SubjectId,new(l.Day,l.Session,l.Period),null));
            foreach(var b in group){var l=final[b.LessonId];steps.Add(new(steps.Count+1,"ĐẶT",l.LessonId,l.TeacherId,l.ClassId,l.SubjectId,null,new(l.Day,l.Session,l.Period)));}
        }
        return steps.ToArray();
    }

    // Group conservatively even when uses of the same resource happen at different times.
    // Thus completing one component cannot consume a seat required by the next component.
    static LessonPlacement[][] Dependencies(LessonPlacement[] changed,ValidationContext context)
    {
        var parent=Enumerable.Range(0,changed.Length).ToArray();
        int Root(int i){while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}return i;}
        var owners=new Dictionary<(string,string),int>();
        void Link(int i,string kind,string key){if(owners.TryGetValue((kind,key),out int j))parent[Root(i)]=Root(j);else owners[(kind,key)]=i;}
        var lessons=context.Snapshot.Lessons.ToDictionary(l=>l.LessonId);
        var equipment=context.School.LessonResources.ToDictionary(l=>l.LessonId);
        var blocks=context.School.LessonBlocks.SelectMany(b=>b.LessonIds.Select(id=>(id,b.BlockId))).ToLookup(x=>x.id,x=>x.BlockId);
        for(int i=0;i<changed.Length;i++){
            var l=changed[i];Link(i,"GV",l.TeacherId);Link(i,"Lớp",l.ClassId);
            var room=lessons[l.LessonId].RoomId;if(room.Length>0)Link(i,"Phòng",room);
            if(equipment.TryGetValue(l.LessonId,out var e))foreach(string id in e.ResourceIds)Link(i,"Thiết bị",id);
            foreach(string id in blocks[l.LessonId])Link(i,"Khối",id);
        }
        return changed.Select((l,i)=>(l,i)).GroupBy(x=>Root(x.i)).Select(g=>g.Select(x=>x.l).ToArray()).ToArray();
    }

    public static bool TryRead(PlanStep[] steps,out (PlanStep Source,PlanStep Destination)[] moves,out PlanStep[][] groups)
    {
        moves=[];groups=[];var held=new Dictionary<string,PlanStep>();var removed=new HashSet<string>();
        var pairs=new List<(PlanStep,PlanStep)>();var result=new List<PlanStep[]>();int start=0;
        for(int i=0;i<steps.Length;i++){
            var op=steps[i];
            if(op.Step!=i+1||string.IsNullOrWhiteSpace(op.LessonId))return false;
            if(op.Action=="GỠ"){
                if(op.From is not {Valid:true} || op.To!=null || !removed.Add(op.LessonId))return false;
                held.Add(op.LessonId,op);
            }else{
                if(op.Action!="ĐẶT"||op.To is not {Valid:true}||op.From!=null||!held.Remove(op.LessonId,out var before)||
                   before.From==op.To||before.TeacherId!=op.TeacherId||before.ClassId!=op.ClassId||before.SubjectId!=op.SubjectId)return false;
                pairs.Add((before,op));
                if(held.Count==0){result.Add(steps[start..(i+1)]);start=i+1;}
            }
        }
        if(held.Count!=0)return false;
        moves=pairs.OrderBy(p=>p.Item1.Step).ToArray();groups=result.ToArray();return true;
    }
}

