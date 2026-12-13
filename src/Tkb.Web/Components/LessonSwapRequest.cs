using Tkb.Data;

namespace Tkb.Web.Components;

public static class LessonSwapRequest
{
    public static CommandSubmission Create(Guid datasetId, NormalizedLesson lesson, Guid? parentId = null)
    {
        if (lesson.Locked)
            throw new InvalidDataException("Tiết này đã được khóa.");

        var session = lesson.Session == "AM" ? "sáng" : "chiều";
        var text = $"Giáo viên {lesson.TeacherId} cần rảnh tiết {lesson.Period} buổi {session} thứ {lesson.Day}, tuần {lesson.Week}.";
        var freeSlot = new CommandConstraint(Guid.NewGuid(), "MUST_FREE", [lesson.TeacherId], [],
            [lesson.Day], [lesson.Session], [lesson.Period], [], "hard", null, null, "", text, 0);

        return new CommandSubmission(datasetId, parentId, text,
            new CommandScope([lesson.Week], "ALL_RELATED_TEACHERS"), [freeSlot]);
    }
}
