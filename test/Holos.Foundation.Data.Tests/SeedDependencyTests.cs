using Holos.Foundation.Data.Seeding;
using Xunit;

namespace Holos.Foundation.Data.Tests;

public class SeedDependencyTests
{
    private sealed class Store : IVersionedSeedStore<int, List<string>>
    {
        public List<string> History { get; } = [];
        public Task ExecuteAtomicallyAsync(int scope, string seedId, Func<List<string>, CancellationToken, Task> apply,
            CancellationToken cancellationToken) =>
            History.Contains(seedId) ? Task.CompletedTask : apply(History, cancellationToken);
    }

    private static VersionedSeed<List<string>> Step(string id) =>
        new(id, (history, _) => { history.Add(id); return Task.CompletedTask; });

    [Fact]
    public async Task Shared_dependencies_run_once_and_invalid_graphs_never_reach_storage()
    {
        var store = new Store();
        var seeds = new[] { Step("user"), Step("roles"), Step("companies"), Step("tenant") };
        var plan = VersionedSeedRunner<int, List<string>>.WithDependencies(store, seeds,
            [("user", "roles"), ("user", "companies"), ("roles", "tenant"), ("companies", "tenant")]);
        await plan.RunAsync(1);
        await plan.RunAsync(1);
        Assert.Equal(["tenant", "roles", "companies", "user"], store.History);
        Assert.Throws<ArgumentException>(() => VersionedSeedRunner<int, List<string>>.WithDependencies(
            store, seeds, [("user", "roles"), ("roles", "user")]));
        Assert.Throws<ArgumentException>(() => VersionedSeedRunner<int, List<string>>.WithDependencies(
            store, seeds, [("user", "unknown")]));
    }
}
