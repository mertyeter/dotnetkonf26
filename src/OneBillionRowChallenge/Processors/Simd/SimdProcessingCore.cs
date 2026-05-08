using System.Buffers;
using OneBillionRowChallenge.Data;
using OneBillionRowChallenge.Processors;

namespace OneBillionRowChallenge.Processors.Simd;

// Strategy method signature for finding one byte inside a span.
internal delegate int ByteFinder(ReadOnlySpan<byte> data, byte target);

internal static class SimdProcessingCore
{
    // 1 << 20 = 1 MB read buffer.
    private const int _bufferSize = 1 << 20;

    internal static Dictionary<string, StationStats> Process(string path, ByteFinder findByte)
    {
        // One chunk per CPU core is a practical default for parallel processing.
        var chunkCount = Environment.ProcessorCount;

        // Split file into chunk ranges that respect line boundaries.
        var ranges = SplitAtNewlines(path, chunkCount);

        // One result dictionary per chunk.
        var partialResults = new Dictionary<string, StationStats>[ranges.Count];

        // Parse chunks in parallel.
        Parallel.For(0, ranges.Count, index =>
        {
            var (start, length) = ranges[index];
            partialResults[index] = ProcessChunk(path, start, length, findByte);
        });

        return MergeResults(partialResults);
    }

    private static Dictionary<string, StationStats> MergeResults(Dictionary<string, StationStats>[] results)
    {
        // 512 is an initial capacity guess; helps reduce dictionary resizing.
        var merged = new Dictionary<string, StationStats>(512);

        // Merge each thread/chunk dictionary into one global dictionary.
        foreach (var partial in results)
        {
            foreach (var (stationName, stats) in partial)
            {
                if (merged.TryGetValue(stationName, out var existing))
                {
                    // Combine min/max/sum/count from chunk into global aggregate.
                    existing.Min = Math.Min(stats.Min, existing.Min);
                    existing.Max = Math.Max(stats.Max, existing.Max);
                    existing.Sum += stats.Sum;
                    existing.Count += stats.Count;
                    merged[stationName] = existing;
                }
                else
                {
                    merged[stationName] = stats;
                }
            }
        }

        return merged;
    }

    private static List<(long start, long length)> SplitAtNewlines(string path, int count)
    {
        using var stream = new FileStream(path,
                                          FileMode.Open,
                                          FileAccess.Read,
                                          FileShare.Read,
                                          _bufferSize);
                                          
        var fileLength = stream.Length;

        // Base size for each chunk before newline alignment.
        var chunkSize = Math.Max(1, fileLength / count);

        var ranges = new List<(long start, long length)>(count);
        long start = 0;

        for (var index = 0; index < count && start < fileLength; index++)
        {
            // Last chunk consumes the rest of the file.
            var isLastChunk = index == count - 1;

            // Other chunks move end forward to the next full line.
            var end = isLastChunk ? fileLength : AlignToNextLine(stream, start + chunkSize);

            // Safety guard in case alignment returns an unexpected value.
            if (end < start)
            {
                end = start;
            }

            ranges.Add((start, end - start));
            start = end;
        }

        return ranges;
    }

