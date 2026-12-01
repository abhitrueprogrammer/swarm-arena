public class MatchRecord
{
    public int Id { get; set; }
    public Guid ServerRunId { get; set; }
    public int ArenaMatchId { get; set; }
    public int Seed { get; set; }
    public int? WinnerPlayerId { get; set; }
    public MatchStatus Status { get; set; } = MatchStatus.InProgress;
    public int? EndTick { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
}
