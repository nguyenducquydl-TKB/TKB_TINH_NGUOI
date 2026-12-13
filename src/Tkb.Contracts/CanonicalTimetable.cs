namespace Tkb.Data;
public sealed record SourceCellRef(string WorkbookHash,string Sheet,string Address);
public sealed record LessonBlock(string BlockId,string[] LessonIds,int Length,string Session);
public sealed record CanonicalLesson(string LessonId,string TeacherId,string ClassId,string SubjectId,int Week,CalendarSlot TimeSlot,string? LockedReason,string? BlockId,string[] RoomRequirement,SourceCellRef TeacherSource,SourceCellRef ClassSource);
public sealed record CanonicalCell(string ClassId,int Week,CalendarSlot TimeSlot,string State,string? LessonId){public string? ActivityId{get;init;}}
public sealed record CanonicalTimetable(Guid TenantId,string SchoolYearId,long CalendarVersion,Guid TimetableVersion,Guid ImportBatchId,string SourceFileHash,string AdapterVersion,string Coverage,CanonicalLesson[] Lessons,LessonBlock[] Blocks,CanonicalCell[] Cells,DataIssue[] Issues,string Hash){public SourceActivity[] Activities{get;init;}=[];}
