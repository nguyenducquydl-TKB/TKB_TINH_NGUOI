#nullable enable
namespace Tkb.Data;

public static class WishDecisionPipeline
{
    public static WishDecision ParseLocal(
        string sourceText,
        NormalizedData data,
        int[] selectedWeeks,
        WishCalendar? calendar,
        Guid tenantId,
        DatasetVersion datasetVersion,
        string policyHash,
        string engine = "LOCAL")
    {
        var parsed = CommandLanguage.Parse(sourceText, data, selectedWeeks, calendar);
        if (parsed.Scope.ExcludedWeeks.Length > 0)
            parsed = (parsed.Scope, parsed.Constraints, parsed.Questions.Append(new CommandQuestion("PARSE_WEEK_EXCEPTION", null, "Ngoại lệ tuần được giữ lại; lượt tìm cần chốt từng tuần áp dụng, không tự bỏ tuần ngoại lệ.")).ToArray());
        return Create(sourceText, tenantId, datasetVersion, policyHash, calendar, parsed, engine, null);
    }

    public static WishDecision Bind(
        string sourceText,
        Guid tenantId,
        DatasetVersion datasetVersion,
        string policyHash,
        WishCalendar? calendar,
        CommandScope scope,
        CommandConstraint[] constraints,
        CommandQuestion[] questions,
        string engine)
    {
        return Create(sourceText, tenantId, datasetVersion, policyHash, calendar,
            (scope, constraints, questions), engine, null);
    }

    public static WishDecision Reconcile(
        WishDecision local,
        WishDecisionProposal proposal,
        NormalizedData data)
    {
        if (local.ContractVersion != WishDecisionContract.Version || proposal.ContractVersion != WishDecisionContract.Version)
            throw new InvalidDataException("Phiên bản hợp đồng diễn giải không khớp.");
        if (proposal.ProposalHash != DataJson.Hash(DataJson.Write(proposal with { ProposalHash = "" })))
            throw new InvalidDataException("Hash đề xuất không khớp nội dung.");
        ValidateProposal(proposal, data);

        if (Equivalent(local.Scope, local.Constraints, proposal.Scope, proposal.Constraints))
        {
            var questions = local.Questions
                .Concat(proposal.Questions)
                .Append(new CommandQuestion("PARSE_AI_REVIEW", null, "Đề xuất đã được đối chiếu với bộ hiểu cục bộ. Rà soát trên biểu mẫu rồi chốt; AI không tự chốt."))
                .DistinctBy(x => (x.Code, x.ConstraintId, x.Message))
                .ToArray();
            var reviewed = local with
            {
                Status = WishDecisionContract.StatusFor("AI_PROPOSAL", questions),
                Engine = "AI_PROPOSAL",
                Questions = questions,
                Proposal = proposal,
                JsonHash = ""
            };
            return reviewed with { JsonHash = WishDecisionContract.Hash(reviewed) };
        }

        var difference = new CommandQuestion(
            "PARSE_PROPOSAL_DIFF",
            null,
            "Đề xuất khác bộ hiểu cục bộ ở người, tuần, ngày, buổi, tiết, ngoại lệ hoặc mức. Giữ cách hiểu cục bộ và yêu cầu sửa/đối chiếu thủ công.");
        var blocked = local with
        {
            Status = "PROPOSAL_REVIEW",
            Engine = "AI_PROPOSAL",
            Questions = local.Questions.Append(difference).DistinctBy(x => (x.Code, x.ConstraintId, x.Message)).ToArray(),
            Proposal = proposal,
            JsonHash = ""
        };
        return blocked with { JsonHash = WishDecisionContract.Hash(blocked) };
    }

