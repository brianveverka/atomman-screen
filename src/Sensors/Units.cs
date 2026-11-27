namespace AtomManScreen.Sensors;

internal static class Units
{
    public const double Gib = 1024.0 * 1024.0 * 1024.0;

    public static double ToGibRounded1(ulong bytes) => Math.Round(bytes / Gib, 1, MidpointRounding.AwayFromZero);

    public static int ClampPercent(double value) =>
        double.IsNaN(value) ? 0 : (int)Math.Round(Math.Clamp(value, 0, 100), MidpointRounding.AwayFromZero);
}
