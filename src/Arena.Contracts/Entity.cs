namespace Arena.Contracts;

public record Entity 
//TODO: isn't a RAW entity like this unsafe, without any functions to perform checks before putting in the data
{
    public int Id { get; }
    public int X { get; internal set; }
    public int Y { get; internal set; }

    public int PlayerId { get; }

    public bool IsAlive { get; set; } = true; // entity is killed only on the next tick, until then attackers can attack it (max of 3), should promote strats
    public int Deaths { get; set; } = 0;

    public int Kills { get; set; } = 0;

    public int Health { get; set; } = 100;

    public int AttackPower { get; set; } = 10;

    public int DiedAtTick { get; set; } = -1;

    public Entity(int id, int x, int y, int playerId)
    {
        Id = id;
        X = x;
        Y = y;
        PlayerId = playerId;
    }

}