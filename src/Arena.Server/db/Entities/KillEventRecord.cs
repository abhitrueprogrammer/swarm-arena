public class KillEventRecord
{
    public int Id { get; set; }
    public int MatchId { get; set; }
    public int Tick { get; set; }
    public int KillerPlayerId { get; set; }
    public int VictimPlayerId { get; set; }
    public int KillerEntityId { get; set; }
    public int VictimEntityId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
