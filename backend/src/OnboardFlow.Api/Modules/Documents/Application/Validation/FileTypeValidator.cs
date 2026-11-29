using System;
using System.IO;
using OnboardFlow.Api.Modules.Documents.Application.Validation;

namespace OnboardFlow.Api.Modules.Documents.Application.Validation;

/// <summary>
/// Validates uploaded document files against <see cref="FileValidationPolicy"/>:
/// checks extension, Content-Type/MIME type, and file header magic bytes (US-21).
/// </summary>
public sealed class FileTypeValidator : IFileValidator
{
    public const string UnsupportedFileTypeErrorCode = "unsupported_file_type";

    public FileValidationResult Validate(FileUploadInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        var extension = Path.GetExtension(file.FileName)?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(extension))
        {
            return FileValidationResult.Fail(
                UnsupportedFileTypeErrorCode,
                $"File must include a supported extension. Allowed file types are: {FileValidationPolicy.AllowedFormatsSummary}.");
        }

        if (!FileValidationPolicy.TryGetByExtension(extension, out var format) || format is null)
        {
            return FileValidationResult.Fail(
                UnsupportedFileTypeErrorCode,
                $"File extension '{extension.ToLowerInvariant()}' is not supported. Allowed file types are: {FileValidationPolicy.AllowedFormatsSummary}.");
        }

        var normalizedContentType = FileValidationPolicy.NormalizeContentType(file.ContentType);
        if (!FileValidationPolicy.IsMimeTypeAllowedForFormat(format, normalizedContentType))
        {
            var reportedType = string.IsNullOrEmpty(normalizedContentType) ? "unknown" : normalizedContentType;
            return FileValidationResult.Fail(
                UnsupportedFileTypeErrorCode,
                $"Content type '{reportedType}' is not valid for {format.Name} files ({extension.ToLowerInvariant()}). Allowed file types are: {FileValidationPolicy.AllowedFormatsSummary}.");
        }

        if (file.Content is null)
        {
            return FileValidationResult.Fail(
                UnsupportedFileTypeErrorCode,
                $"File content could not be verified. Allowed file types are: {FileValidationPolicy.AllowedFormatsSummary}.");
        }

        if (file.Content.CanSeek)
        {
            var headerBytes = ReadHeaderBytes(file.Content, FileValidationPolicy.MaxSignatureLength);
            if (!FileValidationPolicy.MatchesSignature(format, headerBytes))
            {
                return FileValidationResult.Fail(
                    UnsupportedFileTypeErrorCode,
                    $"File content does not match a valid {format.Name} file signature. Allowed file types are: {FileValidationPolicy.AllowedFormatsSummary}.");
            }
        }

        return FileValidationResult.Success();
    }

    private static ReadOnlySpan<byte> ReadHeaderBytes(Stream stream, int maxBytes)
    {
        var originalPosition = stream.Position;
        var buffer = new byte[maxBytes];
        var totalRead = 0;

        try
        {
            while (totalRead < maxBytes)
            {
                var read = stream.Read(buffer, totalRead, maxBytes - totalRead);
                if (read == 0)
                {
                    break;
                }
                totalRead += read;
            }
        }
        finally
        {
            stream.Position = originalPosition;
        }

        return buffer.AsSpan(0, totalRead);
    }
}
