namespace DemoMed.Tests;

public class RiskScoreTests
{
    private static readonly Patient Normal = new("A", "119/79", "98.6", "39");

    [Theory]
    [InlineData("119/79", 0)]
    [InlineData("120/79", 1)]
    [InlineData("129/79", 1)]
    [InlineData("130/79", 2)]
    [InlineData("139/79", 2)]
    [InlineData("140/79", 3)]
    [InlineData("119/80", 2)]
    [InlineData("119/89", 2)]
    [InlineData("119/90", 3)]
    [InlineData("120/80", 2)]
    [InlineData("135/92", 3)]
    [InlineData("145 / 85", 3)]
    public void Higher_pressure_stage_wins(string reading, int points)
    {
        var score = RiskScore.Calculate(Normal with { BloodPressure = reading });
        Assert.Equal(new RiskScore(points, 0, 0, false), score);
    }

    [Theory]
    [InlineData("99.5", 0, false)]
    [InlineData("99.6", 1, true)]
    [InlineData("100.9", 1, true)]
    [InlineData("101.0", 2, true)]
    public void Fever_starts_at_99_point_6(string reading, int points, bool fever)
    {
        var score = RiskScore.Calculate(Normal with { Temperature = reading });
        Assert.Equal(new RiskScore(0, points, 0, false), score);
        Assert.Equal(fever, score.HasFever);
    }

    [Theory]
    [InlineData("39", 0)]
    [InlineData("40", 1)]
    [InlineData("65", 1)]
    [InlineData("66", 2)]
    public void Both_40_and_65_are_in_the_middle_band(string age, int points)
    {
        var score = RiskScore.Calculate(Normal with { Age = age });
        Assert.Equal(new RiskScore(0, 0, points, false), score);
    }

    [Theory]
    [InlineData("150/")]
    [InlineData("/90")]
    [InlineData("INVALID")]
    [InlineData("N/A")]
    [InlineData("150/abc")]
    [InlineData("120/80/90")]
    [InlineData("")]
    [InlineData(null)]
    public void Invalid_pressure_discards_both_halves(string? reading) =>
        AssertInvalid(Normal with { BloodPressure = reading });

    [Theory]
    [InlineData("TEMP_ERROR")]
    [InlineData("invalid")]
    [InlineData("101F")]
    [InlineData("99,6")]
    [InlineData("")]
    [InlineData(null)]
    public void Invalid_temperature_does_not_trigger_fever(string? reading) =>
        AssertInvalid(Normal with { Temperature = reading });

    [Theory]
    [InlineData("fifty-three")]
    [InlineData("unknown")]
    [InlineData("40 years")]
    [InlineData("40.5")]
    [InlineData("")]
    [InlineData(null)]
    public void Invalid_age_scores_zero(string? age) =>
        AssertInvalid(Normal with { Age = age });

    private static void AssertInvalid(Patient patient)
    {
        Assert.Equal(new RiskScore(0, 0, 0, true), RiskScore.Calculate(patient));
        var alerts = Alerts.From([patient]);
        Assert.Equal([patient.Id], alerts.DataQualityIssues);
        Assert.Empty(alerts.FeverPatients);
        Assert.Empty(alerts.HighRiskPatients);
    }

    [Fact]
    public void Four_points_is_high_risk_even_with_a_missing_reading()
    {
        var alerts = Alerts.From([
            new("three", "140/70", "99.5", "39"),
            new("four", "140/70", "TEMP_ERROR", "40"),
            new("all", null, "101", "66"),
            new("max", "140/90", "101", "66")
        ]);

        Assert.Equal(["all", "four", "max"], alerts.HighRiskPatients);
        Assert.Equal(["all", "max"], alerts.FeverPatients);
        Assert.Equal(["all", "four"], alerts.DataQualityIssues);
    }
}
