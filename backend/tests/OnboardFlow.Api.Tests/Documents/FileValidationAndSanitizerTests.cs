using System.IO;
using System.Text;
using OnboardFlow.Api.Modules.Documents.Application.Validation;

namespace OnboardFlow.Api.Tests.Documents;

public class FileValidationAndSanitizerTests
{
    public static TheoryData<string, string, byte[]> ValidFileCases => new()
    {
        { "statement.pdf", "application/pdf", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37 } },
        { "STATEMENT.PDF", "APPLICATION/PDF; charset=utf-8", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34 } },
        { "contract.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00 } },
        { "CONTRACT.DOCX", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00 } },
        { "passport.jpg", "image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 } },
        { "PASSPORT.JPG", "image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE1 } },
        { "id-front.jpeg", "image/jpeg", new byte[] { 0xFF, 0xD8, 0xFF, 0xDB } },
        { "scan.png", "image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 } },
        { "SCAN.PNG", "IMAGE/PNG", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A } }
    };

    [Theory]
    [InlineData("../../x.pdf", "x.pdf")]
    [InlineData("/etc/passwd", "passwd")]
    [InlineData(@"C:\Users\client\Desktop\bank-statement.pdf", "bank-statement.pdf")]
    [InlineData("my\0file\nname\r\t.pdf", "myfilename.pdf")]
    [InlineData("   ", "document")]
    [InlineData(null, "document")]
    [InlineData("..", "document")]
    public void Sanitize_ExtractsLastSegmentAndStripsControlCharacters(string? input, string expected)
    {
        var result = FileNameSanitizer.Sanitize(input);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void Sanitize_TruncatesVeryLongNamesTo255Characters_PreservingExtension()
    {
        var longBase = new string('a', 300);
        var input = $"{longBase}.pdf";

        var result = FileNameSanitizer.Sanitize(input);

        Assert.Equal(255, result.Length);
        Assert.EndsWith(".pdf", result);
    }

    [Fact]
    public void PassThroughFileValidator_AcceptsAnyFile()
    {
        var validator = new PassThroughFileValidator();
        using var stream = new MemoryStream(new byte[] { 1, 2, 3 });
        var info = new FileUploadInfo("test.bin", "application/octet-stream", 3, stream);

        var result = validator.Validate(info);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorCode);
        Assert.Null(result.ErrorMessage);
    }

    [Theory]
    [MemberData(nameof(ValidFileCases))]
    public void FileTypeValidator_AllowsSupportedTypes_AndRestoresStreamPosition(
        string fileName,
        string contentType,
        byte[] content)
    {
        var validator = new FileTypeValidator();
        using var stream = new MemoryStream(content);
        var info = new FileUploadInfo(fileName, contentType, content.Length, stream);

        var result = validator.Validate(info);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorCode);
        Assert.Null(result.ErrorMessage);
        Assert.Equal(0, stream.Position);
    }

    [Theory]
    [InlineData("malware.exe", "application/octet-stream")]
    [InlineData("archive.zip", "application/zip")]
    [InlineData("export.csv", "text/csv")]
    [InlineData("notes.txt", "text/plain")]
    [InlineData("script.sh", "application/x-sh")]
    [InlineData("noextension", "application/pdf")]
    public void FileTypeValidator_RejectsDisallowedExtensions_WithClearMessage(
        string fileName,
        string contentType)
    {
        var validator = new FileTypeValidator();
        using var stream = new MemoryStream(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D });
        var info = new FileUploadInfo(fileName, contentType, stream.Length, stream);

        var result = validator.Validate(info);

        Assert.False(result.IsValid);
        Assert.Equal(FileTypeValidator.UnsupportedFileTypeErrorCode, result.ErrorCode);
        Assert.Contains(FileValidationPolicy.AllowedFormatsSummary, result.ErrorMessage);
    }

    [Theory]
    [InlineData("statement.pdf", "text/plain")]
    [InlineData("statement.pdf", "application/octet-stream")]
    [InlineData("contract.docx", "application/zip")]
    [InlineData("photo.jpg", "image/png")]
    [InlineData("scan.png", "image/jpeg")]
    public void FileTypeValidator_RejectsMismatchedContentType(string fileName, string contentType)
    {
        var validator = new FileTypeValidator();
        using var stream = new MemoryStream(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D });
        var info = new FileUploadInfo(fileName, contentType, stream.Length, stream);

        var result = validator.Validate(info);

        Assert.False(result.IsValid);
        Assert.Equal(FileTypeValidator.UnsupportedFileTypeErrorCode, result.ErrorCode);
        Assert.Contains(FileValidationPolicy.AllowedFormatsSummary, result.ErrorMessage);
    }

    [Theory]
    [InlineData("spoofed.pdf", "application/pdf", new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03 })]
    [InlineData("spoofed.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D })]
    [InlineData("spoofed.jpg", "image/jpeg", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })]
    [InlineData("spoofed.png", "image/png", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 })]
    [InlineData("truncated.pdf", "application/pdf", new byte[] { 0x25, 0x50 })]
    public void FileTypeValidator_RejectsInvalidOrSpoofedSignature(
        string fileName,
        string contentType,
        byte[] bytes)
    {
        var validator = new FileTypeValidator();
        using var stream = new MemoryStream(bytes);
        var info = new FileUploadInfo(fileName, contentType, bytes.Length, stream);

        var result = validator.Validate(info);

        Assert.False(result.IsValid);
        Assert.Equal(FileTypeValidator.UnsupportedFileTypeErrorCode, result.ErrorCode);
        Assert.Contains(FileValidationPolicy.AllowedFormatsSummary, result.ErrorMessage);
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public void FileValidationPolicy_ToPolicyDto_ExposesExpectedFormats()
    {
        var dto = FileValidationPolicy.ToPolicyDto();

        Assert.Equal("PDF, DOCX, JPG, PNG", dto.Summary);
        Assert.Equal(4, dto.Formats.Count);
        Assert.Contains(dto.Formats, f => f.Name == "PDF" && f.Extensions.Contains(".pdf"));
        Assert.Contains(dto.Formats, f => f.Name == "DOCX" && f.Extensions.Contains(".docx"));
        Assert.Contains(dto.Formats, f => f.Name == "JPG" && f.Extensions.Contains(".jpg") && f.Extensions.Contains(".jpeg"));
        Assert.Contains(dto.Formats, f => f.Name == "PNG" && f.Extensions.Contains(".png"));
    }
}
