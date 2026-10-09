# Serializers

This document lists every component in `healthdata-export-tools/` that turns health data (or results, manifests, payloads) into a serialized form (JSON, JSON Lines, CSV, XML, FHIR JSON) or reads such a form back. The source of truth is the code under `healthdata-export-tools/`; this page only describes it.

Paths are relative to the project directory `healthdata-export-tools/`.

## Overview

| Component | File | Format | Direction | Entry point |
|---|---|---|---|---|
| `JsonFormatter` | `Formatters/JsonFormatter.cs` (+ `JsonFormatter.Streaming.cs`) | JSON | write | `IDataFormatter` |
| `JsonLinesFormatter` | `Formatters/JsonLinesFormatter.cs` | JSON Lines (`.jsonl`) | write | `IDataFormatter`, `WriteAsync` and `Write*DataAsync` |
| `CsvFormatter` | `Formatters/CsvFormatter.cs` (+ `CsvFormatter.Streaming.cs`) | CSV | write | `IDataFormatter` |
| `XmlFormatter` | `Formatters/XmlFormatter.cs` (+ `XmlFormatter.Streaming.cs`) | XML | write | `IDataFormatter` |
| `JsonLinesExporter` | `Services/JsonLinesExporter.cs` | JSON Lines file | write to file | `IDataExporter` |
| `CsvExporter` | `Services/CsvExporter.cs` (+ `CsvExporter.Streaming.cs`) | CSV files, one per data type | write to file | `IHealthDataExporter`, `IDataExporter` |
| `ExportManifestWriter` | `Exporters/ExportManifestWriter.cs` | JSON (`manifest.json`) | write and verify | `WriteAsync`, `VerifyAsync` |
| `FhirConverter` | `Services/FhirConverter.cs` | FHIR R4 JSON | convert and write | `ConvertHeartRate`, `ConvertSpO2`, `ConvertSteps`, `ConvertToBundle`, `ToJson` |
| `JsonUtility` | `Utilities/JsonUtility.cs` | JSON | read, write, transform | static methods |
| `CsvUtility` | `Utilities/CsvUtility.cs` | CSV | read, write, convert | static methods |
| `HttpHealthDataClient` | `Services/HttpHealthDataClient.cs` | JSON over HTTP | read and write | `FetchHealthDataAsync`, `UploadHealthDataAsync`, `GetDeviceInfoAsync` |
| `WebhookService` | `Integration/WebhookService.cs` | JSON over HTTP | write | `TriggerWebhooksAsync` |
| `ReportGenerationService` | `Services/ReportGenerationService.cs` | JSON | write | internal payload serialization |
| `DataComparisonService` | `Services/DataComparisonService.cs` | JSON | write | serializes `DataComparisonResult` |
| `ExportService` | `Services/ExportService.cs` | JSON, JSON Lines, CSV | write | `WriteJsonFileAsync` and per-record writers |
| `DataTransformationUtility` | `Utilities/DataTransformationUtility.cs` | JSON | round trip | deep clone through `System.Text.Json` |

Format selection for the CLI and API goes through `FormatterFactory` (see below) and the `ExportFormat` enum in `Domain/Enums/ExportFormat.cs`.

## Formatters (`IDataFormatter`)

All formatters implement `IDataFormatter` (`Formatters/IDataFormatter.cs`). The common surface is:

- `FileExtension` and `FormatName` for identification.
- `CanFormat(Type)` to check whether a record type is supported.
- `FormatAsync(HealthDataRecord)` for one record.
- `FormatCollectionAsync(List<HealthDataRecord>)` for a mixed collection.
- `FormatSleepDataAsync`, `FormatHeartRateDataAsync`, `FormatSpO2DataAsync`, `FormatStepsDataAsync` for typed lists.
- `ValidateAsync(List<HealthDataRecord>)` which returns a list of validation messages.

Each formatter takes `ILogger<T>` in its constructor. Collection size is capped by a `maxRecordCount` constructor argument (default `100_000`).

### JsonFormatter

- Output: one JSON document as a string.
- Options: `WriteIndented = true`, `DefaultIgnoreCondition = WhenWritingNull`, `PropertyNamingPolicy = CamelCase`, `PropertyNameCaseInsensitive = true`.
- Partial file `JsonFormatter.Streaming.cs` adds streaming writes for large inputs.

### JsonLinesFormatter

