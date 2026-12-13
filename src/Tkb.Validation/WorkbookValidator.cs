using System.Globalization;
using Tkb.Data;
namespace Tkb.Engine;

public static class WorkbookValidator
{
    public const string Version="tkb.workbook-validator.v1.2.0";
    public static WorkbookValidationReport Check(byte[] bytes,ValidationContext source,WorkbookExpectation expected,bool verifyPublishedChecks=true)
    {
        var impactColumns=expected.ImpactLayout==0?WorkbookColumns.LegacyImpact:WorkbookColumns.Impact;
        var checks=new List<WorkbookCheck>();PlanValidationReport? report=null;
        bool Run(string code,string name,Action action){try{action();checks.Add(new(code,name,true,true,""));return true;}catch(Exception ex)when(ex is InvalidDataException or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or System.Xml.XmlException or IndexOutOfRangeException){checks.Add(new(code,name,true,false,ex.Message));return false;}}
        WorkbookValidationReport Result()=>new("tkb.workbook-validation.v1",Version,checks.Count==14&&checks.All(c=>c.Passed)&&report?.Valid==true,DataJson.Hash(bytes),report?.Binding,checks.ToArray(),report);
        WorkbookEvidence book=null!;var c=DataJson.Read<ValidationContext>(DataJson.Write(source));
        if(!Run("PACKAGE","Gói OOXML, giới hạn, ô literal; không macro/công thức/liên kết ngoài",()=>book=WorkbookEvidence.Read(bytes)))return Result();
        if(!Run("SHEETS","Đủ sheet và cột theo schema v2",()=>{
            var required=c.Snapshot.Activities.Length==0?WorkbookColumns.Required:WorkbookColumns.Required.Concat([WorkbookColumns.ActivitySheet,WorkbookColumns.TeacherCatalogSheet]).ToArray();
            if(c.Snapshot.RestrictedCells is {Length:>0} restricted){
                required=required.Append(SourceRestrictedCell.Sheet).ToArray();
                EqualRows(book!.Rows(SourceRestrictedCell.Sheet,SourceRestrictedCell.Columns),restricted.Select(c=>c.Values()).ToArray(),"miền được phép đổi của lớp");
            }
            Require(book!.Sheets.Keys.SequenceEqual(required),"Thiếu, thừa hoặc đảo sheet bắt buộc.");
            foreach(string name in new[]{"TKB_GV_TRUOC","TKB_GV_SAU","TKB_HS_TRUOC","TKB_HS_SAU","TKB_NHAP"})book.Rows(name,WorkbookColumns.Timetable);
            book.Rows("GO_DAT_TUNG_BUOC",WorkbookColumns.Steps);book.Rows("LENH_DA_CHOT",WorkbookColumns.Command);book.Rows("TAC_DONG",impactColumns);book.Rows("KIEM_DINH",WorkbookColumns.Checks);book.Rows("NHAT_KY",WorkbookColumns.Audit);
            if(c.Snapshot.Activities.Length>0){
                EqualRows(book.Rows(WorkbookColumns.TeacherCatalogSheet,["TeacherId","TeacherName"]),c.Snapshot.Teachers.Select(t=>new[]{t.Id,t.Name}).ToArray(),"danh mục GV gồm người chỉ tham gia hoạt động");
                var expectedActivities=new List<string[]>();
                foreach(var a in c.Snapshot.Activities.OrderBy(a=>a.ActivityId,StringComparer.Ordinal)){
                    foreach(var pair in a.ClassIds.Select((id,i)=>(id,i)))expectedActivities.Add([a.ActivityId,a.Label,a.Week.ToString(CultureInfo.InvariantCulture),a.Day.ToString(CultureInfo.InvariantCulture),a.Session,a.Period.ToString(CultureInfo.InvariantCulture),"CLASS",pair.id,a.SourceCells[pair.i]]);
                    foreach(string id in c.School.ActivityParticipants.Single(p=>p.ActivityId==a.ActivityId&&p.Confirmed).TeacherIds.Order(StringComparer.Ordinal))expectedActivities.Add([a.ActivityId,a.Label,a.Week.ToString(CultureInfo.InvariantCulture),a.Day.ToString(CultureInfo.InvariantCulture),a.Session,a.Period.ToString(CultureInfo.InvariantCulture),"TEACHER",id,""]);
                }
                EqualRows(book.Rows(WorkbookColumns.ActivitySheet,WorkbookColumns.Activities),expectedActivities.ToArray(),"hoạt động cố định và mọi đối tượng tham gia");
            }
        }))return Result();
        var summary=new Dictionary<string,string>();
        if(!Run("BINDING","Dấu vết trường, dataset, lệnh, phương án, phiên bản kiểm định và lần xuất",()=>{
            summary=book!.Rows("TONG_QUAN",["Thuộc tính","Giá trị"]).ToDictionary(r=>r[0],r=>r[1]);
            var values=new Dictionary<string,string>{["Schema"]="tkb.workflow-export.v2",["ExportId"]=expected.ExportId.ToString(),["DraftId"]=expected.DraftId.ToString(),["TenantId"]=c.TenantId.ToString(),["Kind"]=expected.Kind,["DraftRevision"]=expected.DraftRevision.ToString(CultureInfo.InvariantCulture),["Cursor"]=expected.Cursor.ToString(),["MaxCursor"]=expected.MaxCursor.ToString(),["DatasetId"]=c.Command.Draft.DatasetVersion.DatasetId.ToString(),["DatasetRevision"]=c.Command.Draft.DatasetVersion.Revision.ToString(),["OriginalSourceSHA256"]=c.Snapshot.SourceHash,["InputNormalizedHash"]=c.Snapshot.NormalizedHash,["CommandId"]=c.Command.ConfirmedCommandId.ToString(),["CommandHash"]=c.Command.ContentHash,["PolicyHash"]=c.School.Hash,["PlanHash"]=expected.PlanHash,["ValidatorVersion"]=PlanValidator.Version,["WorkbookValidatorVersion"]=Version,["ExportedAtUTC"]=expected.ExportedAt.ToUniversalTime().ToString("O")};
            Require(expected.CertificateHash.Length==64&&summary.GetValueOrDefault("CertificateHash")==expected.CertificateHash,"Chứng nhận không khớp bản lưu server.");
            foreach(var pair in values)Require(summary.GetValueOrDefault(pair.Key)==pair.Value,"Sai dấu vết "+pair.Key);
            Require(expected.Kind is "REVIEW" or "OFFICIAL"&&expected.Cursor>=0&&expected.MaxCursor>=expected.Cursor,"Loại xuất/con trỏ không hợp lệ.");
            Require(!string.IsNullOrWhiteSpace(summary["Trường"])&&!string.IsNullOrWhiteSpace(summary["Người xuất"]),"Thiếu trường/người xuất.");
            Require(expected.Kind!="OFFICIAL"||(summary["DraftState"]=="APPLIED"&&summary["ApprovalState"]=="APPROVED"&&Guid.TryParse(summary["TargetVersionId"],out _)),"Không được gọi bản chưa áp dụng là chính thức.");
       }))return Result();
        NormalizedLesson[] beforeG=[],beforeH=[],afterG=[],afterH=[];PlanStep[] steps=[];string[][] rows=[];
        if(!Run("SOURCE_VIEWS","Hai góc nhìn TRƯỚC đủ LessonId và khớp snapshot bất biến",()=>{beforeG=Lessons("TKB_GV_TRUOC");beforeH=Lessons("TKB_HS_TRUOC");Same(beforeG,beforeH);Same(beforeG,c.Snapshot.Lessons);}))return Result();
        if(!Run("FINAL_VIEWS","Hai góc nhìn SAU đủ tiết, giữ phân công và các tuần ngoài phạm vi",()=>{
            afterG=Lessons("TKB_GV_SAU");afterH=Lessons("TKB_HS_SAU");Same(afterG,afterH);Require(afterG.Length==beforeG.Length,"Sai tổng tiết.");var old=beforeG.ToDictionary(l=>l.LessonId);foreach(var l in afterG){if(!old.TryGetValue(l.LessonId,out var a))throw new InvalidDataException("Mã tiết mới ngoài nguồn.");Require(l with{Day=a.Day,Session=a.Session,Period=a.Period}==a,"Đổi phân công, khóa, phòng hoặc mã nguồn.");if(!c.Command.Draft.Scope.Weeks.Contains(l.Week))Require(l==a,"Đổi tuần ngoài phạm vi chốt.");}
            var merged=c.Snapshot with{Lessons=c.Snapshot.Lessons.Select(l=>afterG.Single(n=>n.LessonId==l.LessonId)).ToArray()};Require(SnapshotIntegrity.Hash(merged)==summary["FinalNormalizedHash"],"Hash lịch cuối không khớp.");
       }))return Result();
        if(!Run("STEP_RECORDS","STT, StepId, nhóm giao dịch, tiền nhiệm và trạng thái tại lúc xuất",()=>{
            rows=book.Rows("GO_DAT_TUNG_BUOC",WorkbookColumns.Steps);Require(expected.MaxCursor<=rows.Length,"MaxCursor ngoài số bước.");var parsed=new List<PlanStep>();int group=0,pool=0;
            foreach(var (r,i) in rows.Select((r,i)=>(r,i))){int ordinal=i+1;if(pool==0)group++;Require(Int(r[0])==ordinal&&r[1]==StepId(expected.DraftId,expected.PlanHash,ordinal).ToString()&&r[2]=="TX-"+group.ToString("000"),"Sai STT/StepId/nhóm.");Require(r[16]==(i==0?"":rows[i-1][1]),"Sai bước tiên quyết.");string state=i<expected.Cursor?"DONE":i<expected.MaxCursor?"UNDONE":"PENDING";Require(r[17]==state&&r[18]==StateLabel(state),"Sai trạng thái ghi nhận.");Require(book.Styles["GO_DAT_TUNG_BUOC"][i+1].All(s=>s==(state=="DONE"?2:state=="UNDONE"?3:0)),"Màu hàng khác trạng thái ghi nhận.");Require(r[6]==c.Snapshot.Teachers.Single(t=>t.Id==r[5]).Name&&Int(r[9])==c.Command.Draft.Scope.Weeks.Single(),"Sai GV/tuần bước.");var op=new PlanStep(ordinal,r[3],r[4],r[5],r[7],r[8],Time(r,10),Time(r,13));Require(op.Action is "GỠ" or "ĐẶT","Sai hành động.");pool+=op.Action=="GỠ"?1:-1;Require(pool>=0,"ĐẶT khi vùng tạm rỗng.");parsed.Add(op);}
            Require(pool==0,"Nhóm giao dịch cuối còn thiếu ĐẶT.");steps=parsed.ToArray();
       }))return Result();
        if(!Run("REPLAY_GV","Phát lại GỠ/ĐẶT từ TKB_GV_TRUOC ra đúng TKB_GV_SAU",()=>Replay(beforeG,afterG,steps)))return Result();
        if(!Run("REPLAY_HS","Phát lại GỠ/ĐẶT từ TKB_HS_TRUOC ra đúng TKB_HS_SAU",()=>Replay(beforeH,afterH,steps)))return Result();
        PlanDocument plan=PlanValidator.Document(c,steps,afterG.Where(l=>c.Command.Draft.Scope.Weeks.Contains(l.Week)).Select(Placement).ToArray());
        if(!Run("PLAN_RULES","Tính lại đủ tiết, phân công, khóa, trùng GV/lớp, quy tắc đã khai báo, hard và bất lợi từng người",()=>{
            Require(PlanValidator.Hash(plan)==expected.PlanHash,"PlanHash đọc từ tệp khác phương án đã chốt.");report=PlanValidator.Check(c,plan);Require(report.Valid,string.Join("; ",report.Findings.Select(f=>f.Code+": "+f.Message)));Require(summary["ValidationReportHash"]==report.ReportHash,"Sai hash biên bản validator.");
            Require(summary.GetValueOrDefault("CandidateHash")==report.Independent!.CandidateHash&&summary.GetValueOrDefault("VerifierVersion")==IndependentVerifier.Version,"Sai hash lịch cuối hoặc verifier.");
            foreach(var item in report.Independent.Coverage)Require(summary.GetValueOrDefault("Coverage."+item.Dimension)==item.Status+": "+item.Detail,"Không được che chiều chưa kiểm tra.");
            Require(summary.GetValueOrDefault("StructuralValidity")==report.Independent.StructuralValidity&&summary.GetValueOrDefault("RequestSatisfaction")==report.Independent.RequestSatisfaction&&summary.GetValueOrDefault("ColleagueProtection")==report.Independent.ColleagueProtection,"Sai kết quả các chiều kiểm định.");
       }))return Result();
        string[][] audit=[];
        if(!Run("AUDIT_TIMES","Thời điểm thực hiện/hoàn tác khớp nhật ký và revision xuất",()=>{
            audit=book.Rows("NHAT_KY",WorkbookColumns.Audit);long previous=-1;int cursor=0;string previousHash="";
            foreach(var a in audit){Require(Int64(a[6])==previous&&Int64(a[7])==previous+1&&Int(a[8])==cursor&&a[12]==previousHash,"Nhật ký thiếu phiên bản/chuỗi hash.");previous++;cursor=Int(a[9]);previousHash=a[13];Require(cursor>=0&&cursor<=steps.Length&&Guid.TryParse(a[0],out _)&&Guid.TryParse(a[1],out _)&&Utc(a[3])<=expected.ExportedAt,"Sai định danh/thời điểm nhật ký.");if(a[4] is "EXECUTE" or "UNDO"){int index=a[4]=="EXECUTE"?Int(a[8]):Int(a[9]);Require(index>=0&&index<rows.Length&&a[5]==rows[index][1]&&Int(a[9])-Int(a[8])==(a[4]=="EXECUTE"?1:-1),"Nhật ký bước sai phụ thuộc.");}}
            Require(previous==expected.DraftRevision&&cursor==expected.Cursor,"Nhật ký không đúng snapshot xuất.");
            foreach(var r in rows){var executed=audit.LastOrDefault(a=>a[5]==r[1]&&a[4]=="EXECUTE");var undone=audit.LastOrDefault(a=>a[5]==r[1]&&a[4]=="UNDO");Require(r[19]==(executed?[3]??"")&&r[20]==(undone?[3]??""),"Thời gian bước không khớp sự kiện thật.");Require(r[17]!="DONE"||executed!=null&&(undone==null||Int64(executed[7])>Int64(undone[7])),"Bước DONE chưa có xác nhận thực hiện.");}
       }))return Result();
        if(!Run("DRAFT_PREFIX","Bản nháp/vùng tạm đúng con trỏ; không nhầm lịch cuối với lịch đang làm",()=>{
            var prefix=RunSteps(beforeG,steps.Take(expected.Cursor));Same(prefix.active.Values.ToArray(),Lessons("TKB_NHAP"));var held=book.Rows("VUNG_TAM",["LessonId","TeacherId","ClassId","SubjectId","Tuần","Thứ nguồn","Buổi nguồn","Tiết nguồn"]);var expectedHeld=prefix.held.Values.OrderBy(l=>l.LessonId,StringComparer.Ordinal).Select(l=>new[]{l.LessonId,l.TeacherId,l.ClassId,l.SubjectId,l.Week.ToString(),l.Day.ToString(),l.Session,l.Period.ToString()}).ToArray();EqualRows(held,expectedHeld,"Vùng tạm");Require(expected.Kind!="OFFICIAL"||(expected.Cursor==steps.Length&&held.Length==0),"Bản nháp dở dang không chính thức.");
       }))return Result();
        if(!Run("COMMAND_RESULTS","Diễn giải vận hành và kết quả từng điều kiện được tính lại",()=>EqualRows(book.Rows("LENH_DA_CHOT",WorkbookColumns.Command),Strings(WorkbookFacts.Commands(c,report!)),"Lệnh đã chốt")))return Result();
        if(!Run("TEACHER_IMPACT","Từng GV: số buổi, tiết đầu/cuối, trống, tiết chuyển và nguyện vọng trước–sau",()=>EqualRows(book.Rows("TAC_DONG",impactColumns),Strings(WorkbookFacts.Impacts(c,plan,report!).Select(row=>row.Take(impactColumns.Length).ToArray()).ToArray()),"Tác động")))return Result();
        if(!Run("METHOD","Công thức, trọng số, miền giờ, phạm vi tính và chú giải màu",()=>EqualRows(book.Rows("CONG_THUC",["Chỉ số / quy ước","Cách tính / giá trị"]),Strings(WorkbookFacts.Methods(c)),"Công thức")))return Result();
        if(verifyPublishedChecks){var published=book.Rows("KIEM_DINH",WorkbookColumns.Checks);try{EqualRows(published,CheckRows(checks.ToArray(),report!.Binding),"Kiểm định");}catch(InvalidDataException ex){checks.Add(new("PUBLISHED_REPORT","Biên bản trong sheet phải khớp các phép kiểm tra thực chạy",true,false,ex.Message));}}
        return Result();

        NormalizedLesson[] Lessons(string sheet)=>book.Rows(sheet,WorkbookColumns.Timetable).Select(r=>{
            var reference=c.Snapshot.Lessons.SingleOrDefault(l=>l.LessonId==r[13])??throw new InvalidDataException("LessonId ngoài nguồn: "+r[13]);
            Require(r[9]==c.Snapshot.Teachers.Single(t=>t.Id==r[1]).Name&&r[10]==c.Snapshot.Classes.Single(t=>t.Id==r[2]).Name&&r[11]==c.Snapshot.Subjects.Single(t=>t.Id==r[3]).Name,"Tên không khớp mã danh mục.");Require(r[8] is "0" or "1","Khóa không hợp lệ.");
            return reference with{SourceKey=r[0],TeacherId=r[1],ClassId=r[2],SubjectId=r[3],Week=Int(r[4]),Day=Int(r[5]),Session=r[6],Period=Int(r[7]),Locked=r[8]=="1",RoomId=r[12]};
        }).ToArray();
    }
    public static string[][] CheckRows(WorkbookCheck[] checks,ValidationBinding b)=>checks.Select(x=>new[]{x.Code,x.Name,x.Required?"Có":"Không",x.Passed?"Đạt":"Không đạt",x.Error,b.ValidatorVersion,Version,b.DatasetVersion.DatasetId.ToString(),b.DatasetVersion.Revision.ToString(),b.DatasetVersion.NormalizedHash,b.CommandHash,b.PlanHash,b.PolicyHash}).ToArray();
    public static string StateLabel(string s)=>s switch{"DONE"=>"Đã làm","UNDONE"=>"Đã hoàn tác","PENDING"=>"Chưa làm",_=>"Bị chặn"};
    public static Guid StepId(Guid draft,string hash,int step)=>new(Convert.FromHexString(DataJson.Hash($"tkb.step.v1|{draft:D}|{hash}|{step}")[..32]));
    static void Replay(NormalizedLesson[] before,NormalizedLesson[] after,PlanStep[] steps){var result=RunSteps(before,steps);Require(result.held.Count==0,"Còn tiết giữ tạm cuối chuỗi.");Same(result.active.Values.ToArray(),after);}
    static (Dictionary<string,NormalizedLesson> active,Dictionary<string,NormalizedLesson> held) RunSteps(NormalizedLesson[] before,IEnumerable<PlanStep> steps)
    {
        var active=before.ToDictionary(l=>l.LessonId);var held=new Dictionary<string,NormalizedLesson>();
        foreach(var op in steps){NormalizedLesson l;
            if(op.Action=="GỠ"){Require(op.From!=null&&op.To==null&&active.TryGetValue(op.LessonId,out l!)&&new Slot(l.Day,l.Session,l.Period)==op.From&&!held.ContainsKey(op.LessonId),"GỠ sai nguồn hoặc lặp tiết.");l=active[op.LessonId];active.Remove(l.LessonId);held.Add(l.LessonId,l);}
            else{Require(op.Action=="ĐẶT"&&op.From==null&&op.To is {Valid:true}&&held.ContainsKey(op.LessonId)&&!active.ContainsKey(op.LessonId),"ĐẶT sai vùng tạm/đích.");l=held[op.LessonId];l=l with{Day=op.To!.Day,Session=op.To.Session,Period=op.To.Period};Require(!active.Values.Any(a=>a.Week==l.Week&&a.Day==l.Day&&a.Session==l.Session&&a.Period==l.Period&&(a.TeacherId==l.TeacherId||a.ClassId==l.ClassId)),"Đích trùng GV/lớp trong khi phát lại.");held.Remove(l.LessonId);active.Add(l.LessonId,l);}
            Require(l.TeacherId==op.TeacherId&&l.ClassId==op.ClassId&&l.SubjectId==op.SubjectId,"Thao tác đổi phân công.");
        }
        return(active,held);
    }
    static Slot? Time(string[] row,int index){if(row.Skip(index).Take(3).All(x=>x==""))return null;return new(Int(row[index]),row[index+1],Int(row[index+2]));}
    static LessonPlacement Placement(NormalizedLesson l)=>new(l.LessonId,l.TeacherId,l.ClassId,l.SubjectId,l.Week,l.Day,l.Session,l.Period);
    static void Same(NormalizedLesson[] a,NormalizedLesson[] b){Require(a.Select(l=>l.LessonId).Distinct().Count()==a.Length&&b.Select(l=>l.LessonId).Distinct().Count()==b.Length&&a.OrderBy(l=>l.LessonId,StringComparer.Ordinal).SequenceEqual(b.OrderBy(l=>l.LessonId,StringComparer.Ordinal)),"Hai tập tiết khác nhau, thiếu hoặc lặp LessonId.");}
    static int Int(string v)=>int.Parse(v,NumberStyles.None,CultureInfo.InvariantCulture);
    static long Int64(string v)=>long.Parse(v,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture);
    static DateTimeOffset Utc(string v){Require(DateTimeOffset.TryParseExact(v,"O",CultureInfo.InvariantCulture,DateTimeStyles.None,out var t)&&t.Offset==TimeSpan.Zero,"Thời gian phải là ISO 8601 UTC.");return t;}
    static string[][] Strings(object?[][] rows)=>rows.Select(r=>r.Select(v=>Convert.ToString(v,CultureInfo.InvariantCulture)??"").ToArray()).ToArray();
    static void EqualRows(string[][] a,string[][] b,string name)=>Require(a.Length==b.Length&&a.Zip(b).All(pair=>pair.First.SequenceEqual(pair.Second)),"Nội dung "+name+" không khớp kết quả tính lại.");
    static void Require(bool condition,string message){if(!condition)throw new InvalidDataException(message);}
}
