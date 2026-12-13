namespace Tkb.Data;
public static class NormalizedAdapter {
 public const string Version="tkb.row-table.v3";
 // Only fixture-backed aliases; an arbitrary sheet title cannot select a parser.
 public static bool Supported(string teachers,string classes)=>(teachers,classes) is ("TKB_GV","TKB_HS") or ("Giáo viên","Lớp") or ("TKB_GV_SAU","TKB_HS_SAU") or ("TKB_GV_TRUOC","TKB_HS_TRUOC");
}
