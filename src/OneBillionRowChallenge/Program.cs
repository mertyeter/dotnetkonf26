using System.Diagnostics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using OneBillionRowChallenge.Data;
using OneBillionRowChallenge.Processors;
using OneBillionRowChallenge.Processors.Simd;

namespace OneBillionRowChallenge;

internal static class Program
{
    private const int _rowCount = 1_000_000_000;

    private const string _sourceFileName = "measurements.txt";

    private static void Main(string[] args)
    {
        var options = ParseArguments(args);

        EnsureInputFile(options.FilePath, options.RowCount, options.Regenerate);

        PrintRunHeader(options.FilePath, options.RowCount);

        Benchmark(
            "Baseline  (File.ReadLines + range indexer + double.Parse)",
            () => BaselineProcessor.Process(options.FilePath));

        Benchmark(
            "Optimised (File.ReadLines + range indexer + direct int parse)",
            () => OptimisedProcessor.Process(options.FilePath));

        Benchmark(
            "Buffered  (buffered bytes + ReadOnlySpan parse + near-zero allocations)",
            () => BufferedProcessor.Process(options.FilePath));

        Benchmark(
            $"SIMD         (AdvSimd Vector128 scan + {Environment.ProcessorCount} parallel chunks)",
            () => SimdProcessor.Process(options.FilePath));

        Benchmark(
            $"SIMD Unsafe  (AdvSimd + LoadUnsafe + {Environment.ProcessorCount} parallel chunks)",
            () => SimdUnsafeProcessor.Process(options.FilePath));
    }

    private static Options ParseArguments(string[] args)
    {
        var filePath = _sourceFileName;
        var rowCount = _rowCount;
        var regenerate = false;

        foreach (var arg in args)
        {
            // --regenerate forces a fresh data file.
            if (arg == "--regenerate")
            {
                regenerate = true;
            }
            // If argument is an integer, treat it as row count.
            else if (int.TryParse(arg, out var count))
            {
                rowCount = count;
            }
            // Otherwise treat it as file path.
            else
            {
                filePath = arg;
            }
        }

        return new Options(filePath, rowCount, regenerate);
    }

    private static void EnsureInputFile(string filePath,
                                        int rowCount,
                                        bool regenerate)
    {
        if (File.Exists(filePath) && !regenerate)
        {
            return;
        }

        Console.Write($"Generating {rowCount:N0} rows -> {filePath} ... ");
        
        // Creates synthetic rows in format: Station;Temperature
        DataGenerator.Generate(filePath, rowCount);
        Console.WriteLine("done.");
    }

    private static void PrintRunHeader(string filePath, int rowCount)
    {
        var fileBytes = new FileInfo(filePath).Length;
        Console.WriteLine();

        // 1_048_576 = 1024 * 1024, converts bytes to MB.
        Console.WriteLine($"File : {filePath}  ({fileBytes / 1_048_576.0:F1} MB, {rowCount:N0} rows)");

        Console.WriteLine($"CPUs : {Environment.ProcessorCount}");
        PrintVectorCapabilities();

        // 64 creates a separator line of 64 characters.
        Console.WriteLine(new string('-', 64));
    }

    private static void PrintVectorCapabilities()
    {
        Console.WriteLine("Vector HW Acceleration:");
        Console.WriteLine($"  Vector64  : {Vector64.IsHardwareAccelerated}");
        Console.WriteLine($"  Vector128 : {Vector128.IsHardwareAccelerated}");
        Console.WriteLine($"  Vector256 : {Vector256.IsHardwareAccelerated}");
        Console.WriteLine($"  Vector512 : {Vector512.IsHardwareAccelerated}");
        Console.WriteLine($"  AdvSimd   : {AdvSimd.IsSupported}");
        Console.WriteLine($"  AdvSimd64 : {AdvSimd.Arm64.IsSupported}");
    }

    private static void Benchmark(string label, Func<Dictionary<string, StationStats>> run)
    {
        // Force a full GC before each run so timing comparisons are fairer.
        // Generation 2 is the oldest generation in .NET GC.
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);
        
        var stopwatch = Stopwatch.StartNew();
        var result = run();
        stopwatch.Stop();

        Console.WriteLine();
        Console.WriteLine(label);
        Console.WriteLine($"  Time : {stopwatch.Elapsed.TotalSeconds:F3} s   ({result.Count} stations)");
        foreach (var (name, stats) in result.OrderBy(e => e.Key))
        {
            // Min/Max are stored as temperature * 10 to avoid float math in hot paths.
            // Dividing by 10.0 converts back to human-readable decimal format.
            Console.WriteLine($"  {name,-32} min={stats.Min / 10.0,6:F1}  avg={stats.Avg,6:F1}  max={stats.Max / 10.0,6:F1}");
        }
    }

    private static void Benchmark(string label, Func<Dictionary<string, SimpleStationStats>> run)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true);

        var stopwatch = Stopwatch.StartNew();
        var result = run();
        stopwatch.Stop();

        Console.WriteLine();
        Console.WriteLine(label);
        Console.WriteLine($"  Time : {stopwatch.Elapsed.TotalSeconds:F3} s   ({result.Count} stations)");
        foreach (var (name, stats) in result.OrderBy(e => e.Key))
        {
            Console.WriteLine($"  {name,-32} min={stats.Min,6:F1}  avg={stats.Avg,6:F1}  max={stats.Max,6:F1}");
        }
    }

    private readonly record struct Options(string FilePath, int RowCount, bool Regenerate);
}
