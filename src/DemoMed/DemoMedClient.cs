using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace DemoMed;

public sealed class DemoMedClient(HttpClient http, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private const int PageSize = 20;
    private const int MaxAttempts = 5;
    private readonly Func<TimeSpan, CancellationToken, Task> wait = delay ?? Task.Delay;

    public async Task<IReadOnlyCollection<Patient>> GetPatientsAsync(CancellationToken token = default)
    {
        var patients = new Dictionary<string, Patient>(StringComparer.Ordinal);
        int? total = null;
        bool expectRows = false;

        for (int page = 1; ; page++)
        {
            var batch = await GetPageAsync(page, expectRows, token);
            total ??= batch.Total;
            if (batch.Total.HasValue && batch.Total != total)
                throw new InvalidDataException("The patient count changed during pagination.");

            int before = patients.Count;
            foreach (var patient in batch.Patients)
            {
                if (!patients.TryAdd(patient.Id, patient) && patients[patient.Id] != patient)
                    throw new InvalidDataException("Conflicting readings for the same patient ID.");
            }

            if (patients.Count == before && batch.Patients.Length > 0)
                throw new InvalidDataException($"Page {page} repeated previously seen patients.");

            if (batch.HasNext is false) break;

            // With no metadata, a full page warrants one more GET, which may be empty.
            expectRows = batch.HasNext is true || patients.Count < total;
            if (!expectRows && (total.HasValue || batch.Patients.Length < PageSize)) break;
        }

        if (total.HasValue && patients.Count != total)
            throw new InvalidDataException($"Expected {total} patients but received {patients.Count} unique IDs.");

        return patients.Values;
    }

    private async Task<PatientPage> GetPageAsync(int page, bool expectRows, CancellationToken token)
    {
        for (int attempt = 1; ; attempt++)
        {
            TimeSpan? retryAfter = null;
            try
            {
                using var response = await http.GetAsync($"patients?page={page}&limit={PageSize}", token);
                var hint = response.Headers.RetryAfter;
                retryAfter = hint?.Delta ?? (hint?.Date - DateTimeOffset.UtcNow);
                response.EnsureSuccessStatusCode();
                var batch = PatientPage.Parse(await response.Content.ReadAsStringAsync(token), page);
                if (batch.Patients.Length == 0 && (expectRows || batch.HasNext == true || batch.Total > 0))
                    throw new InvalidDataException("Expected patient records but received an empty page.");

                return batch;
            }
            catch (Exception ex) when (!token.IsCancellationRequested && IsTransient(ex))
            {
                if (attempt >= MaxAttempts)
                    throw new InvalidDataException($"Page {page} failed after {attempt} attempts. {ex.Message}", ex);

                var backoff = TimeSpan.FromMilliseconds(500 * (1 << (attempt - 1)));
                var pause = retryAfter > backoff ? retryAfter.Value : backoff;
                Console.Error.WriteLine($"Page {page}, attempt {attempt} failed ({ex.Message}). Retrying in {pause.TotalSeconds:0.#}s.");
                await wait(pause, token);
            }
        }
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        HttpRequestException request => request.StatusCode is null or HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout,
        OperationCanceledException or JsonException or InvalidDataException => true,
        _ => false
    };

    // A lost response could still mean the server counted the attempt.
    public async Task<string> SubmitAsync(Alerts alerts, CancellationToken token = default)
    {
        using var response = await http.PostAsJsonAsync("submit-assessment", alerts, token);
        string body = await response.Content.ReadAsStringAsync(token);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Submission failed (HTTP {(int)response.StatusCode}). {body}",
                null, response.StatusCode);

        return body;
    }
}
