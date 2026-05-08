using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using OneBillionRowChallenge.Data;

namespace OneBillionRowChallenge.Processors.Simd;

internal static class SimdProcessor
{
    public static Dictionary<string, StationStats> Process(string path)
    {
        return SimdProcessingCore.Process(path, FindByteNeon);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FindByteNeon(ReadOnlySpan<byte> data, byte target)
    {
        var vectorEnd = 0;
        var vectorWidth = Vector128<byte>.Count;

        // Apple Silicon uses ARM64 NEON (AdvSimd), fixed 128-bit vectors.
        if (AdvSimd.Arm64.IsSupported && data.Length >= vectorWidth)
        {
            var needle = Vector128.Create(target);

            for (var index = 0; index <= data.Length - vectorWidth; index += vectorWidth)
            {
                var chunk = Vector128.Create(data[index + 0],
                                             data[index + 1],
                                             data[index + 2],
                                             data[index + 3],
                                             data[index + 4],
                                             data[index + 5],
                                             data[index + 6],
                                             data[index + 7],
                                             data[index + 8],
                                             data[index + 9],
                                             data[index + 10],
                                             data[index + 11],
                                             data[index + 12],
                                             data[index + 13],
                                             data[index + 14],
                                             data[index + 15]);

                var equality = AdvSimd.CompareEqual(chunk, needle);
                uint mask = equality.ExtractMostSignificantBits();

                if (mask != 0)
                {
                    return index + BitOperations.TrailingZeroCount(mask);
                }

                vectorEnd = index + vectorWidth;
            }
        }

        for (var index = vectorEnd; index < data.Length; index++)
        {
            if (data[index] == target)
            {
                return index;
            }
        }

        return -1;
    }
}