- Output: one JSON object per line, no trailing structure.
- Options: `WriteIndented = false`, `DefaultIgnoreCondition = WhenWritingNull`, `Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping`. No `PropertyNamingPolicy` is set, so property names keep their C# casing. This differs from `JsonFormatter`, which uses camelCase.
- Writes go either to a string (`FormatAsync`, `FormatCollectionAsync`) or to a `TextWriter` (`WriteAsync`, `WriteSleepDataAsync`, `WriteHeartRateDataAsync`, `WriteSpO2DataAsync`, `WriteStepsDataAsync`). Use the `TextWriter` methods for large exports.

### CsvFormatter

- Output: CSV text. Quoting and escaping are delegated to `CsvHelper` (`CsvWriter`).
- Culture: `CultureInfo.InvariantCulture` is used for all numbers and dates. Dates are written with the `"o"` (ISO 8601) format.
- Injection protection: `Sanitize` prefixes values that start with `=`, `+`, `-`, `@`, `\t` or `\r` with a single quote, and replaces embedded newlines with spaces. Note that this applies to any leading `-`, so negative text values are also prefixed.
- Field length: `maxFieldLength` (default `10_000`) is enforced by `ValidateFieldLength`. Values above the limit throw `ArgumentException` (the value is not truncated).
- Constructor arguments must be greater than zero. Otherwise `ArgumentOutOfRangeException` is thrown.
- Partial file `CsvFormatter.Streaming.cs` adds streaming writes.

### XmlFormatter

- Output: XML text built with `XmlWriter` (`Indent = true`, `IndentChars = " "`, UTF-8 in the collection path).
- Partial file `XmlFormatter.Streaming.cs` adds streaming writes.

### FormatterFactory

`Formatters/FormatterFactory.cs` is a registry, not a serializer. It maps a format name (case-insensitive) to an `IDataFormatter`:

- `CreateDefault(logger, loggerFactory)` registers `json`, `csv` and `xml`. `JsonLinesFormatter` is not registered by default and must be added with `RegisterFormatter`.
- `GetFormatter(name)`, `GetFormatterByExtension(ext)`, `GetAllFormatters()`, `GetSupportedFormats()`, `IsSupportedFormat(name)`.
- `FormatToAllAsync(records)` runs every registered formatter and returns a dictionary of format name to output.
- `GetFormatterInfo()` returns `FormatterInfo` entries. `IsCompressible` is `true` for JSON and XML.

## Exporters (file output)

### JsonLinesExporter (`Services/JsonLinesExporter.cs`)

- Implements `IDataExporter`. `ExportToJsonLinesAsync` writes a `.jsonl` file through a UTF-8 `StreamWriter`.
- Uses the same options as `JsonLinesFormatter` (`WriteIndented = false`, `WhenWritingNull`, `UnsafeRelaxedJsonEscaping`, no naming policy).
- `FileExtension` is `.jsonl`.

### CsvExporter (`Services/CsvExporter.cs`)

- Implements `IHealthDataExporter` and `IDataExporter`.
- Writes one CSV file per data type (sleep, heart rate, SpO2, steps) using `CsvWriter` with `InvariantCulture` and UTF-8.
- Column selection is case-insensitive. Columns are controlled by the export options. The date column uses `options.DateFormat`.
- Partial file `CsvExporter.Streaming.cs` adds streaming writes.

### ExportManifestWriter (`Exporters/ExportManifestWriter.cs`)

Writes and verifies `manifest.json` next to the exported files.

- Options: `WriteIndented = true` and default naming (PascalCase).
- `WriteAsync(collection, outputDirectory, exportedFilePaths, ct)` builds an `ExportManifest` and writes it. It computes SHA-256 and size for each file.
- `VerifyAsync(...)` reads the manifest back and compares each entry with the file on disk. Mismatches are returned as `ExportManifestMismatch` (for example, `SHA-256 mismatch: expected ..., found ...`).
- Manifest model (`Exporters/ExportManifest.cs`): `SchemaVersion` (currently `1`), `ToolVersion`, `ExportedAtUtc`, `TimeRangeStartUtc`, `TimeRangeEndUtc`, `RecordCountsByDataType`, `Files` (list of `ExportManifestFileEntry` with `FileName`, `Sha256`, `SizeBytes`, `LineCount`), `TotalRecordCount`.

## Converters and utilities

### FhirConverter (`Services/FhirConverter.cs`)

Converts records to FHIR R4 resources, returned as `Dictionary<string, object>`:

