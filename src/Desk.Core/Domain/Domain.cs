namespace Desk;

public enum FlowType
{
    TradeSettlement,
    Subscription,
    Redemption,
    Dividend,
    Fee,
    Fx,
}

public sealed record Fund(
    string Id,
    string Code,
    string Name,
    string Currency,
    decimal OpeningCash,
    decimal Buffer,
    decimal IdleThreshold,
    bool PaysDividends);

public sealed record CashFlow(
    string Id,
    string FundId,
    FlowType Type,
    DateOnly ValueDate,
    DateOnly KnownFrom,
    decimal Amount,
    string Narrative);

public sealed class SyntheticBook
{
    public required int Seed { get; init; }
    public required string PipelineVersion { get; init; }
    public required DateOnly HistoryStart { get; init; }
    public required DateOnly HistoryEnd { get; init; }
    public required IReadOnlyList<Fund> Funds { get; init; }
    public required IReadOnlyList<DateOnly> BusinessDays { get; init; }
    public required IReadOnlyList<CashFlow> Flows { get; init; }
    public required int AsOfIndex { get; init; }
    public required string Fingerprint { get; init; }
    public required decimal NetCash { get; init; }

    public DateOnly AsOf => HistoryEnd;
}
