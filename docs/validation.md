# ValidationService

`ValidationService` checks the integrity and internal consistency of parsed health data records before they are exported or stored. It does not parse input, transform values, or persist anything. It only returns a `ValidationResult` that lists every rule that failed.

- Namespace: `HealthDataExportTools.Services`
- Source: `healthdata-export-tools/Services/ValidationService.cs`
- Interface: `IValidationService` (`healthdata-export-tools/Services/IValidationService.cs`)
- Result type: `ValidationResult` (declared in the same file as the service)

## Public API

`ValidationService` is `sealed` and implements `IValidationService`. Each method takes one record, throws `ArgumentNullException` if the argument is `null`, and returns a new `ValidationResult`. Nothing is cached or stored between calls, so the service is stateless and safe to share across threads.

| Method | Input | Checks performed |
|---|---|---|
| `ValidateSleepData(SleepData)` | Sleep session | Start before end; positive duration; no future `RecordDate`; non-negative phase durations; sum of phases (deep, light, REM, awake) does not exceed duration; optional average heart rate in range; optional score in 0-100; `IsValid()` on the model |
| `ValidateHeartRateData(HeartRateData)` | Heart rate summary | No future `RecordDate`; min/max/average BPM rules via `ValidationHelper.ValidateHeartRateData`; optional resting BPM in range; cardio and fat-burn zone minutes non-negative; `IsValid()` |
| `ValidateSpO2Data(SpO2Data)` | Blood oxygen summary | No future `RecordDate`; minimum, maximum, average and optional resting percentage each in 0-100; minimum not greater than maximum; `IsValid()` |
| `ValidateStepsData(StepsData)` | Daily steps | No future `RecordDate`; `TotalSteps` non-negative; distance valid; calories in range; `DailyGoal` non-negative; goal achievement percentage non-negative; `IsValid()` |
| `ValidateActivityData(ActivityData)` | Workout or activity session | Non-empty `ActivityType`; no future `RecordDate`; start before end; positive duration; valid distance; valid calories; average and maximum heart rate in range and average not above maximum; optional elevation gain in range; `IsValid()` |
| `ValidateHealthMetric(HealthMetric)` | Generic metric | Non-empty `MetricName` and `Unit`; non-negative `Value`; `NormalRangeLow` not greater than `NormalRangeHigh` when both are set; `IsValid()` |

Each method collects all failures rather than stopping at the first one. A record with three problems returns three messages.

## ValidationResult

```csharp
public sealed class ValidationResult
{
    public List<string> Errors { get; }   // empty list when valid
    public bool IsValid { get; }          // true when Errors.Count == 0
    public void AddError(string error);
    public override string ToString();
}
```

- `IsValid` is a computed property. It is `true` only when no errors were added.
- `ToString()` returns `"Validation passed"` for a valid result. Otherwise it returns `"Validation failed with N error(s):"` followed by one `  - message` line per error.

## Usage

```csharp
var validator = new ValidationService();

var result = validator.ValidateSleepData(sleep);
if (!result.IsValid)
{
    logger.LogWarning("Sleep record rejected: {Details}", result.ToString());
    return;
}
```

`ValidationService` has no default parameters, and it is not registered in `Configuration/ServiceCollectionExtensions.AddHealthDataExportServices()`. Construct it directly, or add a registration there if a consumer needs it through DI.

## Constants

These limits are defined as private constants in the service:

| Constant | Value | Used by |
|---|---|---|
| `MinPercentage` | 0 | Percentage checks (sleep score, SpO2, steps goal) |
| `MaxPercentage` | 100 | Percentage checks |
| `MaxCaloriesBurned` | 100 000 | Steps validation |
| `MaxElevationGainMeters` | 9 000 | Activity elevation check |

Range checks for heart rate, SpO2, distance, calories and elevation are delegated to `ValidationHelper` (`Utilities/ValidationHelper.cs`). Change the limits there, not in this service.

## Known gaps

- The activity calorie message hardcodes `"between 0 and 100000"` instead of using `MaxCaloriesBurned`. The rule and the text can drift apart if the constant changes.
- The activity elevation message hardcodes `"between 0 and 9000"` instead of using `MaxElevationGainMeters`. Same risk.
- The sleep and activity checks on `RecordDate` produce the same message for every record type. Callers cannot tell which field is in the future without reading the record.
- `RecordDate` checks compare against the current UTC date (`ValidationHelper.IsValidRecordDate`). A record dated today in a local time zone that is ahead of UTC can be rejected as "in the future" until UTC catches up.

## Tests

Tests live in `tests/healthdata-export-tools.Tests/ValidationServiceTests.cs`. Run them with:

```bash
dotnet test healthdata-export-tools.sln --filter "FullyQualifiedName~ValidationServiceTests"
```
