using BenchmarkDotNet.Attributes;

namespace Bench;

public record DepositItem(long Id, long ReceivedCheckId, decimal Amount);
public record Deposit(long Id, ICollection<DepositItem> Items);
public record DepositItemDto
{
    public long Id { get; set; }
    public long ReceivedCheckId { get; set; }
    public decimal Amount { get; set; }
}
public class DepositDto
{
    public long Id { get; set; }
    public List<DepositItemDto> Items { get; set; } = new();
}

[Riok.Mapperly.Abstractions.Mapper]
public static partial class DepositMapperly
{
    public static partial DepositDto Map(Deposit source);
}

[MemoryDiagnoser]
public class DepositBenchmarks
{
    [Params(1, 10, 100)]
    public int Checks { get; set; }

    private Deposit source = null!;

    [GlobalSetup]
    public void Setup()
    {
        source = new Deposit(42, Enumerable.Range(1, Checks)
            .Select(i => new DepositItem(i, i + 100, i * 1.23m)).ToList());
        var expected = Manual();
        foreach (var dto in new[] { Previous(), Holos(), Mapperly() })
            if (dto.Id != expected.Id || !dto.Items.SequenceEqual(expected.Items))
                throw new InvalidOperationException("Deposit mapping mismatch");
    }

    [Benchmark(Baseline = true)]
    public DepositDto Previous() => new()
    {
        Id = source.Id,
        Items = source.Items is null ? new() : source.Items.Select(x => DepositItemMap.Map(x)).ToList()
    };

    [Benchmark] public DepositDto Holos() => DepositMap.Map(source);
    [Benchmark] public DepositDto Mapperly() => DepositMapperly.Map(source);

    [Benchmark]
    public DepositDto Manual()
    {
        var items = new List<DepositItemDto>(source.Items.Count);
        foreach (var x in source.Items)
            items.Add(new() { Id = x.Id, ReceivedCheckId = x.ReceivedCheckId, Amount = x.Amount });
        return new() { Id = source.Id, Items = items };
    }
}
