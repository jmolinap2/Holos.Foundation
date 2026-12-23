using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Holos.Worker;

public static class BatchCounter
{
    [DllImport("libholos_worker.so", EntryPoint = "count_groups_v1", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    private static extern int CountGroups([In, Out] int[] buffer, int capacity, int count);

    private static volatile bool _available = OperatingSystem.IsLinux();

    // El orden de primera aparición resuelve los empates igual que GroupBy + OrderByDescending.
    public static List<TResult> Count<T, TKey, TResult>(List<T> rows, Func<T, bool> include,
        Func<T, TKey> key, int threshold, Func<TKey, int, TResult> project, out bool native)
    {
        native = false;
        if (_available && rows.Count is >= 128 and <= 65536)
        {
            int n = rows.Count;
            var buffer = ArrayPool<int>.Shared.Rent(5 * n);
            try
            {
                var comparer = EqualityComparer<TKey>.Default;
                for (int i = 0; i < n; i++)
                {
                    buffer[n + i] = include(rows[i]) ? 0 : -1;
                    if (buffer[n + i] == 0) buffer[i] = comparer.GetHashCode(key(rows[i])!);
                }
                if (CountGroups(buffer, buffer.Length, n) == 1)
                {
                    // Una coincidencia de hash nunca basta para fusionar dos cuentas.
                    // Ante una colisión se recalcula el lote completo en .NET.
                    var groups = new List<(int Index, int Count)>();
                    for (int i = 0; i < n; i++)
                    {
                        int first = buffer[n + i];
                        if (first < 0) continue;
                        if (first != i)
                        {
                            if (!comparer.Equals(key(rows[first]), key(rows[i]))) return Managed();
                            continue;
                        }
                        int count = buffer[2 * n + i];
                        if (count >= threshold) groups.Add((i, count));
                    }
                    groups.Sort(static (a, b) => a.Count == b.Count
                        ? a.Index.CompareTo(b.Index) : b.Count.CompareTo(a.Count));
                    var result = new List<TResult>(groups.Count);
                    foreach (var group in groups) result.Add(project(key(rows[group.Index]), group.Count));
                    native = true;
                    return result;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                _available = false;
            }
            finally { ArrayPool<int>.Shared.Return(buffer); }
        }
        return Managed();

        List<TResult> Managed() => rows.Where(include).GroupBy(key)
            .Where(g => g.Count() >= threshold).OrderByDescending(g => g.Count())
            .Select(g => project(g.Key, g.Count())).ToList();
    }
}
