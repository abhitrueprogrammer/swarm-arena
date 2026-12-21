using Arena.Desktop.Models;
using Arena.Desktop.Services;

namespace Arena.Desktop.Tests;

public sealed class StrategyRegistryTests
{
    [Fact]
    public void CreateInstance_CalledTwice_ReturnsDistinctInstances()
    {
        var registry = new StrategyRegistry(
        [
            new StrategyDescriptor("hunter", "Hunter", "BuiltIn", () => new HunterStrategy())
        ]);

        var first = registry.CreateInstance("hunter");
        var second = registry.CreateInstance("hunter");

        Assert.NotSame(first, second);
    }
}
