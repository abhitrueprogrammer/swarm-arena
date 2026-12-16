using Arena.Contracts;

namespace Arena.Core.Tests;

public class EntityTests
{
    [Fact]
    public void Constructor_InitializesDefaultValues()
    {
        var entity = new Entity(id: 1, x: 5, y: 10, playerId: 42);

        Assert.Equal(1, entity.Id);
        Assert.Equal(5, entity.Position.X);
        Assert.Equal(10, entity.Position.Y);
        Assert.Equal(42, entity.PlayerId);
        Assert.True(entity.IsAlive);
        Assert.Equal(100, entity.Health);
        Assert.Equal(10, entity.AttackPower);
        Assert.Equal(0, entity.Deaths);
        Assert.Equal(0, entity.Kills);
        Assert.Equal(-1, entity.DiedAtTick);
    }

    [Theory]
    [InlineData(-1, 0, 0, 0)]
    [InlineData(0, -1, 0, 0)]
    [InlineData(0, 0, -1, 0)]
    [InlineData(0, 0, 0, -1)]
    public void Constructor_ThrowsOnNegativeArguments(int id, int x, int y, int playerId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Entity(id, x, y, playerId));
    }

    [Fact]
    public void TakeDamage_ReducesHealth()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.TakeDamage(30);

        Assert.Equal(70, entity.Health);
    }

    [Fact]
    public void TakeDamage_ClampsAtZero()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.TakeDamage(150);

        Assert.Equal(0, entity.Health);
    }

    [Fact]
    public void TakeDamage_ThrowsOnNegativeDamage()
    {
        var entity = new Entity(1, 0, 0, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => entity.TakeDamage(-10));
    }

    [Fact]
    public void TakeDamage_IgnoredWhenDead()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.TakeDamage(100);
        entity.MarkDead(10);
        Assert.Equal(0, entity.Health);

        // Attempt damage on dead entity
        entity.TakeDamage(20);
        Assert.Equal(0, entity.Health);
    }

    [Fact]
    public void MarkDead_SetsDeadAndIncrementsDeaths()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.MarkDead(25);

        Assert.False(entity.IsAlive);
        Assert.Equal(1, entity.Deaths);
        Assert.Equal(25, entity.DiedAtTick);
    }

    [Fact]
    public void MarkDead_IdempotentIfAlreadyDead()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.MarkDead(25);
        entity.MarkDead(30);

        // Deaths counter and DiedAtTick should not change on second call
        Assert.Equal(1, entity.Deaths);
        Assert.Equal(25, entity.DiedAtTick);
    }

    [Fact]
    public void CanRespawn_ReturnsFalseIfAlive()
    {
        var entity = new Entity(1, 0, 0, 1);
        Assert.False(entity.CanRespawn(currentTick: 100, respawnDelay: 60));
    }

    [Fact]
    public void CanRespawn_ReturnsFalseWhenDelayNotMet()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.MarkDead(10);

        Assert.False(entity.CanRespawn(currentTick: 69, respawnDelay: 60));
    }

    [Fact]
    public void CanRespawn_ReturnsTrueWhenDelayReachedOrExceeded()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.MarkDead(10);

        Assert.True(entity.CanRespawn(currentTick: 70, respawnDelay: 60));
        Assert.True(entity.CanRespawn(currentTick: 80, respawnDelay: 60));
    }

    [Fact]
    public void CanRespawn_ThrowsOnNegativeDelay()
    {
        var entity = new Entity(1, 0, 0, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => entity.CanRespawn(100, -1));
    }

    [Fact]
    public void Respawn_ThrowsIfAlive()
    {
        var entity = new Entity(1, 0, 0, 1);
        Assert.Throws<InvalidOperationException>(() => entity.Respawn());
    }

    [Fact]
    public void Respawn_RestoresHealthAndAlive_PreservesKillAndDeathStats()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.RecordKill();
        entity.TakeDamage(100);
        entity.MarkDead(10);

        entity.Respawn();

        Assert.True(entity.IsAlive);
        Assert.Equal(100, entity.Health);
        Assert.Equal(-1, entity.DiedAtTick);
        Assert.Equal(1, entity.Kills);
        Assert.Equal(1, entity.Deaths);
    }

    [Fact]
    public void RecordKill_IncrementsKills()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.RecordKill();
        entity.RecordKill();

        Assert.Equal(2, entity.Kills);
    }

    [Fact]
    public void RecordKill_ThrowsIfDead()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.MarkDead(5);

        Assert.Throws<InvalidOperationException>(() => entity.RecordKill());
    }

    [Fact]
    public void ResetEntityStats_ResetsAllAttributes()
    {
        var entity = new Entity(1, 0, 0, 1);
        entity.RecordKill();
        entity.TakeDamage(100);
        entity.MarkDead(15);

        entity.ResetEntityStats();

        Assert.True(entity.IsAlive);
        Assert.Equal(100, entity.Health);
        Assert.Equal(-1, entity.DiedAtTick);
        Assert.Equal(0, entity.Deaths);
        Assert.Equal(0, entity.Kills);
    }
}
