namespace BiUM.Specialized.Services.DynamicApi;

public sealed class DynamicApiDiagnostic
{
    public const string ErrorSeverity = "error";
    public const string WarningSeverity = "warning";

    public required string Severity { get; init; }

    public required string Code { get; init; }

    public required string Message { get; init; }

    public int StartLine { get; init; }

    public int StartColumn { get; init; }

    public int EndLine { get; init; }

    public int EndColumn { get; init; }

    public override string ToString() =>
        StartLine > 0
            ? $"({StartLine},{StartColumn}): {Severity} {Code}: {Message}"
            : $"{Severity} {Code}: {Message}";
}