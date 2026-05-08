# One Billion Row Challenge (.NET 10, Apple Silicon / NEON)

This is the demo I showed in my session titled **"Low-Level Optimization in .NET: A Deep Dive into Hardware Intrinsics"** on 7 May 2026 at Devnot Dotnet Konf 26.

This project is a .NET 10 implementation of a weather-style aggregation challenge:

- Input format: `StationName;Temperature`
- One line per measurement
- Output: per-station `min / avg / max`

The codebase includes multiple processor strategies so you can compare readability, safety, and raw throughput:

1. `BaselineProcessor` (baseline)
2. `OptimisedProcessor` (line-based parser with direct int parsing)
3. `BufferedProcessor` (single-threaded, low-allocation parser)
4. `SimdProcessor` (parallel + NEON intrinsics)
5. `SimdUnsafeProcessor` (parallel + NEON intrinsics + unsafe load path)

## Requirements

- .NET SDK 10.0+
- macOS on Apple Silicon for NEON paths (`AdvSimd.Arm64`)

`BaselineProcessor`, `OptimisedProcessor`, and `BufferedProcessor` are portable.
`SimdProcessor` and `SimdUnsafeProcessor` are ARM64/NEON oriented.

## Quick Start

From repository root:

```bash
dotnet run --project src/OneBillionRowChallenge/OneBillionRowChallenge.csproj
```

By default, the app uses:

- file: `measurements.txt`
- row count for generation: `1_000_000_000`

If the file does not exist, it is generated automatically.

## CLI Arguments

Arguments are parsed in this order:

- `--regenerate` forces new file generation
- an integer argument is interpreted as row count
- any other argument is interpreted as file path

Examples:

```bash
# Use defaults (1B rows, measurements.txt)
dotnet run --project src/OneBillionRowChallenge/OneBillionRowChallenge.csproj

# Generate 2M rows into default file
dotnet run --project src/OneBillionRowChallenge/OneBillionRowChallenge.csproj -- 2000000 --regenerate

# Use custom file path
dotnet run --project src/OneBillionRowChallenge/OneBillionRowChallenge.csproj -- data/custom.txt

# Custom path + row count + force regenerate
dotnet run --project src/OneBillionRowChallenge/OneBillionRowChallenge.csproj -- data/custom.txt 50000000 --regenerate
```

## Project Structure

```text
src/OneBillionRowChallenge/
	Data/
		DataGenerator.cs
		SimpleStationStats.cs
		StationStats.cs
	Processors/
		OptimisedProcessor.cs
		BaselineProcessor.cs
		BufferedProcessor.cs
		Simd/
			SimdProcessingCore.cs
			SimdProcessor.cs
			SimdUnsafeProcessor.cs
	Program.cs
```

## Processing Strategies

### 1) BaselineProcessor

`BaselineProcessor` is the baseline implementation:

- reads lines via `File.ReadLines`
- uses `string.IndexOf(';')`
- parses temperature with `double.Parse(..., InvariantCulture)`
- keeps stats as `double` values in `SimpleStationStats`

Pros:

- easy to understand
- very small code surface

Tradeoff:

- higher parsing overhead and more allocations than span/SIMD approaches

### 2) OptimisedProcessor

`OptimisedProcessor` keeps the same line-by-line shape as `BaselineProcessor`, but removes `double.Parse`:

- reads lines via `File.ReadLines`
- uses `string.IndexOf(';')`
- parses temperatures directly from characters such as `12.3` or `-1.2`
- stores temperatures as scaled integers in `StationStats`

Pros:

- still easy to follow
- noticeably faster than the `double.Parse` version

Tradeoff:

- still pays line-by-line and string-processing overhead

### 3) BufferedProcessor

`BufferedProcessor` reads buffered bytes and parses with `ReadOnlySpan<byte>`:

- uses pooled byte buffer (`ArrayPool<byte>`)
- carries incomplete line tail between reads
- avoids per-line string splitting
- uses a fixed-format temperature parser (`ParseTemp`) without loop-based decimal parsing

Important micro-optimisations in current implementation:

- newline is located first (`IndexOf('\n')`)
- separator (`;`) is checked from the end of line at fixed offsets because temperature width is bounded
- `ParseTemp` is marked with `[MethodImpl(MethodImplOptions.AggressiveInlining)]`, which hints to the JIT that this tiny hot-path method is a strong inlining candidate

This gives a low-allocation, single-threaded hot path.

### About `AggressiveInlining`

`MethodImplOptions.AggressiveInlining` is a JIT hint.

