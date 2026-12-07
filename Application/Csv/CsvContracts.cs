namespace StudentManagement.Application.Csv;

/// <summary>
/// ISP &amp; LSP contract mapping a domain/DTO record to and from RFC-4180 CSV fields.
/// </summary>
public interface ICsvRecordMapper<T>
{
    string[] Headers { get; }
    string[] FormatRow(T item);
    bool TryParseRow(string[] fields, int rowNumber, out T? item, out string? error);
}

public sealed record CsvRowParseResult<T>(int RowNumber, bool Succeeded, T? Value, string? Error);

/// <summary>
/// Streaming CSV engine designed for large datasets (O(1) memory per row via StreamReader/StreamWriter &amp; IAsyncEnumerable).
/// </summary>
public interface ICsvStreamEngine
{
    IAsyncEnumerable<CsvRowParseResult<T>> ReadStreamAsync<T>(
        Stream input,
        ICsvRecordMapper<T> mapper,
        CancellationToken cancellationToken = default);

    Task<long> WriteStreamAsync<T>(
        Stream output,
        IAsyncEnumerable<T> records,
        ICsvRecordMapper<T> mapper,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Behavioural Pattern (Strategy) + OCP/LSP: encapsulates streaming CSV export and batch import for a specific dataset.
/// </summary>
public interface ICsvDatasetStrategy
{
    string DatasetKey { get; }
    string DisplayName { get; }
    string Description { get; }
    bool SupportsImport { get; }
    string ExportFileName { get; }
    string[] TemplateHeaders { get; }
    string[] SampleRow { get; }

    Task<long> ExportToStreamAsync(Stream output, CancellationToken cancellationToken = default);
    Task<CsvImportReport> ImportFromStreamAsync(Stream input, CancellationToken cancellationToken = default);
}

/// <summary>
/// Creational Pattern (Factory Method): resolves the concrete CSV dataset strategy by key.
/// </summary>
public interface ICsvDatasetStrategyFactory
{
    ICsvDatasetStrategy Resolve(string datasetKey);
    IReadOnlyList<ICsvDatasetStrategy> GetAll();
}

public sealed record CsvImportReport(
    string DatasetKey,
    string DisplayName,
    long TotalRowsRead,
    long InsertedCount,
    long UpdatedCount,
    long SkippedCount,
    long ErrorCount,
    long ElapsedMilliseconds,
    IReadOnlyList<string> SampleErrors)
{
    public bool Succeeded => ErrorCount == 0 || InsertedCount + UpdatedCount > 0;
}

/// <summary>
/// Creational Pattern (Builder): constructs a memory-bounded CsvImportReport for large dataset batch imports.
/// </summary>
public sealed class CsvImportReportBuilder(string datasetKey, string displayName, int maxSampleErrors = 40)
{
    private long _totalRowsRead;
    private long _insertedCount;
    private long _updatedCount;
    private long _skippedCount;
    private long _errorCount;
    private long _elapsedMs;
    private readonly List<string> _sampleErrors = [];

    public CsvImportReportBuilder IncrementRead() { _totalRowsRead++; return this; }
    public CsvImportReportBuilder IncrementInserted() { _insertedCount++; return this; }
    public CsvImportReportBuilder IncrementUpdated() { _updatedCount++; return this; }
    public CsvImportReportBuilder IncrementSkipped() { _skippedCount++; return this; }

    public CsvImportReportBuilder AddError(int rowNumber, string message)
    {
        _errorCount++;
        if (_sampleErrors.Count < maxSampleErrors)
        {
            _sampleErrors.Add($"Dòng {rowNumber}: {message}");
        }
        return this;
    }

    public CsvImportReportBuilder WithElapsedMilliseconds(long elapsedMs)
    {
        _elapsedMs = elapsedMs;
        return this;
    }

    public CsvImportReport Build() => new(
        datasetKey,
        displayName,
        _totalRowsRead,
        _insertedCount,
        _updatedCount,
        _skippedCount,
        _errorCount,
        _elapsedMs,
        _sampleErrors.AsReadOnly());
}

public sealed record StudentCsvRecord(
    string StudentCode,
    string FullName,
    string Email,
    string? PhoneNumber,
    DateOnly EnrolledOn,
    string Status);

public sealed record CourseCsvRecord(
    string CourseCode,
    string Name,
    int Credits,
    string? FacultyName,
    int SemesterNo,
    string? Description);

public sealed record GradeCsvRecord(
    string TermName,
    string SectionCode,
    string CourseCode,
    string CourseName,
    string StudentCode,
    string StudentName,
    string AssessmentName,
    int Weight,
    double Score,
    string State);
