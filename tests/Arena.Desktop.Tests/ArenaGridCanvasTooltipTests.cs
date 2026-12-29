using Arena.Contracts;
using Arena.Desktop.Controls;

namespace Arena.Desktop.Tests;

public sealed class ArenaGridCanvasTooltipTests
{
    private static EntitySnapshot MakeEntity(
        int id = 7,
        int playerId = 2,
        int x = 3,
        int y = 4,
        int health = 80,
        int attackPower = 10,
        int kills = 3,
        int deaths = 1,
        ActiveBuff? buff = null) =>
        new(id, playerId, x, y, IsAlive: health > 0, Deaths: deaths, Kills: kills, Health: health, AttackPower: attackPower, Buff: buff);

    [Fact]
    public void BuildHoverTooltipText_NullSnapshotOrOutOfBounds_ReturnsNull()
    {
        var snapshot = new GridSnapshot(10, 10, []);

        Assert.Null(ArenaGridCanvas.BuildHoverTooltipText(null, 0, 0));
        Assert.Null(ArenaGridCanvas.BuildHoverTooltipText(snapshot, -1, 0));
        Assert.Null(ArenaGridCanvas.BuildHoverTooltipText(snapshot, 0, -1));
        Assert.Null(ArenaGridCanvas.BuildHoverTooltipText(snapshot, 10, 0));
        Assert.Null(ArenaGridCanvas.BuildHoverTooltipText(snapshot, 0, 10));
    }

    [Fact]
    public void BuildHoverTooltipText_EmptyTile_ReturnsNull()
    {
        var snapshot = new GridSnapshot(10, 10, []);

        Assert.Null(ArenaGridCanvas.BuildHoverTooltipText(snapshot, 2, 2));
    }

    [Fact]
    public void BuildHoverTooltipText_EmptyTileWithArmedPickup_ShowsTypeAndTtl()
    {
        var snapshot = new GridSnapshot(10, 10, [])
        {
            PowerUps = [new PowerUpSnapshot(1, PowerUpType.RepairKit, 5, 6, TicksRemaining: 150, ArmingTicksRemaining: 0)]
        };

        var text = ArenaGridCanvas.BuildHoverTooltipText(snapshot, 5, 6);

        Assert.Equal("RepairKit\nTTL: 7.5s", text);
    }

    [Fact]
    public void BuildHoverTooltipText_EmptyTileWithArmingShockwave_ShowsTypeAndArmingRemaining()
    {
        var snapshot = new GridSnapshot(10, 10, [])
        {
            PowerUps = [new PowerUpSnapshot(2, PowerUpType.ShockwaveCore, 5, 6, TicksRemaining: 200, ArmingTicksRemaining: 30)]
        };

        var text = ArenaGridCanvas.BuildHoverTooltipText(snapshot, 5, 6);

        Assert.Equal("ShockwaveCore\nArming: 1.5s", text);
    }

    [Fact]
    public void BuildHoverTooltipText_EntityWithoutBuff_ShowsEntityStatsOnly()
    {
        var snapshot = new GridSnapshot(10, 10, [MakeEntity()]);

        var text = ArenaGridCanvas.BuildHoverTooltipText(snapshot, 3, 4);

        Assert.Equal("#7  Player 2\nHP 80  ATK 10\nK/D 3/1", text);
    }

    [Fact]
    public void BuildHoverTooltipText_EntityWithBuff_IncludesBuffRemaining()
    {
        var entity = MakeEntity(buff: new ActiveBuff(PowerUpType.ReflectShield, TicksRemaining: 70));
        var snapshot = new GridSnapshot(10, 10, [entity]);

        var text = ArenaGridCanvas.BuildHoverTooltipText(snapshot, 3, 4);

        Assert.Equal("#7  Player 2\nHP 80  ATK 10\nK/D 3/1\nBuff: ReflectShield (3.5s)", text);
    }

    [Fact]
    public void BuildHoverTooltipText_EntityAndArmingShockwaveShareTile_ShowsCombinedInfo()
    {
        var entity = MakeEntity(buff: new ActiveBuff(PowerUpType.WhirlwindBlade, TicksRemaining: 50));
        var shockwave = new PowerUpSnapshot(9, PowerUpType.ShockwaveCore, 3, 4, TicksRemaining: 200, ArmingTicksRemaining: 20);
        var snapshot = new GridSnapshot(10, 10, [entity])
        {
            PowerUps = [shockwave]
        };

        var text = ArenaGridCanvas.BuildHoverTooltipText(snapshot, 3, 4);

        Assert.Equal("#7  Player 2\nHP 80  ATK 10\nK/D 3/1\nBuff: WhirlwindBlade (2.5s)\nShockwaveCore\nArming: 1.0s", text);
    }

    [Fact]
    public void BuildHoverTooltipText_EntityAndArmedShockwaveShareTile_OmitsShockwaveInfo()
    {
        var entity = MakeEntity(health: 0);
        var shockwave = new PowerUpSnapshot(9, PowerUpType.ShockwaveCore, 3, 4, TicksRemaining: 120, ArmingTicksRemaining: 0);
        var snapshot = new GridSnapshot(10, 10, [entity])
        {
            PowerUps = [shockwave]
        };

        var text = ArenaGridCanvas.BuildHoverTooltipText(snapshot, 3, 4);

        Assert.Equal("#7  Player 2\nHP 0  ATK 10\nK/D 3/1", text);
    }

    [Fact]
    public void BuildHoverTooltipText_ClampsNegativeTicksToZero()
    {
        var entity = MakeEntity(buff: new ActiveBuff(PowerUpType.PiercingLance, TicksRemaining: -5));
        var snapshot = new GridSnapshot(10, 10, [entity]);

        var text = ArenaGridCanvas.BuildHoverTooltipText(snapshot, 3, 4);

        Assert.Equal("#7  Player 2\nHP 80  ATK 10\nK/D 3/1\nBuff: PiercingLance (0.0s)", text);
    }
}
