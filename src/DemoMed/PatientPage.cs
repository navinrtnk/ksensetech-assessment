using System.Text.Json;

namespace DemoMed;

internal sealed record PatientPage(Patient[] Patients, int? Total, bool? HasNext)
{
    public static PatientPage Parse(string json, int requestedPage)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var rows = root.ValueKind == JsonValueKind.Array ? root
            : Get(root, "data") ?? Get(root, "patients") ?? Get(root, "results");

        if (rows is not { ValueKind: JsonValueKind.Array })
            throw new InvalidDataException("Missing patient array.");

        // The API also returns a flat envelope with current_page and total_records.
        var pagination = Get(root, "pagination") ?? root;
        int? page = Number(pagination, "page") ?? Number(root, "current_page");
        if (page.HasValue && page != requestedPage)
            throw new InvalidDataException($"Requested page {requestedPage} but received page {page}.");

        int? total = Number(pagination, "total") ?? Number(root, "total_records");
        int? pages = Number(pagination, "totalPages") ?? Number(pagination, "total_pages");
        bool? hasNext = bool.TryParse(Get(pagination, "hasNext")?.ToString(), out bool more)
            ? more : pages.HasValue ? requestedPage < pages : null;

        var patients = rows.Value.EnumerateArray().Select(ReadPatient).ToArray();
        return new PatientPage(patients, total, hasNext);
    }

    private static Patient ReadPatient(JsonElement row)
    {
        var id = Get(row, "patient_id") is { ValueKind: JsonValueKind.String } value
            ? value.GetString()?.Trim() : null;
        if (string.IsNullOrEmpty(id))
            throw new InvalidDataException("A patient is missing an ID.");

        return new Patient(id, Reading(row, "blood_pressure"), Reading(row, "temperature"), Reading(row, "age"));
    }

    private static string? Reading(JsonElement row, string field) =>
        Get(row, field) is { ValueKind: JsonValueKind.Number or JsonValueKind.String } value
            ? value.ToString().Trim() : null;

    private static JsonElement? Get(JsonElement obj, string field) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(field, out var value) ? value : null;

    private static int? Number(JsonElement obj, string field) =>
        int.TryParse(Get(obj, field)?.ToString(), out int value) ? value : null;
}