- It asks the runtime to inline a method body at the call site when sensible.
- Inlining can reduce call overhead and enable further optimisations such as constant propagation and branch simplification.
- It is most useful for very small methods called many times inside tight loops.

In this project, `BufferedProcessor.ParseTemp` is a good candidate because it is compact and is executed once per row in a hot parsing path.

Important: it is still a hint, not a guarantee. The JIT may ignore it if inlining would hurt overall code quality.

### 4) SimdProcessor

`SimdProcessor` uses:

- shared parallel chunking pipeline in `SimdProcessingCore`
- ARM64 NEON compare operations (`AdvSimd.CompareEqual`)
- vector mask extraction + first-match lookup via `TrailingZeroCount`

It accelerates delimiter search (`;` and `\n`) over byte spans while keeping logic in safe code.

### 5) SimdUnsafeProcessor

`SimdUnsafeProcessor` is similar to `SimdProcessor` but uses:

- `Vector128.LoadUnsafe`
- `Unsafe.Add`
- `MemoryMarshal.GetReference`

This removes extra bounds-check overhead in vector loads and is the explicit unsafe variant for maximum speed experiments.

## Processor Walkthrough (Plain English)

Think of these processors as different ways to read the same book.

The slowest way is: read one sentence at a time, split it into words, convert the number using a very smart general-purpose parser, then update your totals.

The fastest way is: grab big chunks of raw bytes, know exactly where to look, and let the CPU compare many bytes at once.

### 1) BaselineProcessor

This is the easiest one to understand.

Method:

- Read the file line by line with `File.ReadLines`.
- Find the semicolon.
- Take the station name as text.
- Take the temperature as text.
- Use `double.Parse` to convert temperature text into a number.
- Update stats stored as doubles in `SimpleStationStats`.

Why it is slower:

- `File.ReadLines` is convenient, but not the lowest-overhead way to read a huge file.
- `double.Parse` is a powerful, general parser. It handles many cases, culture rules, and edge cases. That flexibility costs CPU time.
- It still works with strings a lot, and strings are relatively expensive compared with raw bytes.

Summary:

- Best for readability.
- Good baseline.
- Not good for extreme performance.

### 2) OptimisedProcessor

This one keeps the simple line-by-line style, but removes the expensive numeric parser.

Method:

- Read the file line by line.
- Split at the semicolon.
- Parse the temperature manually by reading characters like `1`, `2`, and `3` from strings such as `12.3` or `-1.2`.
- Store temperatures as scaled integers using `StationStats`.
- Example: `12.3` becomes `123`.

Why it is faster than `BaselineProcessor`:

- It avoids `double.Parse`.
- Integer math is cheaper than floating-point parsing and general floating-point work.
- The input format is known in advance, so the parser can be very direct.

Why it is still not the fastest:

- It still reads line by line.
- It still works mostly in the string world rather than the raw byte world.

Summary:

- Same simple structure as the first one.
- Faster because it replaces a smart parser with a tiny specialized parser.

### 3) BufferedProcessor

This is where performance work starts getting serious.

Method:

- Open the file as a stream.
- Read large byte buffers instead of one line at a time.
- Use `ReadOnlySpan<byte>` to look at slices of the buffer without creating new arrays.
- Find line endings and separators directly in bytes.
- Parse temperature directly from bytes with `ParseTemp`.
- Convert station name bytes to string only when needed for the dictionary key.

Why it is much faster:

- Fewer allocations.
- Less work per line.
- No `double.Parse`.
- Reads the file in large chunks, which is better for throughput.
- `ReadOnlySpan` lets the code slice data without copying it.

Why `ReadOnlySpan` helps:

- It is basically a lightweight window over existing memory.
- It does not own memory.
- It does not allocate.
- It lets you say "look at bytes 100 to 120" without making a new object.

Summary:

- Reads raw bytes instead of high-level lines.
- Avoids a lot of hidden overhead.
- Usually a big jump in speed over the simple processors.

### 4) SimdProcessor

This one adds SIMD and parallel processing.

Method:

- Use the shared engine in `SimdProcessingCore`.
- Split the file into chunks based on CPU count.
- Process those chunks in parallel.
- Use ARM NEON vector instructions to search for bytes like semicolon and newline faster.

What SIMD means in simple terms:

- Normal code often checks one byte at a time.
- SIMD lets the CPU check many bytes in one instruction.
- On Apple Silicon, NEON works with 128-bit vectors, which means 16 bytes at once.

Why it is faster than `BufferedProcessor`:

- It keeps the byte-oriented parsing benefits.
- It adds parallelism, so multiple CPU cores work at the same time.
- It speeds up searching for separators and newlines.

