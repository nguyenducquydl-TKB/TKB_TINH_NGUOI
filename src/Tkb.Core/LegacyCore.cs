using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TKBTinhNguoi
{
    public static class TkbConst
    {
        // A caller cannot mutate the vocabulary used by another school's job.
        public static string[] Days => new[] { "Thứ 2", "Thứ 3", "Thứ 4", "Thứ 5", "Thứ 6", "Thứ 7" };
        public static string[] Sessions => new[] { "Sáng", "Chiều" };

        public static string Slot(string session, string day, int period)
        {
            return session + "|" + day + "|" + period.ToString();
        }

        public static string NormalizeDay(string value, int fallbackIndex)
        {
            string text = (value ?? "").Trim();
            if (text.Length == 0) return Days[Math.Max(0, Math.Min(Days.Length - 1, fallbackIndex))];
            string compact = Compact(text);
            for (int i = 2; i <= 7; i++)
            {
                if (compact == "thu" + i.ToString() || compact == "t" + i.ToString() || compact == i.ToString())
                    return "Thứ " + i.ToString();
            }
            return text;
        }

        public static string RemoveMarks(string text)
        {
            if (text == null) return "";
            string normalized = text.Normalize(NormalizationForm.FormD);
            StringBuilder sb = new StringBuilder();
            foreach (char c in normalized)
            {
                System.Globalization.UnicodeCategory cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(c);
            }
            return sb.ToString().Normalize(NormalizationForm.FormC).Replace('đ', 'd').Replace('Đ', 'D');
        }

        public static string Compact(string text)
        {
            return Regex.Replace(RemoveMarks(text ?? "").ToLowerInvariant(), @"[^a-z0-9]+", "");
        }

        public static bool SameText(string a, string b)
        {
            return String.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static void DecodeSlot(string key, out string session, out string day, out int period)
        {
            string[] p = (key ?? "").Split('|');
            session = p.Length > 0 ? p[0] : "";
            day = p.Length > 1 ? p[1] : "";
            int n;
            period = p.Length > 2 && Int32.TryParse(p[2], out n) ? n : 0;
        }

        public static string SlotDisplay(string key)
        {
            string session, day; int period;
            DecodeSlot(key, out session, out day, out period);
            return day + " " + session.ToLowerInvariant() + " tiết " + period.ToString();
        }
    }

    public sealed class AppSettings
    {
        public bool PreserveEveryBlank;
        public bool ProtectAdjacentSubjectPairs;
        public bool NoTeacherWorse;
        public int MaxWorsen;
        public bool NoSaturday;
        public bool KeepFriday5ForGrade10And11;
        public bool AllowCrossSessionClassMoves;
        public int MaxGroups;
        public int? MaxMovedLessons;
        public int ChainDepth;
        public int BeamWidth;
        public int MaxCandidateSwaps;
        public int SearchSeconds = 90;
        public int SearchNodeLimit = 12000;
        public int WeightLunch;
        public int WeightSingle;
        public int WeightGap;
        public int WeightSplit;
        public int WeightLongRun;
        public int WeightSaturday = 3;
        public int? MaxSubjectPerClassSession = 2;
        public bool CountLockedInClassRules;
        public HashSet<string> HardSubjects;
        public HashSet<string> SpecialRoomSubjects;
        public HashSet<string> TargetTeachers;
        public List<TeacherConstraint> Constraints;
        public Dictionary<string,HashSet<string>> ClassSlotDomain = new Dictionary<string,HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        public AppSettings()
        {
            PreserveEveryBlank = true;
            ProtectAdjacentSubjectPairs = true;
            NoTeacherWorse = true;
            MaxWorsen = 0;
            NoSaturday = false;
            KeepFriday5ForGrade10And11 = false;
            AllowCrossSessionClassMoves = false;
            MaxGroups = 12;
            ChainDepth = 6;
            BeamWidth = 18;
            MaxCandidateSwaps = 180;
            WeightLunch = 45;
            WeightSingle = 16;
            WeightGap = 11;
            WeightSplit = 5;
            WeightLongRun = 3;
            HardSubjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string s in new[] { "CHAOCO", "Chào cờ", "Sinh hoạt", "SHCN", "HĐ TNHN", "HĐTNHN", "GDTC", "Thể dục", "TD", "GDQP", "GDQP-AN", "GDQP AN", "QPAN", "TD QP", "Giáo dục thể chất", "Giáo dục quốc phòng", "Giáo dục quốc phòng - an ninh" })
                HardSubjects.Add(s);
            SpecialRoomSubjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string s in new[] { "Tin học", "Công nghệ", "Mỹ thuật", "Âm nhạc", "Vật lý", "Hóa học", "Sinh học", "GDTC", "GDQP-AN", "Giáo dục thể chất" })
                SpecialRoomSubjects.Add(s);
            TargetTeachers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Constraints = new List<TeacherConstraint>();
        }

        public AppSettings Clone()
        {
            AppSettings x = (AppSettings)this.MemberwiseClone();
            x.HardSubjects = new HashSet<string>(HardSubjects, StringComparer.OrdinalIgnoreCase);
            x.SpecialRoomSubjects = new HashSet<string>(SpecialRoomSubjects, StringComparer.OrdinalIgnoreCase);
            x.TargetTeachers = new HashSet<string>(TargetTeachers, StringComparer.OrdinalIgnoreCase);
            x.Constraints = Constraints.Select(c => c.Clone()).ToList();
            x.ClassSlotDomain = ClassSlotDomain.ToDictionary(k=>k.Key,k=>new HashSet<string>(k.Value,StringComparer.OrdinalIgnoreCase),StringComparer.OrdinalIgnoreCase);
            return x;
        }
    }

    public sealed class TeacherConstraint
    {
        public string Teacher;
        public HashSet<string> HardUnavailable;
        public HashSet<string> SoftAvoid;
        public Dictionary<string,int> SoftWeights = new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> PreferredDays;
        public List<string> Recognized;
        public List<string> Warnings;
        public string OriginalText;
        public List<PatternRule> Patterns = new List<PatternRule>();

        public TeacherConstraint()
        {
            HardUnavailable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            SoftAvoid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            PreferredDays = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Recognized = new List<string>();
            Warnings = new List<string>();
        }

        public TeacherConstraint Clone()
        {
            TeacherConstraint x = new TeacherConstraint();
            x.Teacher = Teacher;
            x.OriginalText = OriginalText;
            x.Patterns = Patterns.Select(r => r.Clone()).ToList();
            x.HardUnavailable = new HashSet<string>(HardUnavailable, StringComparer.OrdinalIgnoreCase);
            x.SoftAvoid = new HashSet<string>(SoftAvoid, StringComparer.OrdinalIgnoreCase);
            x.SoftWeights = new Dictionary<string,int>(SoftWeights,StringComparer.OrdinalIgnoreCase);
            x.PreferredDays = new HashSet<string>(PreferredDays, StringComparer.OrdinalIgnoreCase);
            x.Recognized = new List<string>(Recognized);
            x.Warnings = new List<string>(Warnings);
            return x;
        }

        public string Summary()
        {
            List<string> parts = new List<string>();
            if (HardUnavailable.Count > 0) parts.Add("bận/không dạy " + HardUnavailable.Count + " ô");
            if (SoftAvoid.Count > 0) parts.Add("tránh " + SoftAvoid.Count + " ô");
            if (PreferredDays.Count > 0) parts.Add("ưu tiên " + String.Join(", ", PreferredDays.OrderBy(x => x).ToArray()));
            parts.AddRange(Patterns.Select(r => (r.Hard ? "BẮT BUỘC " : "ƯU TIÊN ") + r.Text));
            if (parts.Count == 0) parts.Add("làm đẹp tổng thể");
            return String.Join("; ", parts.ToArray());
        }
    }

    // Explicit, scoped rules. Unknown text is rejected before optimization.
    public sealed class PatternRule
    {
        public int MorningBoundary=5, AfternoonBoundary=1;
        public HashSet<string> ExemptGapSlots=new(StringComparer.OrdinalIgnoreCase);
        public int Weight = 10;
        public string Kind;
        public int Limit;
        public bool Hard;
        public string Text;
        public HashSet<string> Days = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Sessions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public PatternRule Clone()
        {
            PatternRule r = (PatternRule)MemberwiseClone();
            r.Days = new HashSet<string>(Days, StringComparer.OrdinalIgnoreCase);
            r.Sessions = new HashSet<string>(Sessions, StringComparer.OrdinalIgnoreCase);
            r.ExemptGapSlots = new HashSet<string>(ExemptGapSlots,StringComparer.OrdinalIgnoreCase);
            return r;
        }
    }

    public static class ConstraintParser
    {
        private static string Normalize(string s)
        {
            string n = TkbConst.RemoveMarks(s ?? "").ToLowerInvariant().Trim();
            n = n.Replace('–','-').Replace('—','-');
            n = Regex.Replace(n, @"\bhai\s+tiet\b", "2 tiet");
            n = Regex.Replace(n, @"\bmot\s+tiet\b", "1 tiet");
            return Regex.Replace(n, @"\s+", " ").Trim(' ','.');
        }

        // Consumes temporal tokens, leaving unrecognized words visible to the caller.
        private static bool Scope(ref string text, out List<int> days, out List<string> sessions, out List<int> periods)
        {
            List<int> dd = new List<int>(), pp = new List<int>();
            List<string> ss = new List<string>();
            string n = text;
            n = Regex.Replace(n, @"\b(?:tu\s+)?thu\s*(\d+)(?:\s*(?:den|toi|-)\s*(?:thu\s*)?(\d+))?((?:\s*,\s*(?:thu\s*)?\d+)*)", delegate(Match m) {
                int a = Int32.Parse(m.Groups[1].Value);
                int b = m.Groups[2].Success ? Int32.Parse(m.Groups[2].Value) : a;
                if (a < 2 || a > 7 || b < a || b > 7) return " KHUNG_NGAY_KHONG_HOP_LE ";
                for (int i=a;i<=b;i++) if(!dd.Contains(i))dd.Add(i);
                foreach(Match k in Regex.Matches(m.Groups[3].Value,@"\d+")) {
                    int v=Int32.Parse(k.Value); if(v<2||v>7)return " KHUNG_NGAY_KHONG_HOP_LE ";
                    if(!dd.Contains(v))dd.Add(v);
                }
                return " ";
            });
            n = Regex.Replace(n, @"\b(?:tu\s+)?tiet\s*(\d+)(?:\s*(?:den|toi|-)\s*(?:tiet\s*)?(\d+))?((?:\s*,\s*(?:tiet\s*)?\d+)*)", delegate(Match m) {
                int a=Int32.Parse(m.Groups[1].Value);
                int b=m.Groups[2].Success?Int32.Parse(m.Groups[2].Value):a;
                if(a<1||a>5||b<a||b>5)return " KHUNG_TIET_KHONG_HOP_LE ";
                for(int i=a;i<=b;i++)if(!pp.Contains(i))pp.Add(i);
                foreach(Match k in Regex.Matches(m.Groups[3].Value,@"\d+")) {
                    int v=Int32.Parse(k.Value);if(v<1||v>5)return " KHUNG_TIET_KHONG_HOP_LE ";
                    if(!pp.Contains(v))pp.Add(v);
                }
                return " ";
            });
            n=Regex.Replace(n,@"\b(?:buoi\s+)?(sang|chieu)\b",delegate(Match m){
                string v=m.Groups[1].Value=="sang"?"Sáng":"Chiều";
                if(!ss.Contains(v))ss.Add(v);return " ";
            });
            n=Regex.Replace(n,@"\b(?:vao|cac|ngay|hang|moi|ca tuan)\b", " ");
            text=Regex.Replace(n,@"\s+"," ").Trim(' ', ',');
            days=dd;sessions=ss;periods=pp;
            return text.Length==0;
        }

        private static HashSet<string> Slots(List<int> days,List<string> sessions,List<int> periods)
        {
            if(days.Count==0)days=new List<int>{2,3,4,5,6,7};
            if(sessions.Count==0)sessions=new List<string>(TkbConst.Sessions);
            if(periods.Count==0)periods=new List<int>{1,2,3,4,5};
            HashSet<string> output=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(int d in days)foreach(string b in sessions)foreach(int p in periods)
                output.Add(TkbConst.Slot(b,"Thứ "+d,p));
            return output;
        }

        private static void Clause(TeacherConstraint c,string original)
        {
            string n=Normalize(original);
            if(n.Length==0)return;
            if(Regex.IsMatch(n,@"^(?:lam dep(?: tong the| tkb)?|gom(?: tiet| buoi)?)$")) {
                c.Recognized.Add("ƯU TIÊN: giảm qua trưa, buổi 1 tiết và khoảng trống.");return;
            }
            bool forcedHard=false,forcedSoft=false;
            if(n.StartsWith("bat buoc ")){forcedHard=true;n=n.Substring(9).Trim();}
            if(n.StartsWith("uu tien ")){forcedSoft=true;n=n.Substring(8).Trim();}
            Match prefix=Regex.Match(n,@"^(khong(?: duoc)?|cam|tranh|han che)\s+");
            string body=prefix.Success?n.Substring(prefix.Length):n;
            bool hard=forcedHard||(!forcedSoft&&prefix.Success&&(prefix.Groups[1].Value.StartsWith("khong")||prefix.Groups[1].Value=="cam"));
            string kind=null;int limit=0;Match m;
            m=Regex.Match(body,@"^(?:day\s+)?(?:qua trua|noi trua)\b");
            if(m.Success)kind="Lunch";
            else {
                m=Regex.Match(body,@"^(?:day\s+)?(?:ca\s+)?sang va chieu(?:\s+(?:trong\s+)?cung ngay)?\b");
                if(m.Success)kind="Split";
                else {
                    m=Regex.Match(body,@"^(?:co\s+)?(?:buoi(?:\s+day)?\s+(?:chi\s+)?(?:co\s+)?1 tiet|day 1 tiet(?:\s*/\s*buoi)?)\b");
                    if(m.Success)kind="Single";
                    else {
                        m=Regex.Match(body,@"^(?:co\s+)?(?:trong|tiet trong)\s+2 tiet(?:\s+lien tiep)?\b");
                        if(m.Success){kind="GapRun";limit=1;}
                        else {
                            m=Regex.Match(body,@"^(?:che tiet|tiet trong|trong tiet)\b");
                            if(m.Success)kind="GapTotal";
                        }
                    }
                }
            }
            if(kind==null) {
                m=Regex.Match(n,@"^(?:day\s+)?(?:toi da|khong qua)\s+(\d+)\s+(tiet lien tiep|tiet trong|tiet|buoi|ngay)(?:\s*(?:/|moi|mot|trong)\s*(buoi|ngay|tuan))?\b");
                if(m.Success){
                    limit=Int32.Parse(m.Groups[1].Value);
                    string unit=m.Groups[2].Value,scope=m.Groups[3].Value;
                    if(unit=="tiet lien tiep"&&(scope==""||scope=="buoi"))kind="Run";
                    if(unit=="tiet trong"&&scope=="buoi")kind="GapTotal";
                    if(unit=="tiet"&&scope=="buoi")kind="PerSession";
                    if(unit=="tiet"&&scope=="ngay")kind="PerDay";
                    if(unit=="buoi"&&scope=="tuan")kind="Sessions";
                    if(unit=="ngay"&&scope=="tuan")kind="Days";
                    hard=!forcedSoft;
                    body=n;
                }
            }
            if(kind!=null) {
                string tail=body.Substring(m.Length).Trim();
                List<int> days,periods;List<string> sessions;
                if(!Scope(ref tail,out days,out sessions,out periods)||periods.Count>0||
                   ((kind=="Lunch"||kind=="Split"||kind=="PerDay")&&sessions.Count>0)) {
                    c.Warnings.Add("Chưa hiểu phạm vi của: "+original+". Hãy tách mỗi yêu cầu bằng dấu ;.");return;
                }
                // Bare structural phrases must carry a hard/soft qualifier.
                if(!prefix.Success&&!forcedHard&&!forcedSoft&&!Regex.IsMatch(n,@"^(?:day\s+)?(?:toi da|khong qua)")){
                    c.Warnings.Add("Cần ghi không/tránh/ưu tiên trước: "+original);return;
                }
                PatternRule r=new PatternRule{Kind=kind,Limit=limit,Hard=hard,Text=original};
                foreach(int d in days)r.Days.Add("Thứ "+d);
                r.Sessions.UnionWith(sessions);c.Patterns.Add(r);
                string meaning=kind=="Lunch"?"không đồng thời tiết 5 sáng và tiết 1 chiều cùng ngày":
                    kind=="Split"?"không dạy cả sáng lẫn chiều cùng ngày":
                    kind=="GapRun"?"không có khoảng trống từ 2 tiết liên tiếp giữa các tiết dạy":original;
                c.Recognized.Add((hard?"BẮT BUỘC: ":"ƯU TIÊN: ")+meaning+" [câu nhập: "+original+"]");return;
            }
            m=Regex.Match(n,@"^(chi (?:day|co the day|xep)|khong(?: duoc)?(?: (?:day|co|xep))?|cam(?: day)?|ban|hop|nghi|tranh(?: day)?|han che(?: day)?|muon day|nen day)\s+");
            bool only=m.Success&&m.Groups[1].Value.StartsWith("chi ");
            bool prefer=forcedSoft||(m.Success&&(m.Groups[1].Value=="muon day"||m.Groups[1].Value=="nen day"));
            if(!m.Success&&!prefer){c.Warnings.Add("Chưa hiểu: "+original);return;}
            string rest=m.Success?n.Substring(m.Length):n;
            List<int> dd,pp;List<string> ss;
            if(!Scope(ref rest,out dd,out ss,out pp)||(dd.Count==0&&ss.Count==0&&pp.Count==0)) {
                c.Warnings.Add("Chưa hiểu đầy đủ: "+original+". Dùng thứ 2–7, sáng/chiều, tiết 1–5; tách yêu cầu bằng dấu ;.");return;
            }
            HashSet<string> selected=Slots(dd,ss,pp);
            if(only) {
                HashSet<string> all=Slots(new List<int>(),new List<string>(),new List<int>());
                all.ExceptWith(selected);c.HardUnavailable.UnionWith(all);
                c.Recognized.Add("BẮT BUỘC: chỉ dạy trong "+original+"; cấm "+all.Count+" ô ngoài khung (kể cả buổi khác).");
            } else if(prefer) {
                if(dd.Count>0)foreach(int d in dd)c.PreferredDays.Add("Thứ "+d);
                if(pp.Count>0||ss.Count>0) {
                    // Preferred sessions exclude other sessions; preferred periods alone apply to both.
                    HashSet<string> scope=Slots(dd,new List<string>(),new List<int>());
                    scope.ExceptWith(selected);c.SoftAvoid.UnionWith(scope);
                }
                c.Recognized.Add("ƯU TIÊN: "+original);
            } else {
                string word=m.Groups[1].Value;
                bool soft=!forcedHard&&(word.StartsWith("tranh")||word.StartsWith("han che"));
                if(soft)c.SoftAvoid.UnionWith(selected);else c.HardUnavailable.UnionWith(selected);
                c.Recognized.Add((soft?"ƯU TIÊN tránh: ":"BẮT BUỘC cấm: ")+original+" ("+selected.Count+" ô)");
            }
        }

        public static List<TeacherConstraint> Parse(string input,IEnumerable<string> availableTeachers,out List<string> globalWarnings)
        {
            globalWarnings=new List<string>();
            List<string> names=(availableTeachers??new string[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Dictionary<string,TeacherConstraint> result=new Dictionary<string,TeacherConstraint>(StringComparer.OrdinalIgnoreCase);
            foreach(string raw0 in Regex.Split(input??"",@"\r?\n")) {
                string raw=raw0.Trim();if(raw.Length==0||raw.StartsWith("#"))continue;
                int separator=raw.IndexOf('|');if(separator<0)separator=raw.IndexOf(':');
                string who=separator>=0?raw.Substring(0,separator).Trim():raw;
                string body=separator>=0?raw.Substring(separator+1).Trim():"";
                if(separator<0) {
                    string full=names.OrderByDescending(x=>x.Length).FirstOrDefault(x=>raw.StartsWith(x+" ",StringComparison.OrdinalIgnoreCase));
                    if(full!=null){who=full;body=raw.Substring(full.Length).Trim(' ','-',':','|');}
                }
                List<string> matched=names.Where(x=>TkbConst.Compact(x)==TkbConst.Compact(who)).ToList();
                if(matched.Count==0)matched=names.Where(x=>TkbConst.Compact(x).Contains(TkbConst.Compact(who))&&who.Length>0).ToList();
                if(matched.Count!=1){globalWarnings.Add("Tên không khớp duy nhất: "+who+". Chọn đúng tên đầy đủ trong TKB.");continue;}
                string teacher=matched[0];TeacherConstraint c;
                if(!result.TryGetValue(teacher,out c)){c=new TeacherConstraint{Teacher=teacher,OriginalText=raw};result[teacher]=c;}
                else c.OriginalText+=" | "+raw;
                if(body.Length==0)c.Recognized.Add("ƯU TIÊN: làm đẹp tổng thể.");
                else foreach(string clause in body.Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries))Clause(c,clause.Trim());
            }
            return result.Values.OrderBy(x=>x.Teacher).ToList();
        }
    }

    public static class PatternEvaluator
    {
        public static int Violations(Dictionary<string,int> schedule,PatternRule rule)
        {
            int value=0,days=0,sessions=0;
            foreach(string day in TkbConst.Days) {
                if(rule.Days.Count>0&&!rule.Days.Contains(day))continue;
                int daily=0;bool morning=false,afternoon=false;
                foreach(string session in TkbConst.Sessions) {
                    if(rule.Sessions.Count>0&&!rule.Sessions.Contains(session))continue;
                    List<int> periods=new List<int>();
                    for(int p=1;p<=5;p++){int count;if(schedule.TryGetValue(TkbConst.Slot(session,day,p),out count)&&count>0)periods.Add(p);}
                    if(periods.Count==0)continue;
                    sessions++;daily+=periods.Count;
                    if(session=="Sáng")morning=true;else afternoon=true;
                    int gaps=periods.Last()-periods.First()+1-periods.Count,maxGap=0,run=1,maxRun=1;
                    for(int i=1;i<periods.Count;i++) {
                        int gap=periods[i]-periods[i-1]-1;maxGap=Math.Max(maxGap,gap);
                        run=gap==0?run+1:1;maxRun=Math.Max(maxRun,run);
                    }
                    if(rule.Kind=="Single"&&periods.Count==1)value++;
                    if(rule.Kind=="GapRun")value+=Math.Max(0,maxGap-rule.Limit);
                    if(rule.Kind=="GapTotal")value+=Math.Max(0,gaps-Enumerable.Range(periods.First(),periods.Last()-periods.First()+1).Count(p=>!periods.Contains(p)&&rule.ExemptGapSlots.Contains(TkbConst.Slot(session,day,p)))-rule.Limit);
                    if(rule.Kind=="Run")value+=Math.Max(0,maxRun-rule.Limit);
                    if(rule.Kind=="PerSession")value+=Math.Max(0,periods.Count-rule.Limit);
                }
                if(daily>0)days++;
                if(rule.Kind=="Split"&&morning&&afternoon)value++;
                int am,pm;
                if(rule.Kind=="Lunch"&&schedule.TryGetValue(TkbConst.Slot("Sáng",day,rule.MorningBoundary),out am)&&am>0&&schedule.TryGetValue(TkbConst.Slot("Chiều",day,rule.AfternoonBoundary),out pm)&&pm>0)value++;
                if(rule.Kind=="PerDay")value+=Math.Max(0,daily-rule.Limit);
            }
            if(rule.Kind=="Sessions")value=Math.Max(0,sessions-rule.Limit);
            if(rule.Kind=="Days")value=Math.Max(0,days-rule.Limit);
            return value;
        }
    }

    public sealed class ClassCell
    {
        public string LessonId;
        public string ClassName;
        public string Subject;
        public string Teacher;
        public bool Hard;
        public string OriginalKey;
        public string OriginalClassCellRef;
        public string OriginalTeacherCellRef;

        public ClassCell Clone()
        {
            return (ClassCell)this.MemberwiseClone();
        }
    }

    public sealed class SchoolClass
    {
        public string Name;
        public Dictionary<string, ClassCell> Slots;

        public SchoolClass()
        {
            Slots = new Dictionary<string, ClassCell>(StringComparer.OrdinalIgnoreCase);
        }

        public SchoolClass Clone()
        {
            SchoolClass c = new SchoolClass { Name = Name };
            foreach (KeyValuePair<string, ClassCell> pair in Slots)
                c.Slots[pair.Key] = pair.Value == null ? null : pair.Value.Clone();
            return c;
        }
    }

    public sealed class SchoolState
    {
        public Dictionary<string, SchoolClass> Classes;
        public HashSet<string> TeacherNames;

        public SchoolState()
        {
            Classes = new Dictionary<string, SchoolClass>(StringComparer.OrdinalIgnoreCase);
            TeacherNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        public SchoolState Clone()
        {
            SchoolState s = new SchoolState();
            foreach (KeyValuePair<string, SchoolClass> pair in Classes) s.Classes[pair.Key] = pair.Value.Clone();
            s.TeacherNames = new HashSet<string>(TeacherNames, StringComparer.OrdinalIgnoreCase);
            return s;
        }
    }

    public sealed class ParseIssue
    {
        public bool TeacherLessonAtBlankClassSlot;
        public string Sheet;
        public string Cell;
        public string SourceValue;
        public string ClassName;
        public string Session;
        public string Day;
        public int Period;
        public string Subject;
        public string Message;
        public override string ToString()
        {
            return (ClassName ?? "") + " – " + (Day ?? "") + " " + (Session ?? "") + " tiết " + Period.ToString() + ": " + (Subject ?? "") + " (" + (Message ?? "") + ")";
        }
    }

    public sealed class ParsedWorkbook
    {
        public string SourcePath;
        public SchoolState State;
        public List<ParseIssue> Issues;
        public int ClassCount;
        public int TeacherCount;
        public readonly HashSet<string> ClosedClassSlots = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> ClassSlotRefs;
        public Dictionary<string, string> TeacherSlotRefs;
        public List<string> SheetNotes;
        public Dictionary<string,string> Header = new();

        public ParsedWorkbook()
        {
            Issues = new List<ParseIssue>();
            ClassSlotRefs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            TeacherSlotRefs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            SheetNotes = new List<string>();
        }
    }

    public sealed class TeacherMetrics
    {
        public int Lessons;
        public int SaturdayLessons;
        public int Gaps;
        public int GapRunsTwoPlus;
        public int MaxGapRun;
        public int SingleSessions;
        public int SplitDays;
        public int LunchBridges;
        public int MaxRun;
        public int Score;
        public List<string> SingleDetails;
        public List<string> LunchDetails;

        public TeacherMetrics()
        {
            SingleDetails = new List<string>();
            LunchDetails = new List<string>();
        }

        public TeacherMetrics Clone()
        {
            TeacherMetrics m = (TeacherMetrics)this.MemberwiseClone();
            m.SingleDetails = new List<string>(SingleDetails);
            m.LunchDetails = new List<string>(LunchDetails);
            return m;
        }
    }

    public sealed class TargetVector
    {
        public int HardViolations;
        public int LunchBridges;
        public int SingleSessions;
        public int Gaps;
        public int SplitDays;
        public int SoftPenalty;
        public int Score;
        public int CollateralWorsen;
        public int MovedLessons;

        public long HeuristicCost(int collisions, int classViolations)
        {
            long v = 0;
            v += (long)HardViolations * 300000L;
            v += (long)collisions * 18000L;
            v += (long)classViolations * 120000L;
            v += (long)LunchBridges * 22000L;
            v += (long)SingleSessions * 5000L;
            v += (long)Gaps * 1200L;
            v += (long)SplitDays * 350L;
            v += (long)SoftPenalty * 25000L;
            v += (long)Score * 4L;
            v += (long)CollateralWorsen * 35L;
            v += MovedLessons;
            return v;
        }
    }

    public sealed class Objective
    {
        public int TeacherCollisionCount;
        public int ClassRuleViolationCount;
        public int HardConstraintViolations;
        public int TargetLunchBridges;
        public int TargetSingleSessions;
        public int TargetGaps;
        public int TargetSplitDays;
        public int TargetSoftPenalty;
        public int TargetScore;
        public int CollateralWorsen;
        public int MovedLessons;
    }

    public sealed class SwapMove
    {
        public string ClassName;
        public string KeyA;
        public string KeyB;
        public int Length = 1;
        public string TeacherA;
        public string TeacherB;
        public string LessonA;
        public string LessonB;

        public SwapMove Clone()
        {
            return (SwapMove)this.MemberwiseClone();
        }

        public string Signature()
        {
            return ClassName + "|" + KeyA + "<>" + KeyB + "|" + Length;
        }
    }

    public sealed class MoveLesson
    {
        public string LessonId;
        public string Teacher;
        public string ClassName;
        public string Subject;
        public string OldKey;
        public string NewKey;
        public string OldClassRef;
        public string NewClassRef;
        public string OldTeacherRef;
        public string NewTeacherRef;
        public string Risk;
    }

    public sealed class MoveAction
    {
        public int Step;
        public int Group;
        public string Action;
        public string LessonId;
        public string Teacher;
        public string ClassName;
        public string Subject;
        public string OldTime;
        public string NewTime;
        public string ClassCellRef;
        public string TeacherCellRef;
        public string Reason;
        public string Risk;
        public string Note;
    }

    public sealed class MoveGroup
    {
        public int Group;
        public List<SwapMove> SearchSwaps;
        public List<MoveLesson> Lessons;
        public string Reason;
        public TargetVector Before;
        public TargetVector After;

        public MoveGroup()
        {
            SearchSwaps = new List<SwapMove>();
            Lessons = new List<MoveLesson>();
        }
    }

    public sealed class TeacherDelta
    {
        public string Teacher;
        public TeacherMetrics Before;
        public TeacherMetrics After;
        public int Improvement;
        public int HardBefore;
        public int HardAfter;
        public int SoftBefore;
        public int SoftAfter;
        public string ConstraintSummary;
        public bool Target;
    }

    public sealed class ValidationResult
    {
        public int TeacherCollisionCount;
        public int HardCellChangeCount;
        public int ClassLessonCountErrors;
        public int ClassRuleViolationCount;
        public int TargetHardConstraintViolations;
        public int WorsenedNonTargetTeachers;
        public int ProtectionViolationCount;
        public bool ReplayPassed = true;
        public List<string> Messages;

        public ValidationResult() { Messages = new List<string>(); }
        public bool IsSafe { get { return TeacherCollisionCount == 0 && HardCellChangeCount == 0 && ClassLessonCountErrors == 0 && ClassRuleViolationCount == 0 && TargetHardConstraintViolations == 0 && ProtectionViolationCount == 0 && ReplayPassed; } }
    }

    public sealed class OptimizationResult
    {
        public SchoolState FinalState;
        public int SearchNodes;
        public bool SearchLimitReached;
        public double SearchSeconds;
        public Objective Baseline;
        public Objective Final;
        public List<MoveGroup> Groups;
        public List<MoveAction> Actions;
        public List<TeacherDelta> TeacherDeltas;
        public ValidationResult Validation;
        public AppSettings Settings;
        public List<string> Warnings;

        public OptimizationResult()
        {
            Groups = new List<MoveGroup>();
            Actions = new List<MoveAction>();
            TeacherDeltas = new List<TeacherDelta>();
            Warnings = new List<string>();
        }
    }

    internal sealed class LessonLocation
    {
        public string ClassName;
        public string Key;
        public ClassCell Cell;
    }

    internal sealed class SearchBudget
    {
        public System.Diagnostics.Stopwatch Watch = System.Diagnostics.Stopwatch.StartNew();
        public int Nodes;
        public bool Exhausted;
        public System.Threading.CancellationToken Cancellation;
        public bool Allow(AppSettings settings)
        {
            Cancellation.ThrowIfCancellationRequested();
            if (Nodes >= settings.SearchNodeLimit || Watch.Elapsed.TotalSeconds >= settings.SearchSeconds)
            { Exhausted = true; return false; }
            Nodes++; return true;
        }
    }

    internal sealed class SearchNode
    {
        public SchoolState State;
        public List<SwapMove> Path;
        public HashSet<string> TouchedTeachers;
        public int Collisions;
        public int ClassViolations;
        public TargetVector Vector;
        public long Heuristic;
    }

    internal sealed class ChainSolution
    {
        public SchoolState State;
        public List<SwapMove> Path;
        public TargetVector Vector;
    }

    public static partial class HumaneOptimizer
    {
        public static Dictionary<string, Dictionary<string, int>> BuildTeacherOccupancy(SchoolState state)
        {
            Dictionary<string, Dictionary<string, int>> map = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            foreach (SchoolClass c in state.Classes.Values)
            {
                foreach (KeyValuePair<string, ClassCell> pair in c.Slots)
                {
                    ClassCell cell = pair.Value;
                    if (cell == null || String.IsNullOrWhiteSpace(cell.Teacher)) continue;
                    Dictionary<string, int> slots;
                    if (!map.TryGetValue(cell.Teacher, out slots))
                    {
                        slots = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        map[cell.Teacher] = slots;
                    }
                    if (!slots.ContainsKey(pair.Key)) slots[pair.Key] = 0;
                    slots[pair.Key]++;
                }
            }
            return map;
        }

        public static int CountTeacherCollisions(SchoolState state, out HashSet<string> collisionTeachers)
        {
            collisionTeachers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int count = 0;
            foreach (KeyValuePair<string, Dictionary<string, int>> t in BuildTeacherOccupancy(state))
            {
                foreach (int n in t.Value.Values)
                {
                    if (n > 1)
                    {
                        count += n - 1;
                        collisionTeachers.Add(t.Key);
                    }
                }
            }
            return count;
        }

        private static TeacherMetrics MeasureTeacherFromSchedule(Dictionary<string, int> schedule, AppSettings settings)
        {
            TeacherMetrics m = new TeacherMetrics();
            if (schedule == null) schedule = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            m.Lessons = schedule.Values.Sum();
            foreach (string day in TkbConst.Days)
            {
                Dictionary<string, List<int>> bySession = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
                foreach (string session in TkbConst.Sessions)
                {
                    List<int> periods = new List<int>();
                    for (int p = 1; p <= 5; p++)
                    {
                        int n;
                        if (schedule.TryGetValue(TkbConst.Slot(session, day, p), out n) && n > 0) periods.Add(p);
                    }
                    bySession[session] = periods;
                    if (TkbConst.SameText(day, "Thứ 7")) m.SaturdayLessons += periods.Count;
                    if (periods.Count > 0)
                    {
                        m.Gaps += periods.Max() - periods.Min() + 1 - periods.Count;
                        if (periods.Count == 1)
                        {
                            m.SingleSessions++;
                            m.SingleDetails.Add(day + " " + session.ToLowerInvariant() + " tiết " + periods[0].ToString());
                        }
                        for (int g = 1; g < periods.Count; g++)
                        {
                            int gap = periods[g] - periods[g-1] - 1;
                            m.MaxGapRun = Math.Max(m.MaxGapRun, gap);
                            if (gap >= 2) m.GapRunsTwoPlus++;
                        }
                        int run = 1, localMax = 1;
                        for (int i = 1; i < periods.Count; i++)
                        {
                            run = periods[i] == periods[i - 1] + 1 ? run + 1 : 1;
                            if (run > localMax) localMax = run;
                        }
                        if (localMax > m.MaxRun) m.MaxRun = localMax;
                    }
                }
                if (bySession["Sáng"].Count > 0 && bySession["Chiều"].Count > 0) m.SplitDays++;
                if (bySession["Sáng"].Contains(5) && bySession["Chiều"].Contains(1))
                {
                    m.LunchBridges++;
                    m.LunchDetails.Add(day);
                }
            }
            int longPenalty = Math.Max(0, m.MaxRun - 4) * settings.WeightLongRun;
            m.Score = m.SaturdayLessons * (settings.NoSaturday ? 1000 : settings.WeightSaturday) + m.LunchBridges * settings.WeightLunch + m.SingleSessions * settings.WeightSingle + m.Gaps * settings.WeightGap + m.SplitDays * settings.WeightSplit + longPenalty;
            return m;
        }

        public static TeacherMetrics MeasureTeacher(SchoolState state, string teacher, AppSettings settings)
        {
            Dictionary<string, Dictionary<string, int>> all = BuildTeacherOccupancy(state);
            Dictionary<string, int> schedule;
            if (!all.TryGetValue(teacher, out schedule)) schedule = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            return MeasureTeacherFromSchedule(schedule, settings);
        }

        public static Dictionary<string, TeacherMetrics> MeasureAllTeachers(SchoolState state, AppSettings settings)
        {
            Dictionary<string, Dictionary<string, int>> occupancy = BuildTeacherOccupancy(state);
            HashSet<string> names = new HashSet<string>(state.TeacherNames, StringComparer.OrdinalIgnoreCase);
            foreach (string t in occupancy.Keys) names.Add(t);
            Dictionary<string, TeacherMetrics> result = new Dictionary<string, TeacherMetrics>(StringComparer.OrdinalIgnoreCase);
            foreach (string t in names)
            {
                Dictionary<string, int> schedule;
                if (!occupancy.TryGetValue(t, out schedule)) schedule = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                result[t] = MeasureTeacherFromSchedule(schedule, settings);
            }
            return result;
        }

        private static TeacherConstraint ConstraintFor(AppSettings settings, string teacher)
        {
            return settings.Constraints.FirstOrDefault(x => TkbConst.SameText(x.Teacher, teacher));
        }

        private static int HardConstraintViolations(SchoolState state, string teacher, AppSettings settings)
        {
            TeacherConstraint c = ConstraintFor(settings, teacher);
            if (c == null) return 0;
            int n = 0;
            foreach (SchoolClass cl in state.Classes.Values)
                foreach (KeyValuePair<string, ClassCell> pair in cl.Slots)
                    if (pair.Value != null && TkbConst.SameText(pair.Value.Teacher, teacher) && c.HardUnavailable.Contains(pair.Key)) n++;
            Dictionary<string, Dictionary<string,int>> occupancy = BuildTeacherOccupancy(state);
            Dictionary<string,int> schedule;
            if (!occupancy.TryGetValue(teacher,out schedule)) schedule = new Dictionary<string,int>();
            n += c.Patterns.Where(r => r.Hard).Sum(r => PatternEvaluator.Violations(schedule,r));
            return n;
        }

        private static int SoftPenalty(SchoolState state, string teacher, AppSettings settings)
        {
            TeacherConstraint c = ConstraintFor(settings, teacher);
            if (c == null) return 0;
            int p = 0;
            foreach (SchoolClass cl in state.Classes.Values)
            {
                foreach (KeyValuePair<string, ClassCell> pair in cl.Slots)
                {
                    if (pair.Value == null || !TkbConst.SameText(pair.Value.Teacher, teacher)) continue;
                    if (c.SoftAvoid.Contains(pair.Key)) p += c.SoftWeights.ContainsKey(pair.Key)?c.SoftWeights[pair.Key]:3;
                    if (c.PreferredDays.Count > 0)
                    {
                        string session, day; int period;
                        TkbConst.DecodeSlot(pair.Key, out session, out day, out period);
                        if (!c.PreferredDays.Contains(day)) p++;
                    }
                }
            }
            Dictionary<string, Dictionary<string,int>> occupancy = BuildTeacherOccupancy(state);
            Dictionary<string,int> schedule;
            if (!occupancy.TryGetValue(teacher,out schedule)) schedule = new Dictionary<string,int>();
            p += c.Patterns.Where(r => !r.Hard).Sum(r => PatternEvaluator.Violations(schedule,r) * r.Weight);
            return p;
        }

        private static bool IsGrade10Or11(string className)
        {
            return (className ?? "").StartsWith("10/") || (className ?? "").StartsWith("11/");
        }

        private static int CountClassRuleViolations(SchoolState state, AppSettings settings)
        {
            if (!settings.MaxSubjectPerClassSession.HasValue) return 0;
            int v = 0;
            foreach (SchoolClass c in state.Classes.Values)
            {
                foreach (string day in TkbConst.Days)
                {
                    foreach (string session in TkbConst.Sessions)
                    {
                        Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        for (int p = 1; p <= 5; p++)
                        {
                            ClassCell cell;
                            if (!c.Slots.TryGetValue(TkbConst.Slot(session, day, p), out cell) || cell == null) continue;
                            if (cell.Hard && !settings.CountLockedInClassRules) continue;
                            string subject = cell.Subject ?? "";
                            if (!counts.ContainsKey(subject)) counts[subject] = 0;
                            counts[subject]++;
                        }
                        foreach (int n in counts.Values) if (n > settings.MaxSubjectPerClassSession.Value) v += n - settings.MaxSubjectPerClassSession.Value;
                    }
                }
            }
            return v;
        }

        private static Dictionary<string, LessonLocation> LessonMap(SchoolState state)
        {
            Dictionary<string, LessonLocation> map = new Dictionary<string, LessonLocation>(StringComparer.OrdinalIgnoreCase);
            foreach (SchoolClass c in state.Classes.Values)
                foreach (KeyValuePair<string, ClassCell> pair in c.Slots)
                    if (pair.Value != null && !String.IsNullOrWhiteSpace(pair.Value.LessonId))
                        map[pair.Value.LessonId] = new LessonLocation { ClassName = c.Name, Key = pair.Key, Cell = pair.Value };
            return map;
        }

        private static int MovedLessonCount(SchoolState baseline, SchoolState state)
        {
            Dictionary<string, LessonLocation> a = LessonMap(baseline);
            Dictionary<string, LessonLocation> b = LessonMap(state);
            int n = 0;
            foreach (string id in a.Keys)
            {
                LessonLocation x;
                if (b.TryGetValue(id, out x) && !TkbConst.SameText(a[id].Key, x.Key)) n++;
            }
            return n;
        }

        private static int CollateralWorsenFromMetrics(Dictionary<string, TeacherMetrics> now, AppSettings settings, Dictionary<string, TeacherMetrics> baselineMetrics)
        {
            int total = 0;
            foreach (KeyValuePair<string, TeacherMetrics> pair in baselineMetrics)
            {
                if (settings.TargetTeachers.Contains(pair.Key)) continue;
                TeacherMetrics x;
                if (!now.TryGetValue(pair.Key, out x)) continue;
                total += Math.Max(0, x.Score - pair.Value.Score);
            }
            return total;
        }

        private static TargetVector MakeTargetVector(SchoolState baseline, SchoolState state, AppSettings settings, Dictionary<string, TeacherMetrics> baselineMetrics)
        {
            TargetVector v = new TargetVector();
            Dictionary<string, TeacherMetrics> now = MeasureAllTeachers(state, settings);
            foreach (string teacher in settings.TargetTeachers)
            {
                TeacherMetrics m;
                if (!now.TryGetValue(teacher, out m)) m = new TeacherMetrics();
                v.HardViolations += HardConstraintViolations(state, teacher, settings);
                v.LunchBridges += m.LunchBridges;
                v.SingleSessions += m.SingleSessions;
                v.Gaps += m.Gaps;
                v.SplitDays += m.SplitDays;
                v.SoftPenalty += SoftPenalty(state, teacher, settings);
                v.Score += m.Score;
            }
            v.CollateralWorsen = CollateralWorsenFromMetrics(now, settings, baselineMetrics);
            v.MovedLessons = MovedLessonCount(baseline, state);
            return v;
        }

        private static int CompareVector(TargetVector a, TargetVector b)
        {
            int[] xa = { a.HardViolations, a.SoftPenalty, a.LunchBridges, a.SingleSessions, a.Gaps, a.SplitDays, a.Score, a.CollateralWorsen, a.MovedLessons };
            int[] xb = { b.HardViolations, b.SoftPenalty, b.LunchBridges, b.SingleSessions, b.Gaps, b.SplitDays, b.Score, b.CollateralWorsen, b.MovedLessons };
            for (int i = 0; i < xa.Length; i++)
            {
                if (xa[i] < xb[i]) return -1;
                if (xa[i] > xb[i]) return 1;
            }
            return 0;
        }

        private static bool IsNoWorse(TeacherMetrics before, TeacherMetrics after, int tolerance)
        {
            if (after.LunchBridges > before.LunchBridges) return false;
            if (after.SingleSessions > before.SingleSessions || after.GapRunsTwoPlus > before.GapRunsTwoPlus) return false;
            return after.Score <= before.Score + tolerance;
        }

        private static bool FinalCollateralAllowed(SchoolState state, AppSettings settings, Dictionary<string, TeacherMetrics> baselineMetrics)
        {
            if (!settings.NoTeacherWorse) return true;
            Dictionary<string, TeacherMetrics> now = MeasureAllTeachers(state, settings);
            foreach (KeyValuePair<string, TeacherMetrics> pair in baselineMetrics)
            {
                if (settings.TargetTeachers.Contains(pair.Key)) continue;
                TeacherMetrics x;
                if (now.TryGetValue(pair.Key, out x) && !IsNoWorse(pair.Value, x, settings.MaxWorsen)) return false;
            }
            return true;
        }

        private static bool LinkedToNeighbor(SchoolClass entry, string key)
        {
            ClassCell current;
            if (!entry.Slots.TryGetValue(key, out current) || current == null) return false;
            string session, day; int period;
            TkbConst.DecodeSlot(key, out session, out day, out period);
            foreach (int neighbor in new[] { period - 1, period + 1 })
            {
                if (neighbor < 1 || neighbor > 5) continue;
                ClassCell other;
                if (entry.Slots.TryGetValue(TkbConst.Slot(session, day, neighbor), out other) && other != null && TkbConst.SameText(other.Subject, current.Subject)) return true;
            }
            return false;
        }

        private static bool SlotAllowedForClass(string className, string key, AppSettings settings)
        {
            HashSet<string> domain;
            if(settings.ClassSlotDomain.TryGetValue(className,out domain)&&!domain.Contains(key))return false;
            string session, day; int period;
            TkbConst.DecodeSlot(key, out session, out day, out period);
            if (settings.NoSaturday && TkbConst.SameText(day, "Thứ 7")) return false;
            if (settings.KeepFriday5ForGrade10And11 && IsGrade10Or11(className) && TkbConst.SameText(day, "Thứ 6") && period == 5) return false;
            return true;
        }

        private static string OffsetKey(string key,int offset)
        {
            string session,day;int period;TkbConst.DecodeSlot(key,out session,out day,out period);
            return period+offset<1||period+offset>5?null:TkbConst.Slot(session,day,period+offset);
        }

        private static ClassCell At(SchoolClass c,string key)
        {
            ClassCell cell;return key!=null&&c.Slots.TryGetValue(key,out cell)?cell:null;
        }

        private static bool BlockAllowed(SchoolClass c,string key,int length,AppSettings settings,bool destination)
        {
            for(int i=0;i<length;i++) {
                string k=OffsetKey(key,i);if(k==null||(destination&&!SlotAllowedForClass(c.Name,k,settings)))return false;
                ClassCell cell=At(c,k);
                if(cell==null){if(settings.PreserveEveryBlank)return false;else continue;}
                if(cell.Hard||String.IsNullOrWhiteSpace(cell.Teacher))return false;
                if(!settings.ProtectAdjacentSubjectPairs)continue;
                // Do not cut either edge of a same-subject block.
                foreach(int neighbor in new[]{i-1,i+1}) {
                    if(neighbor>=0&&neighbor<length)continue;
                    ClassCell other=At(c,OffsetKey(key,neighbor));
                    if(other!=null&&TkbConst.SameText(other.Subject,cell.Subject))return false;
                }
            }
            return true;
        }

        private static List<SwapMove> EnumerateSwaps(SchoolState state,AppSettings settings,HashSet<string> extraFocus)
            => EnumerateSwapStream(state,settings,extraFocus).ToList();

        private static IEnumerable<SwapMove> EnumerateSwapStream(SchoolState state,AppSettings settings,HashSet<string> extraFocus,Func<bool> more=null)
        {
            HashSet<string> focus=new HashSet<string>(settings.TargetTeachers,StringComparer.OrdinalIgnoreCase);
            if(extraFocus!=null)focus.UnionWith(extraFocus);
            HashSet<string> collisions;CountTeacherCollisions(state,out collisions);focus.UnionWith(collisions);
            foreach(SchoolClass c in state.Classes.Values.OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase)) {
                List<string> keys=new List<string>();
                foreach(string session in TkbConst.Sessions)foreach(string day in TkbConst.Days)for(int p=1;p<=5;p++)keys.Add(TkbConst.Slot(session,day,p));
                foreach(string ka in keys) {
                    if(more!=null&&!more())yield break;
                    ClassCell a=At(c,ka);if(a==null||!focus.Contains(a.Teacher??""))continue;
                    foreach(int length in new[]{1,2}) {
                        if(!BlockAllowed(c,ka,length,settings,false))continue;
                        if(length==2) {
                            ClassCell second=At(c,OffsetKey(ka,1));
                            if(second==null||!TkbConst.SameText(a.Subject,second.Subject)||!TkbConst.SameText(a.Teacher,second.Teacher))continue;
                        }
                        string sa,da;int pa;TkbConst.DecodeSlot(ka,out sa,out da,out pa);
                        foreach(string kb in keys) {
                            if(more!=null&&!more())yield break;
                            string sb,db;int pb;TkbConst.DecodeSlot(kb,out sb,out db,out pb);
                            if(sa==sb&&da==db&&Math.Abs(pa-pb)<length)continue;
                            if(!settings.AllowCrossSessionClassMoves&&sa!=sb)continue;
                            if(!BlockAllowed(c,kb,length,settings,true))continue;
                            bool reverseAllowed=true;
                            for(int i=0;i<length;i++)if(At(c,OffsetKey(kb,i))!=null&&!SlotAllowedForClass(c.Name,OffsetKey(ka,i),settings))reverseAllowed=false;
                            if(!reverseAllowed)continue;
                            ClassCell b=At(c,kb);
                            if(length==1&&b!=null&&TkbConst.SameText(a.Teacher,b.Teacher))continue;
                            if(length==2&&b!=null&&TkbConst.SameText(a.Teacher,b.Teacher)) {
                                ClassCell b2=At(c,OffsetKey(kb,1));
                                if(b2!=null&&TkbConst.SameText(a.Teacher,b2.Teacher))continue;
                            }
                            yield return new SwapMove{ClassName=c.Name,KeyA=ka,KeyB=kb,Length=length,
                                TeacherA=a.Teacher,TeacherB=b==null?null:b.Teacher,LessonA=a.LessonId,LessonB=b==null?null:b.LessonId};
                        }
                    }
                }
            }
        }

        private static int CheapSwapPriority(SwapMove move, AppSettings settings)
        {
            int score = 0;
            if (!String.IsNullOrWhiteSpace(move.TeacherA) && settings.TargetTeachers.Contains(move.TeacherA)) score += 10000;
            TeacherConstraint c = ConstraintFor(settings, move.TeacherA);
            if (c != null)
            {
                if (c.HardUnavailable.Contains(move.KeyA)) score += 12000;
                if (c.HardUnavailable.Contains(move.KeyB)) score -= 15000;
                if (c.SoftAvoid.Contains(move.KeyA)) score += 3000;
                if (c.SoftAvoid.Contains(move.KeyB)) score -= 4000;
                if (c.PreferredDays.Count > 0)
                {
                    string s1, d1; int p1; TkbConst.DecodeSlot(move.KeyB, out s1, out d1, out p1);
                    if (c.PreferredDays.Contains(d1)) score += 1800;
                }
            }
            if(c!=null)for(int i=1;i<move.Length;i++) {
                if(c.HardUnavailable.Contains(OffsetKey(move.KeyA,i)))score+=12000;
                if(c.HardUnavailable.Contains(OffsetKey(move.KeyB,i)))score-=15000;
            }
            if (!String.IsNullOrWhiteSpace(move.TeacherB) && settings.TargetTeachers.Contains(move.TeacherB)) score += 4000;
            return score;
        }

        private static void ApplySwap(SchoolState state,SwapMove move)
        {
            SchoolClass c=state.Classes[move.ClassName];
            for(int i=0;i<move.Length;i++) {
                string ka=OffsetKey(move.KeyA,i),kb=OffsetKey(move.KeyB,i);
                ClassCell a=At(c,ka),b=At(c,kb);c.Slots[ka]=b;c.Slots[kb]=a;
            }
        }

        private static string Fingerprint(SchoolState state)
        {
            StringBuilder sb = new StringBuilder();
            foreach (SchoolClass c in state.Classes.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                sb.Append(c.Name).Append(':');
                foreach (KeyValuePair<string, ClassCell> p in c.Slots.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
                    if (p.Value != null) sb.Append(p.Key).Append('=').Append(p.Value.LessonId).Append(';');
                sb.Append('|');
            }
            return sb.ToString();
        }

        private static bool HardConstraintsNoWorse(SchoolState currentBase, SchoolState candidate, AppSettings settings)
        {
            foreach (string teacher in settings.TargetTeachers)
            {
                int before = HardConstraintViolations(currentBase, teacher, settings);
                int after = HardConstraintViolations(candidate, teacher, settings);
                if (after > before) return false;
            }
            return true;
        }

        private static bool IsFinalSafe(SchoolState currentBase, SchoolState candidate, AppSettings settings, Dictionary<string, TeacherMetrics> baselineMetrics)
        {
            HashSet<string> ct;
            if (CountTeacherCollisions(candidate, out ct) > 0) return false;
            if (!HardConstraintsNoWorse(currentBase, candidate, settings)) return false;
            if (CountClassRuleViolations(candidate, settings) > CountClassRuleViolations(currentBase, settings)) return false;
            if (!FinalCollateralAllowed(candidate, settings, baselineMetrics)) return false;
            return true;
        }

        private static ChainSolution FindBestChain(SchoolState globalBaseline, SchoolState start, AppSettings settings, Dictionary<string, TeacherMetrics> baselineMetrics, Action<int, string> progress, int groupIndex, SearchBudget budget)
        {
            TargetVector startVector = MakeTargetVector(globalBaseline, start, settings, baselineMetrics);
            HashSet<string> ct;
            int startCollisions = CountTeacherCollisions(start, out ct);
            SearchNode root = new SearchNode
            {
                State = start.Clone(),
                Path = new List<SwapMove>(),
                TouchedTeachers = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                Collisions = startCollisions,
                ClassViolations = CountClassRuleViolations(start, settings),
                Vector = startVector,
                Heuristic = startVector.HeuristicCost(startCollisions, CountClassRuleViolations(start, settings))
            };
            List<SearchNode> beam = new List<SearchNode> { root };
            ChainSolution best = null;
            int foundDepth = 0;
            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
            visited.Add(Fingerprint(root.State));

            for (int depth = 1; depth <= settings.ChainDepth; depth++)
            {
                budget.Cancellation.ThrowIfCancellationRequested();
                List<SearchNode> next = new List<SearchNode>();
                foreach (SearchNode node in beam)
                {
                    List<SwapMove> swaps = EnumerateSwaps(node.State, settings, node.TouchedTeachers)
                        .OrderByDescending(x => CheapSwapPriority(x, settings))
                        .Take(Math.Max(settings.MaxCandidateSwaps * 2, 240))
                        .ToList();
                    List<SearchNode> local = new List<SearchNode>();
                    foreach (SwapMove s in swaps)
                    {
                        if (!budget.Allow(settings)) return best;
                        if (node.Path.Count > 0 && node.Path[node.Path.Count - 1].ClassName == s.ClassName && node.Path[node.Path.Count - 1].KeyA == s.KeyB && node.Path[node.Path.Count - 1].KeyB == s.KeyA && node.Path[node.Path.Count - 1].Length == s.Length) continue;
                        SchoolState x = node.State.Clone();
                        ApplySwap(x, s);
                        string fp = Fingerprint(x);
                        if (visited.Contains(fp)) continue;
                        visited.Add(fp);
                        HashSet<string> collisionsTeachers;
                        int collisions = CountTeacherCollisions(x, out collisionsTeachers);
                        int classV = CountClassRuleViolations(x, settings);
                        TargetVector vec = MakeTargetVector(globalBaseline, x, settings, baselineMetrics);
                        HashSet<string> touched = new HashSet<string>(node.TouchedTeachers, StringComparer.OrdinalIgnoreCase);
                        if (!String.IsNullOrWhiteSpace(s.TeacherA)) touched.Add(s.TeacherA);
                        if (!String.IsNullOrWhiteSpace(s.TeacherB)) touched.Add(s.TeacherB);
                        for (int k=0;k<s.Length;k++)
                        {
                            ClassCell ca=At(node.State.Classes[s.ClassName],OffsetKey(s.KeyA,k));
                            ClassCell cb=At(node.State.Classes[s.ClassName],OffsetKey(s.KeyB,k));
                            if(ca!=null&&!String.IsNullOrWhiteSpace(ca.Teacher))touched.Add(ca.Teacher);
                            if(cb!=null&&!String.IsNullOrWhiteSpace(cb.Teacher))touched.Add(cb.Teacher);
                        }
                        touched.UnionWith(collisionsTeachers);
                        SearchNode nn = new SearchNode();
                        nn.State = x;
                        nn.Path = new List<SwapMove>(node.Path.Select(y => y.Clone()));
                        nn.Path.Add(s.Clone());
                        nn.TouchedTeachers = touched;
                        nn.Collisions = collisions;
                        nn.ClassViolations = classV;
                        nn.Vector = vec;
                        nn.Heuristic = vec.HeuristicCost(collisions, classV);
                        local.Add(nn);

                        if ((!settings.MaxMovedLessons.HasValue || MovedLessonCount(globalBaseline,x)<=settings.MaxMovedLessons.Value) && IsFinalSafe(start, x, settings, baselineMetrics) && CompareVector(vec, startVector) < 0)
                        {
                            if (best == null || CompareVector(vec, best.Vector) < 0 || (CompareVector(vec, best.Vector) == 0 && nn.Path.Count < best.Path.Count))
                                best = new ChainSolution { State = x.Clone(), Path = new List<SwapMove>(nn.Path.Select(y => y.Clone())), Vector = vec };
                        }
                    }
                    foreach (SearchNode n in local.OrderBy(z => z.Heuristic).Take(settings.MaxCandidateSwaps)) next.Add(n);
                }
                beam = next.OrderBy(z => z.Heuristic).Take(settings.BeamWidth).ToList();
                if (progress != null) progress(groupIndex, "Nhóm " + groupIndex.ToString() + ": đang dò chuỗi độ sâu " + depth.ToString() + "/" + settings.ChainDepth.ToString() + " (" + beam.Count.ToString() + " trạng thái giữ lại)");
                // So sánh thêm một tầng sau cải thiện đầu tiên; không cam kết tối ưu toàn cục.
                // Cách này vừa đúng tinh thần ít xáo trộn, vừa tránh tìm sâu không cần thiết trên TKB 60–80 giáo viên.
                if (best != null)
                {
                    if(foundDepth==0)foundDepth=depth;
                    // One extra level compares alternatives instead of taking the first improvement.
                    if(depth>=foundDepth+1) return best;
                }
                if (beam.Count == 0) break;
            }
            return best;
        }

        private static List<MoveLesson> DiffLessons(SchoolState before, SchoolState after, ParsedWorkbook parsed, AppSettings settings)
        {
            Dictionary<string, LessonLocation> a = LessonMap(before);
            Dictionary<string, LessonLocation> b = LessonMap(after);
            List<MoveLesson> list = new List<MoveLesson>();
            foreach (string id in a.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                LessonLocation y;
                if (!b.TryGetValue(id, out y)) continue;
                LessonLocation x = a[id];
                if (TkbConst.SameText(x.Key, y.Key)) continue;
                ClassCell cell = x.Cell;
                MoveLesson m = new MoveLesson();
                m.LessonId = id; m.Teacher = cell.Teacher; m.ClassName = x.ClassName; m.Subject = cell.Subject; m.OldKey = x.Key; m.NewKey = y.Key;
                string keyOldClass = x.ClassName + "|" + x.Key;
                string keyNewClass = y.ClassName + "|" + y.Key;
                string keyOldTeacher = (cell.Teacher ?? "") + "|" + x.Key;
                string keyNewTeacher = (cell.Teacher ?? "") + "|" + y.Key;
                parsed.ClassSlotRefs.TryGetValue(keyOldClass, out m.OldClassRef);
                parsed.ClassSlotRefs.TryGetValue(keyNewClass, out m.NewClassRef);
                parsed.TeacherSlotRefs.TryGetValue(keyOldTeacher, out m.OldTeacherRef);
                parsed.TeacherSlotRefs.TryGetValue(keyNewTeacher, out m.NewTeacherRef);
                m.Risk = settings.SpecialRoomSubjects.Contains(cell.Subject ?? "") ? "Vừa – kiểm tra phòng/thiết bị" : "Thấp";
                list.Add(m);
            }
            return list;
        }

        private static string GroupReason(TargetVector before, TargetVector after)
        {
            List<string> p = new List<string>();
            if (after.HardViolations < before.HardViolations) p.Add("gỡ ràng buộc bận/họp");
            if (after.LunchBridges < before.LunchBridges) p.Add("giảm dạy tiết 5 sáng → tiết 1 chiều");
            if (after.SingleSessions < before.SingleSessions) p.Add("giảm buổi chỉ 1 tiết");
            if (after.Gaps < before.Gaps) p.Add("giảm tiết trống/chẻ tiết");
            if (after.SoftPenalty < before.SoftPenalty) p.Add("đúng ưu tiên cá nhân");
            if (p.Count == 0) p.Add("làm mượt TKB giáo viên");
            return String.Join("; ", p.ToArray());
        }

        private static Objective MakeObjective(SchoolState baseline, SchoolState state, AppSettings settings, Dictionary<string, TeacherMetrics> baselineMetrics)
        {
            Objective o = new Objective();
            HashSet<string> ct;
            o.TeacherCollisionCount = CountTeacherCollisions(state, out ct);
            o.ClassRuleViolationCount = CountClassRuleViolations(state, settings);
            TargetVector v = MakeTargetVector(baseline, state, settings, baselineMetrics);
            o.HardConstraintViolations = v.HardViolations;
            o.TargetLunchBridges = v.LunchBridges;
            o.TargetSingleSessions = v.SingleSessions;
            o.TargetGaps = v.Gaps;
            o.TargetSplitDays = v.SplitDays;
            o.TargetSoftPenalty = v.SoftPenalty;
            o.TargetScore = v.Score;
            o.CollateralWorsen = v.CollateralWorsen;
            o.MovedLessons = v.MovedLessons;
            return o;
        }

        private static ValidationResult Validate(SchoolState baseline, SchoolState finalState, AppSettings settings, Dictionary<string, TeacherMetrics> baselineMetrics)
        {
            ValidationResult v = new ValidationResult();
            if(settings.MaxMovedLessons.HasValue&&MovedLessonCount(baseline,finalState)>settings.MaxMovedLessons.Value){v.ProtectionViolationCount++;v.Messages.Add("Vượt giới hạn số mã tiết đổi vị trí cuối.");}
            HashSet<string> ct;
            v.TeacherCollisionCount = CountTeacherCollisions(finalState, out ct);
            v.ClassRuleViolationCount = CountClassRuleViolations(finalState, settings);
            foreach (string t in settings.TargetTeachers) v.TargetHardConstraintViolations += HardConstraintViolations(finalState, t, settings);
            Dictionary<string, LessonLocation> a = LessonMap(baseline);
            Dictionary<string, LessonLocation> b = LessonMap(finalState);
            foreach (string id in a.Keys)
            {
                LessonLocation y;
                if (!b.TryGetValue(id, out y))
                {
                    v.ClassLessonCountErrors++;
                    v.Messages.Add("Mất mã tiết " + id + ".");
                    continue;
                }
                if(!TkbConst.SameText(a[id].ClassName,y.ClassName)||!TkbConst.SameText(a[id].Cell.Subject,y.Cell.Subject)||!TkbConst.SameText(a[id].Cell.Teacher,y.Cell.Teacher))
                {v.ClassLessonCountErrors++;v.Messages.Add("Sai lớp/môn/giáo viên của tiết "+id);}
                if (a[id].Cell.Hard && !TkbConst.SameText(a[id].Key, y.Key))
                {
                    v.HardCellChangeCount++;
                    v.Messages.Add("Tiết khóa cứng bị di chuyển: " + id + " " + a[id].Cell.Subject + ".");
                }
            }
            foreach (SchoolClass c in baseline.Classes.Values)
            {
                SchoolClass f;
                if (!finalState.Classes.TryGetValue(c.Name, out f)) { v.ClassLessonCountErrors++; continue; }
                if (c.Slots.Values.Count(x => x != null) != f.Slots.Values.Count(x => x != null)) v.ClassLessonCountErrors++;
            }
            foreach(SchoolClass cl in finalState.Classes.Values)foreach(KeyValuePair<string,ClassCell> pair in cl.Slots)
                if(pair.Value!=null&&!SlotAllowedForClass(cl.Name,pair.Key,settings)) {
                    v.ProtectionViolationCount++;v.Messages.Add("Vi phạm khung khóa toàn trường: "+cl.Name+" "+TkbConst.SlotDisplay(pair.Key));
                }
            if(a.Count!=b.Count) {v.ClassLessonCountErrors++;v.Messages.Add("Số mã tiết trước/sau khác nhau.");}
            int actualCount=finalState.Classes.Values.Sum(cl=>cl.Slots.Values.Count(cell=>cell!=null));
            if(actualCount!=b.Count){v.ClassLessonCountErrors++;v.Messages.Add("Mã tiết bị lặp trong kết quả.");}
            if(settings.ProtectAdjacentSubjectPairs)foreach(SchoolClass cl in baseline.Classes.Values)
                foreach(KeyValuePair<string,ClassCell> pair in cl.Slots) {
                    if(pair.Value==null)continue;ClassCell other=At(cl,OffsetKey(pair.Key,1));
                    if(other==null||!TkbConst.SameText(pair.Value.Subject,other.Subject))continue;
                    LessonLocation x,y;
                    if(b.TryGetValue(pair.Value.LessonId,out x)&&b.TryGetValue(other.LessonId,out y)&&OffsetKey(x.Key,1)!=y.Key)
                    {v.HardCellChangeCount++;v.Messages.Add("Cặp tiết bị tách hoặc đảo thứ tự: "+pair.Value.LessonId+" / "+other.LessonId);}
                }
            if(settings.NoTeacherWorse&&!FinalCollateralAllowed(finalState,settings,baselineMetrics))v.ProtectionViolationCount++;
            Dictionary<string, TeacherMetrics> now = MeasureAllTeachers(finalState, settings);
            foreach (KeyValuePair<string, TeacherMetrics> pair in baselineMetrics)
            {
                if (settings.TargetTeachers.Contains(pair.Key)) continue;
                TeacherMetrics x;
                if (now.TryGetValue(pair.Key, out x) && !IsNoWorse(pair.Value, x, settings.MaxWorsen)) v.WorsenedNonTargetTeachers++;
            }
            if (v.TeacherCollisionCount > 0) v.Messages.Add("Còn " + v.TeacherCollisionCount.ToString() + " trùng tiết giáo viên.");
            if (v.ClassRuleViolationCount > 0) v.Messages.Add("Còn " + v.ClassRuleViolationCount.ToString() + " vi phạm tối đa 2 tiết cùng môn/lớp/buổi.");
            if (v.TargetHardConstraintViolations > 0) v.Messages.Add("Còn " + v.TargetHardConstraintViolations.ToString() + " tiết nằm trong ô bận/họp đã khai báo.");
            return v;
        }

        public static List<string> ExplainConstraints(SchoolState state,AppSettings settings)
        {
            List<string> lines=new List<string>();
            Dictionary<string,Dictionary<string,int>> all=BuildTeacherOccupancy(state);
            foreach(TeacherConstraint c in settings.Constraints) {
                Dictionary<string,int> schedule;if(!all.TryGetValue(c.Teacher,out schedule))schedule=new Dictionary<string,int>();
                foreach(string key in c.HardUnavailable.OrderBy(x=>x)) {
                    int count;if(schedule.TryGetValue(key,out count)&&count>0)lines.Add(c.Teacher+": CÒN VI PHẠM ô cấm "+TkbConst.SlotDisplay(key));
                }
                foreach(PatternRule r in c.Patterns) {
                    int n=PatternEvaluator.Violations(schedule,r);
                    lines.Add(c.Teacher+" | "+(r.Hard?"BẮT BUỘC":"ƯU TIÊN")+" | "+r.Text+" | "+(n==0?"ĐẠT":"còn "+n+" đơn vị vi phạm"));
                }
            }
            return lines;
        }

        private static void CheckInput(ParsedWorkbook parsed,AppSettings settings)
        {
            List<string> errors=new List<string>();
            if(settings.MaxMovedLessons.HasValue&&settings.MaxMovedLessons.Value<0)errors.Add("Giới hạn tiết chuyển không hợp lệ.");
            if(settings.SearchSeconds<1||settings.SearchNodeLimit<1||settings.ChainDepth<1)errors.Add("Giới hạn tìm kiếm không hợp lệ.");
            foreach(TeacherConstraint c in settings.Constraints) {
                if(c.SoftWeights.Values.Any(w=>w<1||w>50000)||c.Patterns.Any(r=>!r.Hard&&(r.Weight<1||r.Weight>100)))errors.Add("Trọng số ưu tiên ngoài miền.");
                errors.AddRange(c.Warnings.Select(x=>c.Teacher+": "+x));
                if(!settings.TargetTeachers.Contains(c.Teacher))errors.Add("Ràng buộc chưa được đưa vào phạm vi kiểm định: "+c.Teacher);
            }
            if(parsed.Issues.Count>0)errors.AddRange(parsed.Issues.Select(x=>"Dữ liệu chưa khớp: "+x));
            HashSet<string> collisionTeachers;
            if(CountTeacherCollisions(parsed.State,out collisionTeachers)>0)errors.Add("TKB đầu vào đang trùng giáo viên: "+String.Join(", ",collisionTeachers.ToArray()));
            HashSet<string> ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(SchoolClass cl in parsed.State.Classes.Values)foreach(KeyValuePair<string,ClassCell> pair in cl.Slots) {
                ClassCell cell=pair.Value;if(cell==null)continue;
                if(String.IsNullOrWhiteSpace(cell.LessonId)||!ids.Add(cell.LessonId))errors.Add("Mã tiết thiếu hoặc trùng: "+cell.LessonId);
                TeacherConstraint c=ConstraintFor(settings,cell.Teacher);
                if(cell.Hard&&c!=null&&c.HardUnavailable.Contains(pair.Key))errors.Add("Mâu thuẫn: tiết khóa "+cell.LessonId+" của "+cell.Teacher+" tại "+TkbConst.SlotDisplay(pair.Key)+" nằm trong ô cấm. Cần sửa khai báo khóa hoặc yêu cầu.");
            }
            foreach(TeacherConstraint c in settings.Constraints) {
                int lessons=parsed.State.Classes.Values.Sum(cl=>cl.Slots.Values.Count(x=>x!=null&&TkbConst.SameText(x.Teacher,c.Teacher)));
                if(60-c.HardUnavailable.Count<lessons)errors.Add(c.Teacher+": số ô được phép dạy ít hơn tổng số tiết phải giữ.");
            }
            if(errors.Count>0)throw new InvalidOperationException(String.Join(Environment.NewLine,errors.Take(30).ToArray()));
        }

        private static bool ReplayMatches(SchoolState baseline,SchoolState finalState,List<MoveAction> actions,List<MoveGroup> groups)
        {
            SchoolState replay=baseline.Clone();
            Dictionary<string,ClassCell> removed=new Dictionary<string,ClassCell>();
            foreach(MoveAction action in actions) {
                MoveLesson move=groups.SelectMany(g=>g.Lessons).FirstOrDefault(m=>m.LessonId==action.LessonId);
                if(move==null)return false;
                SchoolClass cl;if(!replay.Classes.TryGetValue(move.ClassName,out cl))return false;
                if(action.Action=="GỠ") {
                    ClassCell c=At(cl,move.OldKey);
                    if(c==null||c.LessonId!=move.LessonId||removed.ContainsKey(c.LessonId))return false;
                    removed[c.LessonId]=c;cl.Slots[move.OldKey]=null;
                } else if(action.Action=="ĐẶT") {
                    ClassCell c;if(!removed.TryGetValue(move.LessonId,out c)||At(cl,move.NewKey)!=null)return false;
                    if(replay.Classes.Values.Any(x=>{ClassCell v=At(x,move.NewKey);return v!=null&&TkbConst.SameText(v.Teacher,c.Teacher);}))return false;
                    cl.Slots[move.NewKey]=c;removed.Remove(move.LessonId);
                } else return false;
            }
            return removed.Count==0&&Fingerprint(replay)==Fingerprint(finalState);
        }

        public static OptimizationResult Optimize(ParsedWorkbook parsed, AppSettings settings, Action<int, string> progress, System.Threading.CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (parsed == null || parsed.State == null) throw new ArgumentNullException("parsed");
            AppSettings cfg = settings.Clone();
            if (cfg.TargetTeachers.Count == 0) throw new InvalidOperationException("Chưa chọn giáo viên cần làm đẹp TKB.");
            foreach (string t in cfg.TargetTeachers)
                if (!parsed.State.TeacherNames.Contains(t)) throw new InvalidOperationException("Không tìm thấy giáo viên “" + t + "” trong file TKB.");

            if(parsed.ClassSlotRefs.Count>0)foreach(string className in parsed.State.Classes.Keys) {
                string prefix=className+"|";
                cfg.ClassSlotDomain[className]=new HashSet<string>(parsed.ClassSlotRefs.Keys.Where(k=>k.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)).Select(k=>k.Substring(prefix.Length)),StringComparer.OrdinalIgnoreCase);
            }
            CheckInput(parsed,cfg);
            SchoolState globalBaseline = parsed.State.Clone();
            SchoolState current = parsed.State.Clone();
            Dictionary<string, TeacherMetrics> baselineMetrics = MeasureAllTeachers(globalBaseline, cfg);
            OptimizationResult output = new OptimizationResult();
            output.Settings = cfg;
            output.Baseline = MakeObjective(globalBaseline, globalBaseline, cfg, baselineMetrics);

            SearchBudget budget = new SearchBudget { Cancellation = cancellation };
            for (int g = 1; g <= cfg.MaxGroups; g++)
            {
                TargetVector beforeVec = MakeTargetVector(globalBaseline, current, cfg, baselineMetrics);
                ChainSolution solution = FindBestChain(globalBaseline, current, cfg, baselineMetrics, progress, g, budget);
                if (solution == null) break;
                List<MoveLesson> moved = DiffLessons(current, solution.State, parsed, cfg);
                if (moved.Count == 0) break;
                MoveGroup group = new MoveGroup();
                group.Group = g;
                group.SearchSwaps = solution.Path;
                group.Lessons = moved;
                group.Before = beforeVec;
                group.After = solution.Vector;
                group.Reason = GroupReason(beforeVec, solution.Vector);
                output.Groups.Add(group);
                current = solution.State.Clone();
                if (progress != null) progress(g, "Đã chốt nhóm " + g.ToString() + ": " + moved.Count.ToString() + " tiết dời – " + group.Reason);
            }

            List<MoveLesson> netMoves = DiffLessons(globalBaseline,current,parsed,cfg);
            output.Groups.Clear();
            if(netMoves.Count>0)output.Groups.Add(new MoveGroup {
                Group=1, Lessons=netMoves, Before=MakeTargetVector(globalBaseline,globalBaseline,cfg,baselineMetrics),
                After=MakeTargetVector(globalBaseline,current,cfg,baselineMetrics),
                Reason="Phương án rút gọn theo vị trí đầu/cuối: mỗi tiết chuyển một lần. GỠ toàn bộ nhóm trước khi ĐẶT."
            });
            cancellation.ThrowIfCancellationRequested();
            output.SearchNodes=budget.Nodes;
            output.SearchLimitReached=budget.Exhausted;
            output.SearchSeconds=budget.Watch.Elapsed.TotalSeconds;
            output.FinalState = current;
            output.Final = MakeObjective(globalBaseline, current, cfg, baselineMetrics);
            Dictionary<string, TeacherMetrics> afterMetrics = MeasureAllTeachers(current, cfg);
            foreach (string t in baselineMetrics.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                TeacherMetrics after;
                if (!afterMetrics.TryGetValue(t, out after)) continue;
                int hb = cfg.TargetTeachers.Contains(t) ? HardConstraintViolations(globalBaseline, t, cfg) : 0;
                int ha = cfg.TargetTeachers.Contains(t) ? HardConstraintViolations(current, t, cfg) : 0;
                int sb = cfg.TargetTeachers.Contains(t) ? SoftPenalty(globalBaseline, t, cfg) : 0;
                int sa = cfg.TargetTeachers.Contains(t) ? SoftPenalty(current, t, cfg) : 0;
                TeacherConstraint con = ConstraintFor(cfg, t);
                TeacherDelta d = new TeacherDelta();
                d.Teacher = t; d.Before = baselineMetrics[t]; d.After = after; d.Improvement = baselineMetrics[t].Score - after.Score;
                d.HardBefore = hb; d.HardAfter = ha; d.SoftBefore = sb; d.SoftAfter = sa; d.Target = cfg.TargetTeachers.Contains(t);
                d.ConstraintSummary = con == null ? "" : con.Summary();
                if (d.Target || d.Improvement != 0 || hb != ha || sb != sa || netMoves.Any(m=>TkbConst.SameText(m.Teacher,t))) output.TeacherDeltas.Add(d);
            }
            output.TeacherDeltas = output.TeacherDeltas.OrderByDescending(x => x.Target).ThenBy(x => x.Teacher, StringComparer.OrdinalIgnoreCase).ToList();
            output.Validation = Validate(globalBaseline, current, cfg, baselineMetrics);

            int step = 1;
            foreach (MoveGroup group in output.Groups)
            {
                foreach (MoveLesson m in group.Lessons.OrderBy(x => x.Teacher).ThenBy(x => x.LessonId))
                {
                    output.Actions.Add(new MoveAction
                    {
                        Step = step++, Group = group.Group, Action = "GỠ", LessonId = m.LessonId, Teacher = m.Teacher, ClassName = m.ClassName, Subject = m.Subject,
                        OldTime = TkbConst.SlotDisplay(m.OldKey), NewTime = "", ClassCellRef = m.OldClassRef, TeacherCellRef = m.OldTeacherRef,
                        Reason = group.Reason, Risk = m.Risk, Note = "Gỡ khỏi TKB; tiết trở về kho chưa xếp. GỠ hết Nhóm trước khi ĐẶT."
                    });
                }
                foreach (MoveLesson m in group.Lessons.OrderBy(x => x.Teacher).ThenBy(x => x.LessonId))
                {
                    output.Actions.Add(new MoveAction
                    {
                        Step = step++, Group = group.Group, Action = "ĐẶT", LessonId = m.LessonId, Teacher = m.Teacher, ClassName = m.ClassName, Subject = m.Subject,
                        OldTime = "", NewTime = TkbConst.SlotDisplay(m.NewKey), ClassCellRef = m.NewClassRef, TeacherCellRef = m.NewTeacherRef,
                        Reason = group.Reason, Risk = m.Risk, Note = "Lấy đúng mã tiết đã GỠ trong Nhóm và đặt vào giờ đích."
                    });
                }
            }
            output.Validation.ReplayPassed=ReplayMatches(globalBaseline,current,output.Actions,output.Groups);
            if(!output.Validation.ReplayPassed)output.Validation.Messages.Add("Mô phỏng lại chuỗi GỠ/ĐẶT không khớp kết quả; không được áp dụng.");
            output.Validation.Messages.AddRange(ExplainConstraints(current,cfg));
            if(!output.Validation.IsSafe) {
                output.Warnings.Add("CHƯA ĐẠT: chưa tìm được phương án thỏa tất cả điều kiện bắt buộc trong phạm vi tìm kiếm. Không phải kết luận vô nghiệm.");
                output.Actions.Clear(); // No actionable sequence for an infeasible candidate.
            }
            if(budget.Exhausted)output.Warnings.Add("Đã chạm giới hạn thời gian/số trạng thái; phương án chưa được chứng minh tối ưu toàn cục.");
            output.Warnings.Add("Phòng học, thiết bị và ràng buộc chưa nhập không nằm trong kiểm định; cần đối chiếu trong STKB trước khi chốt.");
            if (output.Groups.Count == 0) output.Warnings.Add("Không tìm được chuỗi GỠ/ĐẶT an toàn tốt hơn trong độ sâu và mức can thiệp hiện tại.");
            if (progress != null) progress(cfg.MaxGroups, "Hoàn tất tìm phương án và kiểm tra các điều kiện đã khai báo.");
            return output;
        }
    }
}