    private static long AlignToNextLine(FileStream stream, long position)
    {
        // If target is already past file end, clamp to end.
        if (position >= stream.Length)
        {
            return stream.Length;
        }

        stream.Position = position;

        // 4096 bytes (4 KB) is a common small scan buffer size.
        var buffer = ArrayPool<byte>.Shared.Rent(4096);

        try
        {
            var scanned = position;

            while (scanned < stream.Length)
            {
                var bytesRead = stream.Read(buffer, 0, buffer.Length);
                if (bytesRead == 0)
                {
                    break;
                }

                // Find first newline '\n' and return index after it.
                for (var i = 0; i < bytesRead; i++)
                {
                    if (buffer[i] == (byte)'\n')
                    {
                        return scanned + i + 1;
                    }
                }

                scanned += bytesRead;
            }

            return stream.Length;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static Dictionary<string, StationStats> ProcessChunk(string path,
                                                                 long start,
                                                                 long length,
                                                                 ByteFinder findByte)
    {
        // 256 is enough for expected station count per chunk; avoids frequent growth.
        var stations = new Dictionary<string, StationStats>(256);

        using var stream = new FileStream(path,
                                          FileMode.Open,
                                          FileAccess.Read,
                                          FileShare.Read,
                                          _bufferSize);
        stream.Position = start;

        // +256 gives extra room when a line crosses read boundaries.
        var buffer = ArrayPool<byte>.Shared.Rent(_bufferSize + 256);

        // Remaining bytes in this chunk.
        var remaining = length;

        // Leftover partial-line bytes between reads.
        var carry = 0;

        try
        {
            while (remaining > 0 || carry > 0)
            {
                // Read at most chunk remainder, never beyond this chunk.
                var readTarget = (int)Math.Min(_bufferSize, remaining);
                var bytesRead = readTarget > 0 ? stream.Read(buffer, carry, readTarget) : 0;

                if (bytesRead == 0 && carry == 0)
                {
                    break;
                }

                remaining -= bytesRead;
                var totalBytes = carry + bytesRead;

                // ReadOnlySpan gives zero-copy views for slicing/parsing.
                ReadOnlySpan<byte> data = buffer.AsSpan(0, totalBytes);

                // If remaining == 0, we allow parsing a trailing final line without '\n'.
                var processedBytes = ProcessBuffer(data,
                                                   stations,
                                                   remaining == 0,
                                                   findByte);

                carry = totalBytes - processedBytes;
                if (carry > 0)
                {
                    buffer.AsSpan(processedBytes, carry).CopyTo(buffer);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return stations;
    }

    private static int ProcessBuffer(ReadOnlySpan<byte> data,
                                     Dictionary<string, StationStats> stations,
                                     bool processTrailingLine,
                                     ByteFinder findByte)
    {
        // position tracks how much of this buffer we consumed.
        var position = 0;

        while (position < data.Length)
        {
            var lineStart = position;

            // Find ';' that splits station and temperature.
            var separatorOffset = findByte(data[lineStart..], (byte)';');
            if (separatorOffset < 0)
            {
                break; // no complete line left in the buffer
            }

            var temperatureStart = lineStart + separatorOffset + 1;

            // Find line end.
            var newlineOffset = findByte(data[temperatureStart..], (byte)'\n');

            if (newlineOffset < 0)
            {
                if (!processTrailingLine)
                {
                    break;
                }

                var trailingLength = data.Length - temperatureStart;

                AddMeasurement(stations,
                               stationNameBytes: data.Slice(lineStart, separatorOffset),
                               temperatureBytes: data.Slice(temperatureStart, trailingLength));

                // Entire remaining bytes were consumed as one trailing line.
                position = data.Length;
                break;
            }

            AddMeasurement(stations,
                           stationNameBytes: data.Slice(lineStart, separatorOffset),
                           temperatureBytes: data.Slice(temperatureStart, newlineOffset));

            // +1 skips newline byte.
            position = temperatureStart + newlineOffset + 1;
        }

        return position;
    }

    private static void AddMeasurement(Dictionary<string, StationStats> stations,
                                       ReadOnlySpan<byte> stationNameBytes,
                                       ReadOnlySpan<byte> temperatureBytes)
    {
        // Reuse shared parser that converts text like "12.3" to scaled int 123.
        var temperature = BufferedProcessor.ParseTemp(temperatureBytes);

        var stationName = System.Text.Encoding.UTF8.GetString(stationNameBytes);

        if (stations.TryGetValue(stationName, out var stats))
        {
            stats.Sum += temperature;
            stats.Count++;

            if (temperature < stats.Min)
            {
                stats.Min = temperature;
            }

            if (temperature > stats.Max)
            {
                stats.Max = temperature;
            }

            stations[stationName] = stats;
        }
        else
        {
            stations[stationName] = new StationStats
            {
                Min = temperature,
                Max = temperature,
                Sum = temperature,
                Count = 1
            };
        }
    }
}
