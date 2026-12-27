using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace DemoMed.Tests;

public class DemoMedClientTests
{
    private const string LastPage = """
        {
          "patients": [{"patient_id":"C", "age":" 66 ", "blood_pressure":"120/80", "temperature":"99.5"}],
          "current_page":2, "total_records":3, "per_page":2, "count":1
        }
        """;

    [Fact]
    public async Task Whole_years_written_as_a_decimal_still_count_toward_high_risk()
    {
        using var api = new FakeApi(Json("""
            {"patients":[{"patient_id":"A","age":40.0,"blood_pressure":"140/78","temperature":98.6}],
             "current_page":1,"total_records":1}
            """));

        var alerts = Alerts.From(await api.Client.GetPatientsAsync());
        Assert.Empty(alerts.DataQualityIssues);
        Assert.Equal(["A"], alerts.HighRiskPatients);
    }

    [Fact]
    public async Task Retries_an_empty_page_when_the_previous_page_promised_more_records()
    {
        using var api = new FakeApi(
            Json("""{"data":[{"patient_id":"A"}],"pagination":{"hasNext":true}}"""),
            Json("""{"data":[]}"""),
            Json("""{"data":[{"patient_id":"B"}],"pagination":{"hasNext":false}}"""));

        var patients = await api.Client.GetPatientsAsync();
        Assert.Equal(2, patients.Count);
        Assert.Single(api.Delays);
    }

    [Fact]
    public async Task Can_switch_response_formats_between_pages()
    {
        using var api = new FakeApi(
            Json("""
                {
                  "data": [
                    {"patient_id":"A", "age":40, "blood_pressure":"140/78", "temperature":99.6},
                    {"patient_id":"B", "age":null, "temperature":"101.0"}
                  ],
                  "pagination":{"page":1,"total":3,"hasNext":true}
                }
                """),
            Json(LastPage));

        var patients = await api.Client.GetPatientsAsync();
        var alerts = Alerts.From(patients);

        Assert.Equal(["GET /api/patients?page=1&limit=20", "GET /api/patients?page=2&limit=20"], api.Requests);
        Assert.Equal(["A", "C"], alerts.HighRiskPatients);
        Assert.Equal(["A", "B"], alerts.FeverPatients);
        Assert.Equal(["B"], alerts.DataQualityIssues);
    }

    [Fact]
    public async Task Bad_fields_affect_only_their_own_scores()
    {
        using var api = new FakeApi(Json("""
            {"data":[
              {"patient_id":"A"},
              {"patient_id":"B","age":false,"blood_pressure":{},"temperature":[]},
              {"patient_id":"C","age":40,"blood_pressure":"150/95","temperature":"  "}
            ]}
            """));

        var patients = await api.Client.GetPatientsAsync();
        var alerts = Alerts.From(patients);

        Assert.Equal(["A", "B", "C"], alerts.DataQualityIssues);
        Assert.Equal(["C"], alerts.HighRiskPatients);
        Assert.Empty(alerts.FeverPatients);
    }

    [Fact]
    public async Task Rate_limit_and_server_errors_retry_the_same_page()
    {
        var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(3));
        using var api = new FakeApi(
            limited,
            new(HttpStatusCode.InternalServerError),
            new(HttpStatusCode.ServiceUnavailable),
            Json("""{"data":[{"patient_id":"A"}],"pagination":{"hasNext":false}}"""));

        var patient = Assert.Single(await api.Client.GetPatientsAsync());

