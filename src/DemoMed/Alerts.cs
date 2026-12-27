using System.Text.Json.Serialization;

namespace DemoMed;

public sealed class Alerts
{
    [JsonPropertyName("high_risk_patients")]
    public List<string> HighRiskPatients { get; } = [];

    [JsonPropertyName("fever_patients")]
    public List<string> FeverPatients { get; } = [];

    [JsonPropertyName("data_quality_issues")]
    public List<string> DataQualityIssues { get; } = [];

    public static Alerts From(IEnumerable<Patient> patients)
    {
        var alerts = new Alerts();
        foreach (var patient in patients.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            var score = RiskScore.Calculate(patient);
            if (score.Total >= 4) alerts.HighRiskPatients.Add(patient.Id);
            if (score.HasFever) alerts.FeverPatients.Add(patient.Id);
            if (score.HasDataIssue) alerts.DataQualityIssues.Add(patient.Id);
        }
        return alerts;
    }
}
