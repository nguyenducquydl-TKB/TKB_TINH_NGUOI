using Tkb.Data;
namespace Tkb.Engine;

public sealed record Slot(int Day, string Session, int Period)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Key => $"{Day}|{Session}|{Period}";
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => Day is >= 2 and <= 7 && Session is "AM" or "PM" && Period is >= 1 and <= 5;
}
public sealed record ClassDomain(string ClassId, Slot[] Allowed);
public sealed record SlotBan(string EntityType, string EntityId, Slot Slot);
public sealed record TeacherLimit(string TeacherId, int? MaxLessonsPerDay, int? MaxConsecutive,
    int? MaxScoreIncrease = null, int? MaxLunchIncrease = null, int? MaxSingleIncrease = null, int? MaxLongGapIncrease = null, Dictionary<string,int>? MetricIncreases = null);
public sealed record ResourceRule(string ResourceId, int Capacity, Slot[] Allowed);
public sealed record LessonResource(string LessonId, string[] ResourceIds);
public sealed record ActivityParticipation(string ActivityId,string[] TeacherIds,bool Confirmed);
public sealed record SchoolWish(Guid Id,int Week,string TeacherId,string Type,int[] Days,string[] Sessions,int[] Periods,int[] ExceptDays,string Strength,int? Weight,int? Limit,string GroupMetric);
public sealed record SchoolConfiguration
{
    public string Schema { get; init; } = "tkb.school.v1";
    public Guid TenantId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SetupDatasetHash {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? ActivityRosterReviewed {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SetupSignature {get;init;}
    public long Version { get; init; } = 1;
    public CalendarDay[] CalendarDates {get;init;}=[];
    public LessonBlock[] LessonBlocks {get;init;}=[];
    public int MorningLastPeriod {get;init;}=5;
    public int AfternoonFirstPeriod {get;init;}=1;
    [System.Text.Json.Serialization.JsonIgnore]
    public WishCalendar WishCalendar => new(AcademicYear,Version,AllowedSlots.Select(s=>new CalendarSlot(s.Day,s.Session,s.Period)).ToArray(),CalendarDates,MorningLastPeriod,AfternoonFirstPeriod);
    public string AcademicYear {get;init;}="";
    public string Term {get;init;}="";
    public bool Acknowledged { get; init; }
    public string HarmMode {get;init;}="STRICT_NO_HARM";
    public bool PreserveEveryBlank { get; init; } = true;
    public bool ProtectAdjacentPairs { get; init; } = true;
    public bool AllowCrossSession { get; init; }
    public int? MaxSubjectPerClassSession { get; init; } = 2;
    public int NonTargetMaxScoreIncrease { get; init; }
    public int NonTargetMaxLunchIncrease { get; init; }
    public int NonTargetMaxSingleIncrease { get; init; }
    public int NonTargetMaxLongGapIncrease { get; init; }
    public Dictionary<string,int> NonTargetMetricIncreases {get;init;}=new();
    public SchoolWish[] StandingWishes {get;init;}=[];
    public int WeightLunch { get; init; } = 45;
    public int WeightSingle { get; init; } = 16;
    public int WeightGap { get; init; } = 11;
    public int WeightSplit { get; init; } = 5;
    public int WeightLongRun { get; init; } = 3;
    public int WeightSaturday { get; init; } = 3;
    public Slot[] AllowedSlots { get; init; } = Enumerable.Range(2, 6).SelectMany(d => new[] { "AM", "PM" }.SelectMany(s => Enumerable.Range(1, 5).Select(p => new Slot(d, s, p)))).ToArray();
    public ClassDomain[] ClassDomains { get; init; } = [];
    public SlotBan[] Bans { get; init; } = [];
    public string[] LockedLessonIds {get;init;}=[];
    public string[] LockedSubjectIds {get;init;}=[];
    public TeacherLimit[] TeacherLimits { get; init; } = [];
    // Server attestation for official output; absent means review/search only.
    public string ReviewedSourceHash {get;init;}="";
    public ImportScope? ReviewedScope {get;init;}
    public bool RoomsNotRequired {get;init;}
    public bool ResourcesNotRequired {get;init;}
    public bool RoomMappingComplete { get; init; }
    public ResourceRule[] Rooms { get; init; } = [];
    public bool ResourceMappingComplete { get; init; }
    public ResourceRule[] Resources { get; init; } = [];
    public LessonResource[] LessonResources { get; init; } = [];
    public ActivityParticipation[] ActivityParticipants {get;init;}=[];
    public bool TravelNotRequired {get;init;}
    public bool SharedEventsNotRequired {get;init;}
    [System.Text.Json.Serialization.JsonIgnore]
    public string Hash => DataJson.Hash(DataJson.Write(this with { }));
}
