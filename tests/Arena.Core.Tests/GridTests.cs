using Arena.Contracts;

namespace Arena.Core.Tests;

public class GridTests
{
    [Fact]
    public void Constructor_InitializesDimensionsAndAllCellsFree()
    {
        var grid = new Grid(10, 15);

        Assert.Equal(10, grid.Width);
        Assert.Equal(15, grid.Height);
        Assert.Equal(150, grid.FreeCount);
    }

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(9, 14, true)]
    [InlineData(5, 5, true)]
    [InlineData(-1, 0, false)]
    [InlineData(0, -1, false)]
    [InlineData(10, 0, false)]
    [InlineData(0, 15, false)]
    public void InBounds_ValidatesCorrectly(int x, int y, bool expected)
    {
        var grid = new Grid(10, 15);
        Assert.Equal(expected, grid.InBounds(x, y));
    }

    [Fact]
    public void TryPlace_PlacesEntityAndDecrementsFreeCount()
    {
        var grid = new Grid(10, 10);
        var entity = new Entity(1, 0, 0, 100);

        bool success = grid.TryPlace(3, 4, entity);

        Assert.True(success);
        Assert.Equal(3, entity.Position.X);
        Assert.Equal(4, entity.Position.Y);
        Assert.Equal(99, grid.FreeCount);
        Assert.False(grid.IsFree(3, 4));
        Assert.Same(entity, grid.GetEntityAt(3, 4));
        Assert.True(grid.Contains(entity));
    }

    [Fact]
    public void TryPlace_FailsIfCellAlreadyOccupied()
    {
        var grid = new Grid(10, 10);
        var entity1 = new Entity(1, 0, 0, 100);
        var entity2 = new Entity(2, 0, 0, 200);

        Assert.True(grid.TryPlace(3, 4, entity1));
        bool success = grid.TryPlace(3, 4, entity2);

        Assert.False(success);
        Assert.Equal(99, grid.FreeCount);
        Assert.Same(entity1, grid.GetEntityAt(3, 4));
    }

    [Fact]
    public void TryPlace_FailsIfOutOfBounds()
    {
        var grid = new Grid(10, 10);
        var entity = new Entity(1, 0, 0, 100);

        Assert.False(grid.TryPlace(-1, 5, entity));
        Assert.False(grid.TryPlace(5, 10, entity));
        Assert.Equal(100, grid.FreeCount);
    }

    [Fact]
    public void Remove_FreesCellAndIncrementsFreeCount()
    {
        var grid = new Grid(10, 10);
        var entity = new Entity(1, 0, 0, 100);

        grid.TryPlace(3, 4, entity);
        grid.Remove(entity);

        Assert.Equal(100, grid.FreeCount);
        Assert.True(grid.IsFree(3, 4));
        Assert.Null(grid.GetEntityAt(3, 4));
        Assert.False(grid.Contains(entity));
    }

    [Fact]
    public void Remove_ThrowsIfEntityNotInCell()
    {
        var grid = new Grid(10, 10);
        var entity = new Entity(1, 2, 2, 100);

        Assert.Throws<InvalidOperationException>(() => grid.Remove(entity));
    }

    [Fact]
    public void TryMove_MovesEntityToEmptyCell()
    {
        var grid = new Grid(10, 10);
        var entity = new Entity(1, 0, 0, 100);
        grid.TryPlace(2, 2, entity);

        bool success = grid.TryMove(3, 2, entity);

        Assert.True(success);
        Assert.Equal(3, entity.Position.X);
        Assert.Equal(2, entity.Position.Y);
        Assert.True(grid.IsFree(2, 2));
        Assert.False(grid.IsFree(3, 2));
        Assert.Same(entity, grid.GetEntityAt(3, 2));
    }

    [Fact]
    public void TryMove_FailsIfDestinationOccupied()
    {
        var grid = new Grid(10, 10);
        var e1 = new Entity(1, 0, 0, 100);
        var e2 = new Entity(2, 0, 0, 200);
        grid.TryPlace(2, 2, e1);
        grid.TryPlace(3, 2, e2);

        bool success = grid.TryMove(3, 2, e1);

        Assert.False(success);
        Assert.Equal(2, e1.Position.X);
        Assert.Equal(2, e1.Position.Y);
        Assert.Same(e1, grid.GetEntityAt(2, 2));
        Assert.Same(e2, grid.GetEntityAt(3, 2));
    }

    [Fact]
    public void TryMove_WithDirection_MovesEntity()
    {
        var grid = new Grid(10, 10);
        var entity = new Entity(1, 0, 0, 100);
        grid.TryPlace(5, 5, entity);

        Assert.True(grid.TryMove(entity, Direction.Right));
        Assert.Equal(6, entity.Position.X);
        Assert.Equal(5, entity.Position.Y);

        Assert.True(grid.TryMove(entity, Direction.Up));
        Assert.Equal(6, entity.Position.X);
        Assert.Equal(4, entity.Position.Y);

        Assert.True(grid.TryMove(entity, Direction.Left));
        Assert.Equal(5, entity.Position.X);
        Assert.Equal(4, entity.Position.Y);

        Assert.True(grid.TryMove(entity, Direction.Down));
        Assert.Equal(5, entity.Position.X);
        Assert.Equal(5, entity.Position.Y);
    }

    [Fact]
    public void TryGetRandomFreeCell_ReturnsFalseWhenFull()
    {
        var grid = new Grid(2, 2);
        var rng = new Random(42);

        for (int i = 0; i < 4; i++)
        {
            var e = new Entity(i, 0, 0, i);
            Assert.True(grid.TryGetRandomFreeCell(rng, out int x, out int y));
            Assert.True(grid.TryPlace(x, y, e));
        }

        Assert.Equal(0, grid.FreeCount);
        bool found = grid.TryGetRandomFreeCell(rng, out int failedX, out int failedY);
        Assert.False(found);
        Assert.Equal(-1, failedX);
        Assert.Equal(-1, failedY);
    }

    [Fact]
    public void Reset_RestoresAllFreeCells()
    {
        var grid = new Grid(3, 3);
        var e1 = new Entity(1, 0, 0, 10);
        var e2 = new Entity(2, 0, 0, 20);
        grid.TryPlace(0, 0, e1);
        grid.TryPlace(1, 1, e2);
        Assert.Equal(7, grid.FreeCount);

        grid.Reset();

        Assert.Equal(9, grid.FreeCount);
        Assert.True(grid.IsFree(0, 0));
        Assert.True(grid.IsFree(1, 1));
        Assert.Null(grid.GetEntityAt(0, 0));
        Assert.Null(grid.GetEntityAt(1, 1));

        // Random placement should succeed across all 9 cells
        var rng = new Random(123);
        for (int i = 0; i < 9; i++)
        {
            var e = new Entity(i, 0, 0, i);
            Assert.True(grid.TryGetRandomFreeCell(rng, out int x, out int y));
            Assert.True(grid.TryPlace(x, y, e));
        }
        Assert.Equal(0, grid.FreeCount);
    }

    [Fact]
    public void CreateSnapshot_CapturesEntitiesAccurately()
    {
        var grid = new Grid(10, 10);
        var e1 = new Entity(1, 0, 0, 10);
        var e2 = new Entity(2, 0, 0, 20);
        grid.TryPlace(1, 2, e1);
        grid.TryPlace(3, 4, e2);

        var snapshot = grid.CreateSnapshot();

        Assert.Equal(10, snapshot.Width);
        Assert.Equal(10, snapshot.Height);
        Assert.Equal(2, snapshot.Entities.Count);

        var snap1 = snapshot.GetEntityAt(1, 2);
        Assert.NotNull(snap1);
        Assert.Equal(1, snap1.Id);
        Assert.Equal(10, snap1.PlayerId);

        var snap2 = snapshot.GetEntityAt(3, 4);
        Assert.NotNull(snap2);
        Assert.Equal(2, snap2.Id);

        Assert.Null(snapshot.GetEntityAt(0, 0));
        Assert.Null(snapshot.GetEntityAt(-1, -1)); // Out of bounds returns null
        Assert.Null(snapshot.GetEntityAt(10, 10));
    }
}
