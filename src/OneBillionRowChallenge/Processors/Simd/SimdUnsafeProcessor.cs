using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using OneBillionRowChallenge.Data;

namespace OneBillionRowChallenge.Processors.Simd;

internal static class SimdUnsafeProcessor
{
    public static Dictionary<string, StationStats> Process(string path)
    {
        return SimdProcessingCore.Process(path, FindByteNeonUnsafe);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int FindByteNeonUnsafe(ReadOnlySpan<byte> data, byte target)
    {
        var vectorEnd = 0;

        // Vector128<byte>.Count is 16 lanes (16 bytes).
        var vectorWidth = Vector128<byte>.Count;

        if (AdvSimd.Arm64.IsSupported && data.Length >= vectorWidth)
        {
            var needle = Vector128.Create(target);
            ref var start = ref MemoryMarshal.GetReference(data);

            for (var index = 0; index <= data.Length - vectorWidth; index += vectorWidth)
            {
                // LoadUnsafe reads a Vector128 directly from span memory without bounds checks.
                var chunk = Vector128.LoadUnsafe(ref Unsafe.Add(ref start, index));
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
