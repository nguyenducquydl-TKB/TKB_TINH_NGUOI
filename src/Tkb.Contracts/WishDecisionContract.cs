namespace Tkb.Data;

public static class WishDecisionContract
{
    public const string Version = "tkb.wish-decision.v1";

    public static readonly string[] Statuses =
    ["READY", "NEEDS_CLARIFICATION", "PROPOSAL_REVIEW", "REJECTED", "FALLBACK_MANUAL"];

    public static string Hash(WishDecision decision) => DataJson.Hash(DataJson.Write(decision with { JsonHash = "" }));

    public static bool IsStatus(string value) => Statuses.Contains(value, StringComparer.Ordinal);

    public static string StatusFor(string engine, CommandQuestion[] questions) =>
        questions.Length > 0
            ? engine == "AI_PROPOSAL" ? "PROPOSAL_REVIEW" : "NEEDS_CLARIFICATION"
            : engine is "LOCAL" or "MANUAL" or "FALLBACK_MANUAL" ? "READY" : "PROPOSAL_REVIEW";
}

public sealed record WishDecisionProposal(
    string ContractVersion,
    string Status,
    CommandScope Scope,
    CommandConstraint[] Constraints,
    CommandQuestion[] Questions,
    string ProposalHash);

public sealed record WishDecision(
    string ContractVersion,
    string Status,
    string Engine,
    string SourceTextHash,
    Guid TenantId,
    DatasetVersion DatasetVersion,
    string PolicyHash,
    string SchoolYearId,
    long CalendarVersion,
    CommandScope Scope,
    CommandConstraint[] Constraints,
    CommandQuestion[] Questions,
    WishSuggestion[] Suggestions,
    WishDecisionProposal? Proposal,
    string JsonHash)
{
    public bool NeedsClarification => Questions.Length > 0 || Status != "READY";
    public bool CanConfirm => Status == "READY" && Questions.Length == 0 && Proposal == null;
}
