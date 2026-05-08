using System.Buffers;
using System.Runtime.CompilerServices;
using OneBillionRowChallenge.Data;


namespace OneBillionRowChallenge.Processors;

internal static class BufferedProcessor
{
    // 1 << 20 = 1,048,576 bytes (1 MB). A larger buffer usually means fewer read calls.
    private const int _bufferSize = 1 << 20;

    public static Dictionary<string, StationStats> Process(string path)
    {
        var stations = new Dictionary<string, StationStats>(512);

        // Use the same 1 MB size as FileStream internal buffer for large sequential reads.
        using var stream = new FileStream(path,
                                          FileMode.Open,
                                          FileAccess.Read,
                                          FileShare.Read,
                                          _bufferSize);

        // Extra +256 leaves room for carried bytes when the last line in a chunk is incomplete.
        var buffer = ArrayPool<byte>.Shared.Rent(_bufferSize + 256);

        // carry stores bytes from a partial line that continues in next read.
        var carry = 0;

        try
        {
            while (true)
            {
                // Read after carry bytes so old partial line stays at buffer start.
                var bytesRead = stream.Read(buffer, carry, buffer.Length - carry);

                // Nothing new and nothing carried means parsing is complete.
                if (bytesRead == 0 && carry == 0)
                {
                    break;
                }

                var totalBytes = carry + bytesRead;

                // ReadOnlySpan lets us slice bytes without allocating new arrays.
                ReadOnlySpan<byte> data = buffer.AsSpan(0, totalBytes);

                var position = 0;
                while (true)
                {
                    var newlineOffset = data[position..].IndexOf((byte)'\n');
                    if (newlineOffset < 0)
                    {
                        break;
                    }

                    // Temperature is always 3–5 bytes (e.g. "1.2", "12.3", "-1.2", "-12.3").
                    // So ';' is always at line.Length - 4, -5, or -6.
                    // Checking 3 fixed positions is far cheaper than scanning forward through
                    // a variable-length station name (avg ~15 bytes).
                    var lineEnd = position + newlineOffset;
                    int separatorIndex;
                    if (data[lineEnd - 4] == (byte)';')       separatorIndex = lineEnd - 4;
                    else if (data[lineEnd - 5] == (byte)';')  separatorIndex = lineEnd - 5;
                    else if (data[lineEnd - 6] == (byte)';')  separatorIndex = lineEnd - 6;
                    else
                    {
                        position = lineEnd + 1;
                        continue;
                    }

                    var nameBytes    = data[position..separatorIndex];
                    var tempBytes    = data.Slice(separatorIndex + 1, lineEnd - separatorIndex - 1);
                    var temperature  = ParseTemp(tempBytes);
                    var stationName  = System.Text.Encoding.UTF8.GetString(nameBytes);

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

                    position = lineEnd + 1;
                }

                // Save unprocessed tail at the start of buffer for next read.
                carry = totalBytes - position;
                if (carry > 0)
                {
                    buffer.AsSpan(position, carry).CopyTo(buffer);
                }

                // End of stream reached after processing remaining carry.
                if (bytesRead == 0)
                {
                    break;
                }
            }
        }
        finally
        {
            // Always return pooled buffer, even on exceptions.
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return stations;
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int ParseTemp(ReadOnlySpan<byte> s)
    {
        // Temperature format is always one of four patterns:
        //   "d.d"   (len 3)  e.g.  1.2
        //   "dd.d"  (len 4)  e.g. 12.3
        //   "-d.d"  (len 4)  e.g. -1.2
        //   "-dd.d" (len 5)  e.g. -12.3
        // No loop needed — use direct index math based on sign and length.
        var neg = s[0] == (byte)'-';
        var i   = neg ? 1 : 0;

        // If the character two positions after the sign is '.', it's the single-digit form.
        int value = s[i + 1] == (byte)'.'
            ? (s[i] - '0') * 10 + (s[i + 2] - '0')
            : (s[i] - '0') * 100 + (s[i + 1] - '0') * 10 + (s[i + 3] - '0');

        return neg ? -value : value;
    }
}
