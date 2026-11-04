
public class DebugCommandRequest
{
    public string Type { get; set; } = string.Empty;
    public int? PlayerId { get; set; }
    public int? EntityId { get; set; }
    public Direction? Direction { get; set; }
}