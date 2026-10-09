# ExportPipeline

`ExportPipeline` orchestrates a single export run: it validates a parsed health data collection, counts duplicate records, writes the collection to a timestamped JSON file, and returns a `PipelineResult` describing what happened. It lives in `healthdata-export-tools/Services/ExportPipeline.cs` (namespace `HealthDataExportTools.Services`) and is sealed, so it cannot be subclassed.

The class is a thin coordinator. It holds no state between runs and delegates the real work to `DataValidator`, `ExportService`, and `HealthDataParserService`.

## Dependencies

The constructor takes four arguments. Each is null-checked with `ArgumentNullException`.

| Parameter | Type | Used for |
|---|---|---|
| `logger` | `ILogger<ExportPipeline>` | Progress, warnings, and failure logging |
| `validator` | `DataValidator` | `ValidateCollection` and `FindDuplicates` |
| `exportService` | `ExportService` | `ExportToJsonAsync` (the only write path) |
| `parser` | `HealthDataParserService` | `ParseJsonAsync`, used only by `ExecuteFromJsonAsync` |

## API

### `ExecuteAsync`

```csharp
Task<PipelineResult> ExecuteAsync(
    HealthDataCollection collection,
    string outputDirectory,
    ExportFormat format = ExportFormat.Json)
```

Runs the full pipeline on an already-parsed collection.

Steps, in order:

1. Records the start time and starts a stopwatch. Sets `RecordsParsed` to `collection.GetTotalRecordCount()`.
2. **Validate.** Calls `DataValidator.ValidateCollection` and stores the number of issues in `ValidationIssues`. Issues are logged as a warning but do not stop the run.
3. **Deduplicate (detection only).** Calls `DataValidator.FindDuplicates` and stores the number of matches in `DuplicatesRemoved`. Nothing is removed from the collection (see [Known limitations](#known-limitations)).
4. **Export.** Creates `outputDirectory` if it does not exist, then calls `ExportService.ExportToJsonAsync` with `<outputDirectory>/health-export-<yyyyMMdd-HHmmss>.json` (UTC). On success, sets `OutputPath` to the path without the extension.
5. Sets `Success = true`. In `finally`, stops the stopwatch and sets `Duration` and `CompletedUtc`.

If any step throws, the exception is logged with `LogError`, `Success` is set to `false`, and `ErrorMessage` receives `ex.Message`. The method does not rethrow.

Argument checks (`collection` is not null, `outputDirectory` is not null or whitespace) run before the `try` block, so violating them throws instead of returning a failed result.

### `ExecuteFromJsonAsync`

```csharp
Task<PipelineResult> ExecuteFromJsonAsync(
    string jsonContent,
    string outputDirectory,
    ExportFormat format = ExportFormat.Json)
```

Parses a raw JSON string with `HealthDataParserService.ParseJsonAsync` and then calls `ExecuteAsync`.

- `jsonContent` must not be null or whitespace. Otherwise an `ArgumentException` is thrown.
- Parser exceptions are **not** caught here. They propagate to the caller and no `PipelineResult` is returned. Only failures after parsing are reported through `Success` and `ErrorMessage`.

### `ValidateOnly`

```csharp
List<DataValidationIssue> ValidateOnly(HealthDataCollection collection)
```

Runs only `DataValidator.ValidateCollection` and returns the issues. Nothing is exported and no duplicate check is performed. Throws `ArgumentNullException` if `collection` is null.

### `Preview`

```csharp
Dictionary<string, int> Preview(HealthDataCollection collection)
```

Returns record counts per category without validating or exporting. Keys are fixed:

`Sleep`, `HeartRate`, `SpO2`, `Steps`, `Activity`, `Metrics`

`Sleep`, `HeartRate`, `SpO2`, `Steps`, and `Activity` come from the matching `*Records` lists on the collection. `Metrics` is `collection.Metrics.Count`. Throws `ArgumentNullException` if `collection` is null.

## PipelineResult

`PipelineResult` is a plain DTO with settable properties. It is defined in the same file as `ExportPipeline`.

| Property | Type | Meaning |
|---|---|---|
| `Success` | `bool` | `true` only if the export file was written |
| `RecordsParsed` | `int` | Total record count of the input collection |
| `ValidationIssues` | `int` | Number of issues from `ValidateCollection` |
| `DuplicatesRemoved` | `int` | Number of duplicates detected by `FindDuplicates` (not removed) |
| `OutputPath` | `string?` | Output path without extension; `null` on failure |
| `ErrorMessage` | `string?` | Exception message if the run failed |
| `StartedUtc` | `DateTime` | Set at the start of `ExecuteAsync` |
| `CompletedUtc` | `DateTime?` | Set in `finally` |
| `Duration` | `TimeSpan` | Wall-clock time of `ExecuteAsync` |

Note that `ValidationIssues` and `DuplicatesRemoved` are populated before the export step. A run can therefore report non-zero counts and `Success = false`.

## Usage

```csharp
// Inject ExportPipeline (or construct it manually with its four dependencies).
var result = await pipeline.ExecuteFromJsonAsync(
    File.ReadAllText("zepp-export.json"),
    outputDirectory: "exports");

if (result.Success)
    Console.WriteLine($"Wrote {result.OutputPath}.json ({result.RecordsParsed} records, {result.Duration.TotalMilliseconds:F0} ms)");
else
    Console.Error.WriteLine($"Export failed: {result.ErrorMessage}");
```

For a dry run, call `Preview` or `ValidateOnly` on the collection instead of `ExecuteAsync`.

## Known limitations

These behaviors come from the current code. Check them before relying on the pipeline in production.

- **`format` is ignored.** `ExecuteAsync` and `ExecuteFromJsonAsync` accept an `ExportFormat` and log it, but the export step always calls `ExportToJsonAsync`. Passing `Csv`, `Xml`, or any other value still produces a `.json` file.
- **`DuplicatesRemoved` is misnamed.** It holds the count returned by `FindDuplicates`. No records are removed from the collection or the output.
- **Validation does not gate export.** Records with validation issues are still written.
- **File names are second-resolution.** Two runs that start within the same second into the same directory produce the same file name, and the second run overwrites the first. Whether `ExportService` overwrites or fails depends on its implementation.
- **No cancellation.** `ExecuteAsync` has no `CancellationToken` parameter.
- **Not registered in DI.** `ServiceCollectionExtensions.AddHealthDataExportServices()` registers `HealthDataParserService` and `ExportService` but not `ExportPipeline` or `DataValidator`. A consumer that wants to resolve the pipeline from the container must register it, and its validator, separately.
- **Parser errors bypass the result object** when using `ExecuteFromJsonAsync` (see above).

## Related

- `DataValidator` (`Services/DataValidator.cs`): validation and duplicate detection.
- `ExportService` (`Services/ExportService.cs`): file writing.
- `HealthDataParserService` (`Services/HealthDataParserService.cs`): JSON parsing into `HealthDataCollection`.
- `ExportFormat` (`Domain/Enums/ExportFormat.cs`): the format enum that is currently not honored by this pipeline.
