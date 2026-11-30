using System;
using Microsoft.Extensions.Options;

namespace OnboardFlow.Api.Modules.Documents.Application.Validation;

/// <summary>
/// Validates that an uploaded document does not exceed the configured <see cref="DocumentsOptions.MaxFileSizeBytes"/> limit (US-22).
/// </summary>
public sealed class FileSizeValidator : IFileValidator
{
    public const string FileTooLargeErrorCode = "file_too_large";

    private readonly long _maxFileSizeBytes;

    public FileSizeValidator(IOptions<DocumentsOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _maxFileSizeBytes = options.Value.MaxFileSizeBytes;
    }

    public FileValidationResult Validate(FileUploadInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        var actualLength = file.Content is { CanSeek: true }
            ? Math.Max(file.Length, file.Content.Length)
            : file.Length;

        if (actualLength > _maxFileSizeBytes)
        {
            return FileValidationResult.Fail(
                FileTooLargeErrorCode,
                $"File size exceeds the maximum allowed limit of {FormatLimit(_maxFileSizeBytes)}.");
        }

        return FileValidationResult.Success();
    }

    internal static string FormatLimit(long maxBytes)
    {
        const long bytesPerMb = 1024L * 1024L;
        if (maxBytes % bytesPerMb == 0)
        {
            return $"{maxBytes / bytesPerMb} MB";
        }

        return $"{maxBytes / (double)bytesPerMb:0.##} MB";
    }
}