        Assert.Equal("A", patient.Id);
        Assert.Equal([3d, 1d, 2d], api.Delays);
        Assert.Equal(4, api.Requests.Count);
        Assert.All(api.Requests, request => Assert.Equal("GET /api/patients?page=1&limit=20", request));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"error":"temporarily unavailable"}""")]
    [InlineData("""{"data":[{"patient_id":"  "}]}""")]
    [InlineData("""{"data":[{"patient_id":"A"}],"pagination":{"page":2}}""")]
    public async Task An_unusable_page_is_retried_instead_of_being_skipped(string badPage)
    {
        using var api = new FakeApi(Json(badPage), Json("""[{"patient_id":"A"}]"""));
        Assert.Single(await api.Client.GetPatientsAsync());
        Assert.Single(api.Delays);
    }

    [Fact]
    public async Task Retry_budget_is_bounded()
    {
        using var api = new FakeApi(Enumerable.Range(1, 5)
            .Select(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)).ToArray());

        await Assert.ThrowsAsync<InvalidDataException>(() => api.Client.GetPatientsAsync());
        Assert.Equal(5, api.Requests.Count);
        Assert.Equal([0.5, 1, 2, 4], api.Delays);
    }

    [Fact]
    public async Task Authentication_errors_fail_immediately()
    {
        using var api = new FakeApi(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await Assert.ThrowsAsync<HttpRequestException>(() => api.Client.GetPatientsAsync());
        Assert.Empty(api.Delays);
    }

    [Fact]
    public async Task Repeated_page_cannot_loop_forever()
    {
        const string page = """{"data":[{"patient_id":"A"}],"pagination":{"hasNext":true}}""";
        using var api = new FakeApi(Json(page), Json(page));
        await Assert.ThrowsAsync<InvalidDataException>(() => api.Client.GetPatientsAsync());
        Assert.Equal(2, api.Requests.Count);
    }

    [Fact]
    public async Task Stops_when_the_final_count_does_not_match()
    {
        using var api = new FakeApi(Json("""
            {"data":[{"patient_id":"A"}],"pagination":{"hasNext":false,"total":2}}
            """));
        await Assert.ThrowsAsync<InvalidDataException>(() => api.Client.GetPatientsAsync());
    }

    [Fact]
    public async Task Submission_preserves_the_grader_feedback()
    {
        const string feedback = """{"success":true,"results":{"remaining_attempts":2}}""";
        using var api = new FakeApi(Json(feedback));

        Assert.Equal(feedback, await api.Client.SubmitAsync(new Alerts()));
        Assert.Single(api.Requests);
    }

    [Fact]
    public async Task Submission_sends_only_the_three_arrays_and_never_retries()
    {
        using var api = new FakeApi(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var alerts = Alerts.From([new Patient("X", "150/95", null, "40")]);

        await Assert.ThrowsAsync<HttpRequestException>(() => api.Client.SubmitAsync(alerts));

        Assert.Equal(["POST /api/submit-assessment"], api.Requests);
        Assert.Empty(api.Delays);
        Assert.Equal("application/json", api.MediaType);
        using var expected = JsonDocument.Parse("""
            {"high_risk_patients":["X"],"fever_patients":[],"data_quality_issues":["X"]}
            """);
        using var actual = JsonDocument.Parse(api.Body!);
        Assert.True(JsonElement.DeepEquals(expected.RootElement, actual.RootElement));
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private sealed class FakeApi : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> responses;
        private readonly HttpClient http;
        public DemoMedClient Client { get; }
        public List<string> Requests { get; } = [];
        public List<double> Delays { get; } = [];
        public string? Body { get; private set; }
        public string? MediaType { get; private set; }

        public FakeApi(params HttpResponseMessage[] replies)
        {
            responses = new(replies);
            http = new HttpClient(this, disposeHandler: false) { BaseAddress = new Uri("https://test.invalid/api/") };
            Client = new DemoMedClient(http, (pause, _) =>
            {
                Delays.Add(pause.TotalSeconds);
                return Task.CompletedTask;
            });
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
            if (request.Content != null)
            {
                Body = await request.Content.ReadAsStringAsync(token);
                MediaType = request.Content.Headers.ContentType?.MediaType;
            }
            return responses.Dequeue();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) http.Dispose();
            base.Dispose(disposing);
        }
    }
}
