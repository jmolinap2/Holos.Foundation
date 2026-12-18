using System.Diagnostics;

namespace Compare;

public record Product(int Id, string Name, decimal Price, bool Active);
public class ProductDto
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public decimal Price { get; set; }
    public bool Active { get; set; }
}

#if MAPPERLY
[Riok.Mapperly.Abstractions.Mapper]
public static partial class ProductMap
{
    public static partial ProductDto Map(Product source);
}
#endif

static class Program
{
    static void Main()
    {
        var rows = Enumerable.Range(0, 1000)
            .Select(i => new Product(i, $"Product {i}", i * 1.21m, i % 2 == 0)).ToArray();
        var result = new ProductDto[rows.Length];
        const int batches = 1000;
        for (int round = -5; round < 9; round++)
        {
            long start = Stopwatch.GetTimestamp();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int b = 0; b < batches; b++)
                for (int i = 0; i < rows.Length; i++)
                    result[i] = ProductMap.Map(rows[i]);
            bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
            double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds / batches;
            for (int i = 0; i < rows.Length; i++)
            {
                var p = rows[i];
                var dto = result[i];
                if (dto.Id != p.Id || dto.Name != p.Name || dto.Price != p.Price || dto.Active != p.Active)
                    throw new InvalidOperationException($"Mismatch at {i}");
            }
            if (round >= 0) Console.WriteLine(FormattableString.Invariant($"{us:F3},{bytes / batches}"));
        }
    }
}
