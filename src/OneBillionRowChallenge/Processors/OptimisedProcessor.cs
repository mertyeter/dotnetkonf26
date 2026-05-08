using OneBillionRowChallenge.Data;

namespace OneBillionRowChallenge.Processors;

internal static class OptimisedProcessor
{
    public static Dictionary<string, StationStats> Process(string path)
    {
        var stations = new Dictionary<string, StationStats>(512);

        foreach (var line in File.ReadLines(path))
        {
            var separatorPosition = line.IndexOf(';');
            if (separatorPosition < 0)
            {
                continue;
            }

            var stationName = line[..separatorPosition];
            var temperatureText = line[(separatorPosition + 1)..];
            var scaledTemperature = ParseScaledTemperature(temperatureText);

            UpdateStationStats(stations, stationName, scaledTemperature);
        }

        return stations;
    }

    private static int ParseScaledTemperature(string text)
    {
        // Supported formats: d.d, dd.d, -d.d, -dd.d
        var negative = text[0] == '-';
        var index = negative ? 1 : 0;

        var value = text[index + 1] == '.'
            ? (text[index] - '0') * 10 + (text[index + 2] - '0')
            : (text[index] - '0') * 100 + (text[index + 1] - '0') * 10 + (text[index + 3] - '0');

        return negative ? -value : value;
    }

    private static void UpdateStationStats(Dictionary<string, StationStats> stations,
                                           string stationName,
                                           int temperature)
    {
        if (stations.TryGetValue(stationName, out var currentStats))
        {
            currentStats.Sum += temperature;
            currentStats.Count++;

            if (temperature < currentStats.Min)
            {
                currentStats.Min = temperature;
            }

            if (temperature > currentStats.Max)
            {
                currentStats.Max = temperature;
            }

            stations[stationName] = currentStats;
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
