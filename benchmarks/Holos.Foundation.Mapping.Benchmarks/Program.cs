using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Riok.Mapperly.Abstractions;
#if HOLOS_REGISTRY
using HolosCoreOps.ObjectMapping;
#endif

namespace Bench;

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public bool Active { get; set; }
}

public class ProductDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public bool Active { get; set; }
}

[Riok.Mapperly.Abstractions.Mapper]
public static partial class Generated
{
    public static partial ProductDto Convert(Product product);
    public static partial List<ProductDto> MapList(List<Product> products);
    public static partial ProductDto[] Map(Product[] products);
    public static partial void MapInto(Product product, ProductDto dto);
}

[MemoryDiagnoser, ShortRunJob]
public class MappingBenchmarks
{
    public static void Main(string[] args) =>
        BenchmarkSwitcher.FromAssembly(typeof(MappingBenchmarks).Assembly).Run(args.Length == 0 ? ["--filter", "*"] : args);

    private readonly Product[] items = Enumerable.Range(0, 1000)
        .Select(i => new Product { Id = i, Name = $"Product {i}", Price = i * 1.21m, Active = i % 2 == 0 }).ToArray();
    private readonly ProductDto[] buffer = Enumerable.Range(0, 1000).Select(_ => new ProductDto()).ToArray();

    [Benchmark] public ProductDto[] HolosNew() => ProductMap.MapMany(items);
    [Benchmark] public ProductDto[] MapperlyNew() => Generated.Map(items);

    [Benchmark] public void HolosReuse() => ProductMap.MapManyInto(items, buffer);
    [Benchmark] public void MapperlyReuse()
    {
        for (int i = 0; i < items.Length; i++) Generated.MapInto(items[i], buffer[i]);
    }
}

public static partial class ProductMap
{
    // Reference implementation before caching the reusable span.
    internal static void PreviousFilter(List<Product> sources, List<ProductDto> destinations,
        Func<Product, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(destinations);
        ArgumentNullException.ThrowIfNull(predicate);
        if (ReferenceEquals(sources, destinations)) throw new ArgumentException(nameof(destinations));
        int written = 0;
        foreach (var item in sources)
        {
            if (!predicate(item)) continue;
            if (written < destinations.Count)
                MapSlot(item, ref System.Runtime.InteropServices.CollectionsMarshal.AsSpan(destinations)[written]);
            else
                destinations.Add(item is null ? null! : Map(item));
            written++;
        }
        if (written < destinations.Count)
            destinations.RemoveRange(written, destinations.Count - written);
    }
}

[MemoryDiagnoser, ShortRunJob]
public class FilterBenchmarks
{
    private readonly List<Product> items = Enumerable.Range(0, 1000)
        .Select(i => new Product { Id = i, Active = i % 2 == 0 }).ToList();
    private readonly List<ProductDto> buffer = new();

    [Benchmark(Baseline = true)]
    public void Materialized() => ProductMap.MapListInto(items.Where(static p => p.Active).ToList(), buffer);

    [Benchmark]
    public void SinglePass() => ProductMap.MapWhereInto(items, buffer, static p => p.Active);

    [Benchmark]
    public void Previous() => ProductMap.PreviousFilter(items, buffer, static p => p.Active);
}

[MemoryDiagnoser, ShortRunJob]
public class ListBenchmarks
{
    private readonly List<Product> items = Enumerable.Range(0, 1000)
        .Select(i => new Product { Id = i, Name = $"Product {i}", Price = i * 1.21m, Active = i % 2 == 0 }).ToList();

    [Benchmark] public List<ProductDto> HolosList() => ProductMap.MapList(items);
    private readonly List<ProductDto> buffer = Enumerable.Range(0, 1000).Select(_ => new ProductDto()).ToList();

    [Benchmark] public void HolosListReuse() => ProductMap.MapListInto(items, buffer);
    [Benchmark] public void MapperlyFixedListReuse()
    {
        var input = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(items);
        var output = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(buffer);
        for (int i = 0; i < input.Length; i++)
            Generated.MapInto(input[i], output[i]);
    }

    [Benchmark] public void MapperlyListReuse()
    {
        var input = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(items);
        buffer.EnsureCapacity(input.Length);
        var output = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(buffer);
        int common = Math.Min(input.Length, output.Length);
        for (int i = 0; i < common; i++)
        {
            var item = input[i];
            ref var slot = ref output[i];
            if (item is null) slot = null!;
            else if (slot is null) slot = Generated.Convert(item);
            else Generated.MapInto(item, slot);
        }
        for (int i = common; i < input.Length; i++)
            buffer.Add(input[i] is null ? null! : Generated.Convert(input[i]));
        if (buffer.Count > input.Length)
            buffer.RemoveRange(input.Length, buffer.Count - input.Length);
    }

    [GlobalSetup]
    public void Validate()
    {
        var expected = ManualList();
        void Check(List<ProductDto> result)
        {
            if (result.Count != items.Count || result.Where((p, i) =>
                (p.Id, p.Name, p.Price, p.Active) !=
                (expected[i].Id, expected[i].Name, expected[i].Price, expected[i].Active)).Any())
                throw new InvalidOperationException("Mapping mismatch");
        }
        Check(HolosList());
        Check(MapperlyList());
        HolosListReuse();
        Check(buffer);
        buffer.Reverse();
        MapperlyListReuse();
        Check(buffer);
        buffer.Reverse();
        MapperlyFixedListReuse();
        Check(buffer);
#if HOLOS_REGISTRY
        Check((List<ProductDto>)HolosRegistry());
        Check((List<ProductDto>)MapperlyRegistry());
        Check((List<ProductDto>)MapperlyByItemRegistry());
#endif
    }
    [Benchmark(Baseline = true)] public List<ProductDto> MapperlyList() => Generated.MapList(items);
    [Benchmark] public List<ProductDto> ManualList()
    {
        var result = new List<ProductDto>(items.Count);
        foreach (var p in items)
            result.Add(new ProductDto { Id = p.Id, Name = p.Name, Price = p.Price, Active = p.Active });
        return result;
    }

#if HOLOS_REGISTRY
    private readonly MapperlyMappingRegistry holos = new([typeof(ProductMapRegistryAdapter)], Activator.CreateInstance!);
    private readonly MapperlyMappingRegistry mapperly = new([typeof(Generated)], Activator.CreateInstance!);
    private readonly MapperlyMappingRegistry byItem = new([typeof(ElementMapper)], Activator.CreateInstance!);
    public static class ElementMapper
    {
        public static ProductDto Convert(Product product) => Generated.Convert(product);
    }
    [Benchmark] public object HolosRegistry() => holos.Map(items, typeof(List<ProductDto>));
    [Benchmark] public object MapperlyRegistry() => mapperly.Map(items, typeof(List<ProductDto>));
    [Benchmark] public object MapperlyByItemRegistry() => byItem.Map(items, typeof(List<ProductDto>));
#endif
}
