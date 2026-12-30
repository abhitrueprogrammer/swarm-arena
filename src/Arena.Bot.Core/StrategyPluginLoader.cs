using System.Reflection;

namespace Arena.Bot.Core;

public static class StrategyPluginLoader
{
    private static readonly HashSet<string> SharedAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "Arena.Bot.Core",
        "Arena.Contracts"
    };

    public static IReadOnlyList<StrategyDefinition> LoadFromDirectory(
        string pluginDir,
        Action<string, Exception>? onError = null)
    {
        var results = new List<StrategyDefinition>();
        if (!Directory.Exists(pluginDir))
            return results;

        foreach (var dll in Directory.EnumerateFiles(pluginDir, "*.dll"))
        {
            if (SharedAssemblies.Contains(Path.GetFileNameWithoutExtension(dll)))
                continue;

            var fullPath = Path.GetFullPath(dll);
            try
            {
                var assembly = Assembly.LoadFrom(fullPath);

                var disallowed = assembly.GetReferencedAssemblies()
                    .Select(a => a.Name)
                    .Where(name => name is not null && !IsAllowedReference(name))
                    .ToList();

                if (disallowed.Count > 0)
                {
                    onError?.Invoke(
                        fullPath,
                        new NotSupportedException(
                            $"{Path.GetFileName(fullPath)} references unsupported assemblies: {string.Join(", ", disallowed)}. Only built in .NET assemblies and {string.Join(", ", SharedAssemblies)} are allowed."));
                    continue;
                }

                foreach (var type in assembly.GetExportedTypes())
                {
                    if (type.IsAbstract || type.IsInterface)
                        continue;
                    if (!typeof(IEntityStrategy).IsAssignableFrom(type))
                        continue;
                    if (type.GetConstructor(Type.EmptyTypes) is null)
                        continue;

                    results.Add(new StrategyDefinition(
                        Id: $"plugin:{type.FullName}",
                        DisplayName: type.Name,
                        Description: $"Plugin from {Path.GetFileName(dll)}",
                        Create: () => (IEntityStrategy)Activator.CreateInstance(type)!));
                }
            }
            catch (Exception ex)
            {
                onError?.Invoke(fullPath, ex);
            }
        }

        return results;
    }

    private static bool IsAllowedReference(string name) =>
        SharedAssemblies.Contains(name)
        || string.Equals(name, "netstandard", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("System.", StringComparison.OrdinalIgnoreCase);
}