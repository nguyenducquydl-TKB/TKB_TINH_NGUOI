using Tkb.Data;
using Tkb.Engine;
using Tkb.Security;
namespace Tkb.Web.Security;

public sealed partial class PlanWorkflow
{
    static ReportCell[] TextRow(params object?[] values)=>values.Select(v=>v is int i?ReportCell.Number(i):v is long l?ReportCell.Number(l):ReportCell.Text(v)).ToArray();
    static ReportSheet Sheet(string name,string[] headers,IEnumerable<ReportCell[]> rows)=>new(name,new[]{TextRow(headers.Cast<object?>().ToArray())}.Concat(rows).ToArray());
    static ReportSheet TimetableSheet(string name,NormalizedData data,IEnumerable<NormalizedLesson> lessons)
    {
        var teachers=data.Teachers.ToDictionary(t=>t.Id,t=>t.Name);var classes=data.Classes.ToDictionary(t=>t.Id,t=>t.Name);var subjects=data.Subjects.ToDictionary(t=>t.Id,t=>t.Name);
        return Sheet(name,WorkbookColumns.Timetable,lessons.Select(l=>TextRow(l.SourceKey,l.TeacherId,l.ClassId,l.SubjectId,l.Week,l.Day,l.Session,l.Period,l.Locked?1:0,teachers[l.TeacherId],classes[l.ClassId],subjects[l.SubjectId],l.RoomId,l.LessonId)));
    }
    static WorkbookProjection Projection(WorkflowDraft row,WorkflowEnvelope e,WorkflowEvent[] events,WorkflowExport export,string schoolName,string actorName,long? baseNumber,long? targetNumber,bool approvalLive)
    {
        var replay=WorkflowReplay.Prefix(e,row.Cursor);var final=WorkflowReplay.FinalData(e);var names=e.Input.Snapshot.Teachers.ToDictionary(t=>t.Id,t=>t.Name);int group=0,pool=0;
        var steps=e.Plan.Steps.Select((s,i)=>{
            if(pool==0)group++;pool+=s.Action=="GỠ"?1:-1;var stepId=WorkflowReplay.StepId(row.Id,row.PlanHash,s.Step);string state=i<row.Cursor?"DONE":i<row.MaxCursor?"UNDONE":"PENDING";
            var executed=events.LastOrDefault(v=>v.StepId==stepId&&v.Action=="EXECUTE");var undone=events.LastOrDefault(v=>v.StepId==stepId&&v.Action=="UNDO");
            return TextRow(s.Step,stepId,"TX-"+group.ToString("000"),s.Action,s.LessonId,s.TeacherId,names[s.TeacherId],s.ClassId,s.SubjectId,e.Input.Command.Draft.Scope.Weeks.Single(),s.From?.Day,s.From?.Session,s.From?.Period,s.To?.Day,s.To?.Session,s.To?.Period,i==0?"":WorkflowReplay.StepId(row.Id,row.PlanHash,s.Step-1).ToString(),state,WorkbookValidator.StateLabel(state),executed?.At.ToUniversalTime().ToString("O")??"",undone?.At.ToUniversalTime().ToString("O")??"","Nhóm hoàn tất khi vùng tạm về 0; chỉ thực hiện sau tiền nhiệm.");
        }).ToArray();
        var active=replay.Placements.ToDictionary(l=>l.LessonId);int week=e.Input.Command.Draft.Scope.Weeks.Single();
        var draft=e.Input.Snapshot.Lessons.Where(l=>l.Week!=week||active.ContainsKey(l.LessonId)).Select(l=>active.TryGetValue(l.LessonId,out var n)?l with{Day=n.Day,Session=n.Session,Period=n.Period}:l);
        var metadata=new Dictionary<string,string>{
            ["Báo cáo"]="TKB Tình Người · GỠ/ĐẶT",["Nhãn"]=(e.Demo?"DEMO · ":"")+(export.Kind=="OFFICIAL"?"BẢN CHÍNH THỨC · ĐÃ DUYỆT VÀ ÁP DỤNG":"BẢN ĐỀ XUẤT · CHƯA ÁP DỤNG"),["Trường"]=schoolName,["Tuần"]=string.Join(",",e.Input.Command.Draft.Scope.Weeks),
            ["Phiên bản gốc"]=baseNumber.HasValue?"V"+baseNumber:"Nguồn nhập đã kiểm tra; chưa có phiên bản đang dùng",["BaseVersionId"]=row.BaseActiveVersionId?.ToString()??"",["Phiên bản đích"]=targetNumber.HasValue?"V"+targetNumber:"Chưa tạo phiên bản; lịch SAU là đích đề xuất",["TargetVersionId"]=row.AppliedVersionId?.ToString()??"",["ExportedAtUTC"]=export.At.ToUniversalTime().ToString("O"),["Người xuất"]=actorName,["ExportedById"]=export.ActorId.ToString(),["ApprovalState"]=approvalLive?"APPROVED":row.State=="SUBMITTED"?"PENDING_APPROVAL":"NOT_APPROVED",["Kiểm định"]="Đạt trong phạm vi đã khai báo; xem từng phép kiểm tra tại KIEM_DINH.",
            ["Schema"]="tkb.workflow-export.v2",["Kind"]=export.Kind,["ExportId"]=export.Id.ToString(),["TenantId"]=row.TenantId.ToString(),["DraftId"]=row.Id.ToString(),["PlanId"]=row.PlanHash,["DraftRevision"]=row.Revision.ToString(),["Cursor"]=row.Cursor.ToString(),["MaxCursor"]=row.MaxCursor.ToString(),["TotalSteps"]=e.Plan.Steps.Length.ToString(),["DraftState"]=row.State,["DatasetId"]=row.SourceDatasetId.ToString(),["DatasetRevision"]=row.DataRevision.ToString(),["OriginalSourceSHA256"]=e.Input.Snapshot.SourceHash,["InputNormalizedHash"]=e.Input.Snapshot.NormalizedHash,["FinalNormalizedHash"]=final.NormalizedHash,["CommandId"]=e.Input.Command.ConfirmedCommandId.ToString(),["CommandHash"]=e.Input.Command.ContentHash,["PolicyHash"]=e.Input.School.Hash,["PlanHash"]=row.PlanHash,["ValidatorVersion"]=e.Validation.Binding.ValidatorVersion,["WorkbookValidatorVersion"]=WorkbookValidator.Version,["ValidationReportHash"]=e.Validation.ReportHash,["Origin"]=e.Origin,["RestoredFromVersionId"]=e.RestoredFromVersionId?.ToString()??"",
            ["CertificateHash"]=e.Certificate?.Hash??"",["CandidateHash"]=e.Validation.Independent?.CandidateHash??"",["VerifierVersion"]=IndependentVerifier.Version,["WishRevision"]=(e.Input.Command.Compiled?.Revision??0).ToString(),["RuleSetVersion"]=e.Input.School.Version.ToString(),["CalendarVersion"]=e.Input.School.Version.ToString(),["SchoolYearId"]=e.Input.School.AcademicYear,["EffectiveWeeks"]=string.Join(",",e.Input.Command.Draft.Scope.Weeks),["EffectiveDates"]=string.Join(",",e.Certificate?.EffectiveDates.Select(d=>d.Date.ToString("yyyy-MM-dd"))??[]),["StructuralValidity"]=e.Validation.Independent?.StructuralValidity??"NOT_CHECKED",["RequestSatisfaction"]=e.Validation.Independent?.RequestSatisfaction??"NOT_CHECKED",["ColleagueProtection"]=e.Validation.Independent?.ColleagueProtection??"NOT_CHECKED",["TemplatePolicy"]="Mẫu xuất chuẩn đã kiểm đọc ngược; không sửa mẫu nguồn hoặc phần mềm TKB ngoài.",
            ["TRƯỚC / SAU"]="Bốn sheet TKB_GV/HS_TRUOC/SAU chứa lịch nguồn và lịch cuối đủ tiết. TKB_NHAP/VUNG_TAM ghi trạng thái thao tác tại thời điểm xuất.",["Nhật ký"]="Chốt đến trước sự kiện xuất này. Hash byte tệp và sự kiện xuất lưu riêng ở server, không tự tham chiếu trong tệp.",["Màu"]="Xanh lá: Đã làm; xám: Đã hoàn tác; trắng: Chưa làm. Có nhãn chữ. Trạng thái không tự đổi sau tải.",["Phạm vi"]="Chỉ snapshot, tuần và quy tắc đã khai báo; không chứng nhận quy tắc chưa có dữ liệu."};
        foreach(var coverage in e.Validation.Independent!.Coverage)metadata["Coverage."+coverage.Dimension]=coverage.Status+": "+coverage.Detail;
        IEnumerable<NormalizedLesson> ByTeacher(NormalizedData d)=>d.Lessons.OrderBy(l=>l.TeacherId,StringComparer.Ordinal).ThenBy(l=>l.Week).ThenBy(l=>l.Day).ThenBy(l=>l.Session,StringComparer.Ordinal).ThenBy(l=>l.Period).ThenBy(l=>l.LessonId,StringComparer.Ordinal);
        IEnumerable<NormalizedLesson> ByClass(NormalizedData d)=>d.Lessons.OrderBy(l=>l.ClassId,StringComparer.Ordinal).ThenBy(l=>l.Week).ThenBy(l=>l.Day).ThenBy(l=>l.Session,StringComparer.Ordinal).ThenBy(l=>l.Period).ThenBy(l=>l.LessonId,StringComparer.Ordinal);
        var sheets=new[]{
            Sheet("TONG_QUAN",["Thuộc tính","Giá trị"],metadata.Select(kv=>TextRow(kv.Key,kv.Value))),
            Sheet("LENH_DA_CHOT",WorkbookColumns.Command,WorkbookFacts.Commands(Context(e),e.Validation).Select(TextRow)),
            Sheet("GO_DAT_TUNG_BUOC",WorkbookColumns.Steps,steps) with{RowStyles=steps.Select(r=>r[17].Value=="DONE"?2:r[17].Value=="UNDONE"?3:0).ToArray()},
            TimetableSheet("TKB_GV_TRUOC",e.Input.Snapshot,ByTeacher(e.Input.Snapshot)),TimetableSheet("TKB_GV_SAU",final,ByTeacher(final)),TimetableSheet("TKB_HS_TRUOC",e.Input.Snapshot,ByClass(e.Input.Snapshot)),TimetableSheet("TKB_HS_SAU",final,ByClass(final)),
            Sheet("TAC_DONG",WorkbookColumns.Impact,WorkbookFacts.Impacts(Context(e),e.Plan,e.Validation).Select(TextRow)),
            Sheet("KIEM_DINH",WorkbookColumns.Checks,[]),TimetableSheet("TKB_NHAP",e.Input.Snapshot,draft),
            Sheet("VUNG_TAM",["LessonId","TeacherId","ClassId","SubjectId","Tuần","Thứ nguồn","Buổi nguồn","Tiết nguồn"],replay.Holding.Select(l=>TextRow(l.LessonId,l.TeacherId,l.ClassId,l.SubjectId,l.Week,l.Day,l.Session,l.Period))),
            Sheet("NHAT_KY",WorkbookColumns.Audit,events.Select(v=>TextRow(v.Id,v.ActorId,v.ActorName,v.At.ToUniversalTime().ToString("O"),v.Action,v.StepId,v.BeforeRevision,v.AfterRevision,v.BeforeCursor,v.AfterCursor,v.BeforeState,v.AfterState,v.PreviousHash,v.Hash))),
            Sheet("CONG_THUC",["Chỉ số / quy ước","Cách tính / giá trị"],WorkbookFacts.Methods(Context(e)).Select(TextRow))};
        if(e.Input.Snapshot.Activities.Length>0)sheets=sheets.Append(Sheet(WorkbookColumns.ActivitySheet,WorkbookColumns.Activities,WorkbookFacts.Activities(Context(e)).Select(TextRow))).Append(Sheet(WorkbookColumns.TeacherCatalogSheet,["TeacherId","TeacherName"],e.Input.Snapshot.Teachers.Select(t=>TextRow(t.Id,t.Name)))).ToArray();
        if(e.Input.Snapshot.RestrictedCells is {Length:>0} cells)sheets=sheets.Append(Sheet(SourceRestrictedCell.Sheet,SourceRestrictedCell.Columns,cells.Select(c=>TextRow(c.Values())))).ToArray();
        return new("tkb.workbook.v2",export.Id,row.TenantId,row.Id,export.Kind,sheets){Expectation=new(export.Id,row.Id,export.Kind,row.Revision,row.Cursor,row.MaxCursor,export.At,row.PlanHash){ImpactLayout=2,CertificateHash=e.Certificate?.Hash??""}};
    }
    static WorkbookValidationReport CheckWorkbook(byte[] bytes,WorkbookProjection projection,WorkflowEnvelope e)
    {
        WorkflowWorkbook.Check(bytes,projection);var read=WorkbookValidator.Check(bytes,Context(e),projection.Expectation??throw new InvalidDataException("Thiếu binding của workbook."));
        if(!read.Valid)throw new InvalidDataException("Đối chiếu/phát lại workbook không đạt: "+string.Join("; ",read.Checks.Where(c=>!c.Passed).Select(c=>c.Code+": "+c.Error)));
        var map=NormalizedExcel.Default(e.Input.Snapshot.Scope) with{Confirmed=true};map=map with{Teachers=map.Teachers with{Sheet="TKB_GV_SAU"},Classes=map.Classes with{Sheet="TKB_HS_SAU"}};
        var imported=NormalizedExcel.Read(bytes,map);var expected=WorkflowReplay.FinalData(e);
        // Import sorts by source key; an immutable server snapshot can have a different
        // array order. Compare every imported identity/value in the original order.
        // Keep the stored hash contract unchanged, including for existing confirmations.
        DataEntity[] InOriginalOrder(DataEntity[] actual,DataEntity[] original){
            if(actual.Length!=original.Length||actual.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=actual.Length)throw new InvalidDataException("Danh mục đọc lại không bảo toàn.");
            var byId=actual.ToDictionary(x=>x.Id,StringComparer.Ordinal);return original.Select(x=>byId.TryGetValue(x.Id,out var found)?found:throw new InvalidDataException("Thiếu mã trong danh mục đọc lại.")).ToArray();
        }
        if(!imported.Ready||imported.Lessons.Length!=expected.Lessons.Length||imported.Lessons.Select(l=>l.LessonId).Distinct(StringComparer.Ordinal).Count()!=imported.Lessons.Length)throw new InvalidDataException("Importer đọc lại GV/HS không bảo toàn danh tính tiết. Mã: "+string.Join(',',imported.Issues.Select(i=>i.Code).Distinct())+"; tiết "+imported.Lessons.Length+"/"+expected.Lessons.Length);
        var byLesson=imported.Lessons.ToDictionary(l=>l.LessonId,StringComparer.Ordinal);
        // WorkbookValidator above independently read every fixed-activity participant
        // and source cell; only after that check can its immutable activity set rejoin
        // the row-table lesson import for the final snapshot hash.
        var ordered=imported with{Activities=expected.Activities,Teachers=InOriginalOrder(imported.Teachers,expected.Teachers),Classes=InOriginalOrder(imported.Classes,expected.Classes),Subjects=InOriginalOrder(imported.Subjects,expected.Subjects),Lessons=expected.Lessons.Select(l=>byLesson.TryGetValue(l.LessonId,out var found)?found:throw new InvalidDataException("Thiếu tiết trong workbook đọc lại.")).ToArray()};
        if(!SnapshotIntegrity.Matches(ordered,expected.NormalizedHash))throw new InvalidDataException("Importer đọc lại GV/HS không khớp lịch cuối đã chứng nhận.");return read;
    }
}