    public static WishDecisionProposal ProposalFrom(
        WishDecision local,
        (CommandScope Scope, CommandConstraint[] Constraints, CommandQuestion[] Questions) parsed)
    {
        var proposal = new WishDecisionProposal(
            WishDecisionContract.Version,
            parsed.Questions.Length == 0 ? "PROPOSED" : "NEEDS_CLARIFICATION",
            parsed.Scope,
            parsed.Constraints,
            parsed.Questions,
            "");
        return proposal with { ProposalHash = DataJson.Hash(DataJson.Write(proposal)) };
    }

    static WishDecision Create(
        string sourceText,
        Guid tenantId,
        DatasetVersion datasetVersion,
        string policyHash,
        WishCalendar? calendar,
        (CommandScope Scope, CommandConstraint[] Constraints, CommandQuestion[] Questions) parsed,
        string engine,
        WishDecisionProposal? proposal)
    {
        var suggestions = parsed.Questions
            .Where(x => x.Code is "PARSE_BEAUTIFY" or "PARSE_INFERRED")
            .Select(x => new WishSuggestion("", "INFERRED", "INACTIVE", x.Message))
            .ToArray();
        var decision = new WishDecision(
            WishDecisionContract.Version,
            WishDecisionContract.StatusFor(engine, parsed.Questions),
            engine,
            DataJson.Hash(sourceText),
            tenantId,
            datasetVersion,
            policyHash,
            calendar?.SchoolYearId ?? "",
            calendar?.Version ?? 0,
            parsed.Scope,
            parsed.Constraints,
            parsed.Questions,
            suggestions,
            proposal,
            "");
        return decision with { JsonHash = WishDecisionContract.Hash(decision) };
    }

    static bool Equivalent(CommandScope leftScope, CommandConstraint[] left, CommandScope rightScope, CommandConstraint[] right)
    {
        if (!leftScope.Weeks.Order().SequenceEqual(rightScope.Weeks.Order()) ||
            !leftScope.ExcludedWeeks.Order().SequenceEqual(rightScope.ExcludedWeeks.Order()) ||
            leftScope.Impact != rightScope.Impact || left.Length != right.Length) return false;
        var leftRules = left.Select(Normalize).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var rightRules = right.Select(Normalize).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        return leftRules.SequenceEqual(rightRules, StringComparer.Ordinal);
    }

    static string Normalize(CommandConstraint c) => DataJson.Write(new
    {
        c.Type,
        TeacherIds = c.TeacherIds.Order().ToArray(),
        LessonIds = c.LessonIds.Order().ToArray(),
        Days = c.Days.Order().ToArray(),
        Sessions = c.Sessions.Order().ToArray(),
        Periods = c.Periods.Order().ToArray(),
        ExceptDays = c.ExceptDays.Order().ToArray(),
        c.Strength,
        c.Weight,
        c.Limit,
        c.GroupMetric,
        c.EffectiveFrom,
        c.EffectiveTo
    });

    static void ValidateProposal(WishDecisionProposal proposal, NormalizedData data)
    {
        if (!WishDecisionContract.IsStatus(proposal.Status) && proposal.Status != "PROPOSED")
            throw new InvalidDataException("Trạng thái đề xuất không thuộc allowlist.");
        if (proposal.Scope.Weeks.Any(x => !data.Scope.Weeks.Contains(x)) ||
            proposal.Scope.ExcludedWeeks.Any(x => !data.Scope.Weeks.Contains(x)))
            throw new InvalidDataException("Đề xuất chứa tuần ngoài dữ liệu.");
        foreach (var constraint in proposal.Constraints)
        {
            if (!CommandTypes.All.Contains(constraint.Type) ||
                constraint.TeacherIds.Any(id => !data.Teachers.Any(t => t.Id == id)) ||
                constraint.Days.Any(day => day is < 2 or > 7) ||
                constraint.Periods.Any(period => period is < 1 or > 5) ||
                constraint.Sessions.Any(session => session is not ("AM" or "PM")) ||
                constraint.Strength is not ("hard" or "soft" or "unspecified"))
                throw new InvalidDataException("Đề xuất chứa giá trị hoặc mã ngoài allowlist.");
        }
    }
}
