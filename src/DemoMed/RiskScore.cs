using System.Globalization;

namespace DemoMed;

public sealed record Patient(string Id, string? BloodPressure, string? Temperature, string? Age);

public sealed record RiskScore(int BloodPressure, int Temperature, int Age, bool HasDataIssue)
{
    public int Total => BloodPressure + Temperature + Age;
    public bool HasFever => Temperature > 0;

    public static RiskScore Calculate(Patient patient)
    {
        // Keep invalid readings distinct from valid readings worth zero points.
        int? pressure = ScorePressure(patient.BloodPressure);
        int? temperature = ScoreTemperature(patient.Temperature);
        int? age = ScoreAge(patient.Age);

        return new RiskScore(pressure ?? 0, temperature ?? 0, age ?? 0,
            pressure is null || temperature is null || age is null);
    }

    private static int? ScorePressure(string? reading)
    {
        if (reading?.Split('/', StringSplitOptions.TrimEntries) is not [var top, var bottom]
            || !TryWholeNumber(top, out int systolic) || !TryWholeNumber(bottom, out int diastolic))
            return null;

        // Check the highest stage first so either number can determine the score.
        if (systolic >= 140 || diastolic >= 90) return 3;
        if (systolic >= 130 || diastolic >= 80) return 2;
        return systolic >= 120 ? 1 : 0;
    }

    private static int? ScoreTemperature(string? reading)
    {
        if (!decimal.TryParse(reading, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            return null;

        return value switch
        {
            >= 101m => 2,
            >= 99.6m => 1,
            _ => 0
        };
    }

    private static int? ScoreAge(string? reading)
    {
        if (!TryWholeNumber(reading, out int years)) return null;

        return years switch
        {
            > 65 => 2,
            >= 40 => 1,
            _ => 0
        };
    }

    private static bool TryWholeNumber(string? text, out int value) =>
        int.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
}
