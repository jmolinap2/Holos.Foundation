using System.Linq;
using Microsoft.CodeAnalysis;

[Generator]
public sealed class Generator : IIncrementalGenerator
{
    // Prototype limited to the benchmark's flat create maps.
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var maps = context.AdditionalTextsProvider
            .Where(file => file.Path.EndsWith(".holosmap"))
            .Select((file, ct) => file.GetText(ct)!.ToString());
        context.RegisterSourceOutput(maps, (output, text) =>
        {
            var lines = text.Split('\n', System.StringSplitOptions.RemoveEmptyEntries |
                System.StringSplitOptions.TrimEntries);
            var header = lines[0].Split(' ');
            var members = string.Join(", ", lines.Skip(1).Select(m => $"{m} = source.{m}"));
            output.AddSource(header[0] + ".g.cs", $$"""
                namespace {{header[0].Split('.')[0]}};
                public static class {{header[0].Split('.')[1]}}
                {
                    public static {{header[3]}} Map({{header[1]}} source) => new() { {{members}} };
                }
                """);
        });
    }
}
