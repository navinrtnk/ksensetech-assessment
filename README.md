# DemoMed patient alerts

This C# console app flags high-risk patients, fevers and data quality issues.

## Run it

Use the .NET 10 SDK. The tests run offline. For a live preview, set `DEMOMED_API_KEY` in your shell.

```sh
dotnet test
dotnet run --project src/DemoMed
```

To use one of the three submission attempts, run `dotnet run --project src/DemoMed -- --submit`.

## How I verified this

A useful hand check was DEMO007. Blood pressure of 150/95 earns 3 points and age 41 adds 1. Even with `TEMP_ERROR`, that's enough for both the high-risk and data quality lists.

All 56 tests passed, including mixed blood pressure stages, the 99.6°F fever cutoff, missing values and API retries. The live preview matched a separate tally of all 47 patients.

With more time, I'd test what happens when a patient moves between pages during a run.

# AI usage

I used OpenAI Codex to help guide the C# implementation, tests, and live API checks.

Codex's first pass missed a pagination edge case. In one test, the API said another page was coming, then returned an empty list. The client finished without an error but only found one of the two patients.

The fix was to retry the empty page. If it stays empty, the client stops before submitting incomplete results.
