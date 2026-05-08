namespace OneBillionRowChallenge.Data;

internal struct SimpleStationStats
{
    public double Min;

    public double Max;

    public double Sum;

    public int Count;

    public readonly double Avg => Sum / Count;
}