Why it is more complex:

- More moving parts.
- Chunk splitting.
- Merging results from multiple threads.
- Hardware-specific intrinsics.

Summary:

- Same low-level style as `BufferedProcessor`, but now many cores and vector instructions help at once.

### 5) SimdUnsafeProcessor

This is the more aggressive version of the NEON approach.

Method:

- Same overall strategy as `SimdProcessor`.
- Uses `Vector128.LoadUnsafe` to load vector data from memory more directly.

Why it can be faster:

- Fewer checks around vector loading.
- Slightly tighter inner loop.
- Better chance for the JIT to generate very efficient machine code.

Why it is called unsafe:

- Not because it uses the `unsafe` keyword here, but because it uses lower-level operations that rely more on the programmer being correct.
- You get speed by giving the runtime less work to do.

Summary:

- Same idea as `SimdProcessor`.
- Slightly more aggressive and lower-level.
- Often one of the fastest versions if everything lines up well.

## Expected Performance Order

Here is the usual performance story from simplest to fastest:

1. `BaselineProcessor`
2. `OptimisedProcessor`
3. `BufferedProcessor`
4. `SimdProcessor`
5. `SimdUnsafeProcessor`

That order is not guaranteed, but it is the expected trend.

Why each step gets faster:

1. From `BaselineProcessor` to `OptimisedProcessor`: the big win is removing `double.Parse`. The code now uses a tiny parser designed only for this file format.
2. From `OptimisedProcessor` to `BufferedProcessor`: the big win is avoiding line-by-line string processing. The code works on big raw byte buffers with very little extra allocation.
3. From `BufferedProcessor` to `SimdProcessor`: the big win is using many CPU cores plus SIMD byte scanning. Searching for separators becomes much cheaper.
4. From `SimdProcessor` to `SimdUnsafeProcessor`: the win is smaller. It reduces overhead inside the hottest loop.

## Simple Analogy

Imagine you need to count items in a warehouse.

- `BaselineProcessor`: walk item by item, read every label carefully, and use a calculator that can solve all math problems.
- `OptimisedProcessor`: still walk item by item, but use a much faster calculator that only knows this one job.
- `BufferedProcessor`: bring items in large carts and sort them in batches instead of one by one.
- `SimdProcessor`: use several workers at once, and each worker can inspect many labels in one glance.
- `SimdUnsafeProcessor`: same workers, but with even less safety overhead.

## Shared Parallel Core (`SimdProcessingCore`)

Both NEON processors use the same core flow:

1. Split file into chunk ranges by CPU count
2. Align non-final chunk boundaries to next newline
3. Parse each chunk in parallel
4. Merge per-chunk dictionaries into one final dictionary

This design improves core utilisation while preserving line integrity.

## Data Model

`StationStats` stores values as scaled integers (`temp * 10`):

- `Min` (int)
- `Max` (int)
- `Sum` (long)
- `Count` (int)
- `Avg` computed as `Sum / Count / 10.0`

Why scaled integers?

- avoids floating-point math in tight loops
- stable min/max comparisons
- faster accumulation

## Input Generation

`DataGenerator` creates deterministic synthetic data:

- fixed station set
- fixed random seed (`42`)
- temperatures around station-specific means with ±15 variation
- one decimal place (`F1`)

Deterministic generation helps compare processors fairly across runs.

## Benchmark Output

The app prints:

- file size and row count
- CPU count
- vector capability flags (`Vector64/128/256/512`, `AdvSimd`, `AdvSimd64`)
- elapsed time and station count per processor
- sorted min/avg/max output per station

Before each benchmark, a forced Gen2 GC is triggered to reduce cross-run noise.

## Notes for Performance Testing

- Build in `Release` mode for meaningful timings:

```bash
dotnet run -c Release --project src/OneBillionRowChallenge/OneBillionRowChallenge.csproj -- 1000000000
```

- For quick iteration, test with smaller row counts:

```bash
dotnet run -c Release --project src/OneBillionRowChallenge/OneBillionRowChallenge.csproj -- 2000000 --regenerate
```

- If you compare multiple runs, use the same input file and avoid regenerating between runs.

## Git Ignore

`measurements.txt` is intentionally ignored in `.gitignore` so generated benchmark data is not committed.

## Extending the Project

If you add a new processor:

1. Add a class under `Processors/` or `Processors/Simd/`
2. Return `Dictionary<string, StationStats>` from `Process(string path)`
3. Register it in `Program.cs` benchmark section
4. Keep output format identical for easy comparison

## License

This project is licensed under the MIT License.
See `LICENSE` for the full text.
