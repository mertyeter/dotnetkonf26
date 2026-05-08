using System.Globalization;
using OneBillionRowChallenge.Data;

namespace OneBillionRowChallenge.Processors;

internal static class BaselineProcessor
{
    public static Dictionary<string, SimpleStationStats> Process(string path)
    {
        // 512 is an initial capacity guess to reduce dictionary resizing.
        var stations = new Dictionary<string, SimpleStationStats>(512);
        
        // File.ReadLines reads lazily (line by line), so memory use stays lower.
        foreach (var line in File.ReadLines(path))
        {
            // Each row format is: StationName;Temperature
            var separatorPosition = line.IndexOf(';');
            
            // Ignore malformed lines without a ';'.
            if (separatorPosition < 0)
            {
                continue;
            }
            
            // Range indexer slices left side (station) and right side (temperature text).
            var stationName = line[..separatorPosition];
            var temperatureText = line[(separatorPosition + 1)..];

            // InvariantCulture guarantees '.' decimal parsing regardless of OS locale.
            var temperature = double.Parse(temperatureText, CultureInfo.InvariantCulture);

            UpdateStationStats(stations, stationName, temperature);
        }

        return stations;
    }

    private static void UpdateStationStats(Dictionary<string, SimpleStationStats> stations,
                                           string stationName,
                                           double temperature)
    {
        // Fast path: update existing station record.
        if (stations.TryGetValue(stationName, out var currentStats))
        {
            currentStats.Sum += temperature;
            currentStats.Count++;
            
            // Keep track of running min and max.
            if (temperature < currentStats.Min)
            {
                currentStats.Min = temperature;
            }

            if (temperature > currentStats.Max)
            {
                currentStats.Max = temperature;
            }

            // StationStats is a struct (value type), so write back updated value.
            stations[stationName] = currentStats;
        }
        else
        {
            // First reading for this station: initialize all fields with current value.
            var newStats = new SimpleStationStats
            {
                Min = temperature,
                Max = temperature,
                Sum = temperature,
                Count = 1
            };
            
            stations[stationName] = newStats;
        }
    }
}