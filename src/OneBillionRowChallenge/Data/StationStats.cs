namespace OneBillionRowChallenge.Data;

internal struct StationStats
{
    // Temperatures are stored as temp * 10 (12.3 -> 123).
    // This avoids floating-point calculations in the hot parsing loop.
    public int Min;

    // Highest observed value (also scaled by 10).
    public int Max;

    // Running total of all temperatures (scaled by 10).
    // long is used because sum can exceed int for large files.
    public long Sum;
    
    // How many rows were seen for this station.
    public int Count;

    // Convert scaled average back to decimal temperature.
    // Example: Sum=1230, Count=10 -> 12.3
    public readonly double Avg => (double)Sum / Count / 10.0;
}