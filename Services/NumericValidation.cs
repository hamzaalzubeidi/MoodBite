namespace MoodBite.Services
{
    public static class NumericValidation
    {
        public static bool IsInRange(double value, double min, double max) =>
            double.IsFinite(value) && value >= min && value <= max;

        public static double ClampMetric(double value, double max) =>
            double.IsFinite(value) ? Math.Clamp(value, 0, max) : 0;
    }
}
