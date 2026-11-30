using System;
using System.Collections.Generic;
using System.Linq;
using OnboardFlow.Api.Modules.Documents.Application.DTOs;

namespace OnboardFlow.Api.Modules.Documents.Application.Validation;

/// <summary>
/// Describes a single allowed upload document format and its validation rules.
/// </summary>
public sealed record AllowedFileFormat(
    string Name,
    IReadOnlyList<string> Extensions,
    IReadOnlyList<string> MimeTypes,
    IReadOnlyList<byte[]> MagicSignatures);

/// <summary>
/// Single source of truth for allowed upload file types, extensions, MIME types, and file signatures (US-21).
/// </summary>
public static class FileValidationPolicy
{
    public static readonly IReadOnlyList<AllowedFileFormat> AllowedFormats = new AllowedFileFormat[]
    {
        new(
            "PDF",
            new[] { ".pdf" },
            new[] { "application/pdf" },
            new[]
            {
                // %PDF-
                new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }
            }),
        new(
            "DOCX",
            new[] { ".docx" },
            new[] { "application/vnd.openxmlformats-officedocument.wordprocessingml.document" },
            new[]
            {
                // ZIP local file header (OpenXML container): PK\x03\x04
                new byte[] { 0x50, 0x4B, 0x03, 0x04 }
            }),
        new(
            "JPG",
            new[] { ".jpg", ".jpeg" },
            new[] { "image/jpeg" },
            new[]
            {
                // JPEG SOI + marker prefix
                new byte[] { 0xFF, 0xD8, 0xFF }
            }),
        new(
            "PNG",
            new[] { ".png" },
            new[] { "image/png" },
            new[]
            {
                // PNG signature: \x89PNG\r\n\x1A\n
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }
            })
    };

    public static string AllowedFormatsSummary { get; } =
        string.Join(", ", AllowedFormats.Select(f => f.Name));

    public static IReadOnlyList<string> AllAllowedExtensions { get; } =
        AllowedFormats.SelectMany(f => f.Extensions).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public static IReadOnlyList<string> AllAllowedMimeTypes { get; } =
        AllowedFormats.SelectMany(f => f.MimeTypes).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public static int MaxSignatureLength { get; } =
        AllowedFormats.SelectMany(f => f.MagicSignatures).Max(sig => sig.Length);

    public static bool TryGetByExtension(string? extension, out AllowedFileFormat? format)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            format = null;
            return false;
        }

        var normalized = extension.Trim();
        foreach (var candidate in AllowedFormats)
        {
            if (candidate.Extensions.Any(ext => string.Equals(ext, normalized, StringComparison.OrdinalIgnoreCase)))
            {
                format = candidate;
                return true;
            }
        }

        format = null;
        return false;
    }

    public static string NormalizeContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return string.Empty;
        }

        var semicolonIndex = contentType.IndexOf(';');
        var mediaType = semicolonIndex >= 0 ? contentType[..semicolonIndex] : contentType;
        return mediaType.Trim().ToLowerInvariant();
    }

    public static bool IsMimeTypeAllowedForFormat(AllowedFileFormat format, string? contentType)
    {
        ArgumentNullException.ThrowIfNull(format);

        var normalized = NormalizeContentType(contentType);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        return format.MimeTypes.Any(mime => string.Equals(mime, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static bool MatchesSignature(AllowedFileFormat format, ReadOnlySpan<byte> headerBytes)
    {
        ArgumentNullException.ThrowIfNull(format);

        if (format.MagicSignatures.Count == 0)
        {
            return true;
        }

        foreach (var signature in format.MagicSignatures)
        {
            if (headerBytes.Length >= signature.Length &&
                headerBytes[..signature.Length].SequenceEqual(signature))
            {
                return true;
            }
        }

        return false;
    }

    public static AllowedFileTypesPolicyDto ToPolicyDto() =>
        new(
            AllowedFormatsSummary,
            AllowedFormats.Select(f => new AllowedFileFormatDto(f.Name, f.Extensions, f.MimeTypes)).ToArray());
}
