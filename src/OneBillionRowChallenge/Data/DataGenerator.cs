using System.Text;

namespace OneBillionRowChallenge.Data;

internal static class DataGenerator
{ 
    // A small fixed list keeps generated files deterministic and easy to compare.
    // Mean is the center value around which random temperature offsets are applied.
    private static readonly (string Name, double Mean)[] Stations =
    [
        ("Istanbul",  14.0),
        ("Ankara",    12.0),
        ("Izmir",     18.0),
        ("Bursa",     14.5),
        ("Antalya",   19.5),
    ];

    public static void Generate(string path, int rows)
    {
        // 42 is a fixed random seed so each run creates the same data distribution.
        var random = new Random(42);

        // UTF8 without BOM keeps file plain and predictable.
        // 1 << 20 is 1 MB writer buffer for faster large-file writes.
        using var writer = new StreamWriter(path, false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 1 << 20);

        for (var i = 0; i < rows; i++)
        {
            var (name, mean) = Stations[random.Next(Stations.Length)];

            // random.NextDouble() returns [0, 1).
            // * 30.0 -> [0, 30), then -15.0 -> [-15, +15).
            // This means each station can vary roughly +/- 15 degrees around its mean.
            var temperature = mean + (random.NextDouble() * 30.0 - 15.0);
            
            // F1 writes exactly 1 decimal place (example: 13.7).
            writer.WriteLine($"{name};{temperature:F1}");
        }
    }
}