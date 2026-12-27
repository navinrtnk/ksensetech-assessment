using System.Text.Json;
using DemoMed;

if (args is not ([] or ["--submit"]))
{
    Console.Error.WriteLine("Usage: dotnet run --project src/DemoMed [-- --submit]");
    return 2;
}

string? key = Environment.GetEnvironmentVariable("DEMOMED_API_KEY")?.Trim();
if (string.IsNullOrEmpty(key))
{
    Console.Error.WriteLine("Set DEMOMED_API_KEY to your assessment API key.");
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
{
    BaseAddress = new Uri("https://assessment.ksensetech.com/api/"),
    Timeout = TimeSpan.FromSeconds(15)
};
http.DefaultRequestHeaders.Add("x-api-key", key);
var client = new DemoMedClient(http);
bool submitting = false;
try
{
    var patients = await client.GetPatientsAsync(stop.Token);
    if (patients.Count == 0)
        throw new InvalidDataException("The API returned no patients.");

    var alerts = Alerts.From(patients);
    Console.Error.WriteLine($"Scored {patients.Count} patients. High risk {alerts.HighRiskPatients.Count}, " +
        $"fever {alerts.FeverPatients.Count}, data quality {alerts.DataQualityIssues.Count}.");

    if (args is ["--submit"])
    {
        submitting = true;
        string response = await client.SubmitAsync(alerts, stop.Token);
        Console.WriteLine(response);
        using var result = JsonDocument.Parse(response);
        var root = result.RootElement;
        bool accepted = root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("success", out var success)
            && success.ValueKind == JsonValueKind.True;
        return accepted ? 0 : 1;
    }

    Console.WriteLine(JsonSerializer.Serialize(alerts, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}
catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or OperationCanceledException or JsonException)
{
    Console.Error.WriteLine(ex.Message);
    if (submitting)
        Console.Error.WriteLine("Check the attempt count before trying another submission.");
    return 1;
}