- `ConvertHeartRate`, `ConvertSpO2`, `ConvertSteps` take a record and a patient reference (for example `"Patient/123"`).
- `ConvertToBundle` wraps resources in a Bundle.
- `ToJson(resource)` serializes with `WriteIndented = true` and `WhenWritingNull`.

### JsonUtility (`Utilities/JsonUtility.cs`)

Static helpers around `System.Text.Json`. Default options: `CamelCase` and `WriteIndented = true`.

- `ParseJsonToDynamic(json)` returns `object?`.
- `SerializeToJson<T>(obj)` and `DeserializeFromJson<T>(json)`.
- `PrettyPrint(json)` and `Minify(json)`.
- `IsValidJson(json)`.
- `MergeJson(json1, json2)`.
- `GetValueByPath(json, path)` supports array indexes such as `items[0].name`.
- `ValidateJsonStructure(json, requiredFields)`.

Note that `ParseJsonToDynamic`, `SerializeToJson`, `DeserializeFromJson`, and `PrettyPrint` use `DefaultOptions`, but `MergeJson` and `Minify` build their own options.

### CsvUtility (`Utilities/CsvUtility.cs`)

Static helpers for CSV files:

- `ParseCsvFileAsync(path)` returns rows as `List<Dictionary<string, string>>`.
- `ParseCsvLine(line)` and `EscapeCsvField(value)`.
- `ValidateCsvStructure(path, expectedHeaders)`, `CountRowsAsync(path)`, `MergeCsvFilesAsync(...)`.
- `CsvToJsonAsync(path)` parses CSV and serializes the rows with `WriteIndented = true` and default naming.
- `GetCsvStatisticsAsync(path)` returns `CsvStatistics`.

### DataTransformationUtility (`Utilities/DataTransformationUtility.cs`)

Clones a `HealthDataRecord` by serializing it with `System.Text.Json` (using the concrete runtime type) and deserializing it back. Public property changes that are not JSON-round-trippable will be lost in the clone.

## Network serialization

### HttpHealthDataClient (`Services/HttpHealthDataClient.cs`)

- Options: `PropertyNamingPolicy = CamelCase`, set in the constructor.
- `FetchHealthDataAsync` deserializes into `List<HealthDataRecord>`.
- `UploadHealthDataAsync` serializes the payload and sends it as `application/json` (UTF-8).
- `GetDeviceInfoAsync` deserializes into `Dictionary<string, object>`.

### WebhookService (`Integration/WebhookService.cs`)

`TriggerWebhooksAsync(eventType, payload)` wraps the payload in a `WebhookRequest` and serializes it with the default `JsonSerializer.Serialize(request)` call (no explicit options). Only active webhooks whose `EventType` matches (case-insensitive) are sent.

## Reports and comparisons

- `ReportGenerationService` serializes report payloads (health summary, daily, weekly, trend reports) with a local `System.Text.Json.JsonSerializerOptions` built inside the method.
- `DataComparisonService` serializes `DataComparisonResult` with a local options object.
- `ExportService` builds `JsonSerializerOptions` per call for whole-file JSON (`WriteJsonFileAsync`) and per-record JSON / JSON Lines output. It also has CSV record types (`SleepCsvRecord`, `HeartRateCsvRecord`, `StepsCsvRecord`, `HeartRateWithZonesCsvRecord`).

## Known inconsistencies

- Property naming differs by component. `JsonFormatter`, `JsonUtility`, `HttpHealthDataClient` use camelCase. `JsonLinesFormatter`, `JsonLinesExporter`, `ExportManifestWriter`, `FhirConverter` and `WebhookService` do not set a naming policy (PascalCase output). Check the consumer before relying on a specific name.
- Options objects are duplicated across files. Changing the behavior of one JSON output does not change the others.
- `WebhookService` and `ExportService` build options inline or use defaults. Keep this in mind when changing output encoding or naming.

## Adding a new serializer

1. Put the type in the folder that matches its role (`Formatters/` for `IDataFormatter` implementations, `Exporters/` for file writers that produce manifests, `Utilities/` for static helpers).
2. Keep `JsonSerializerOptions` in a `private static readonly` field. Reuse the options for both write and read paths of the same format.
3. Use `CultureInfo.InvariantCulture` for numbers and dates. For CSV, route output through `CsvUtility` or `CsvFormatter` so injection rules apply.
4. Register `IDataFormatter` implementations in `FormatterFactory.CreateDefault` if they should be available by name or extension.
5. Add a row to the overview table in this file.
