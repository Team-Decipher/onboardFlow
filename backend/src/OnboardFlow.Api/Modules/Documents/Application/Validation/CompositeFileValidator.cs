using System;
using System.Collections.Generic;

namespace OnboardFlow.Api.Modules.Documents.Application.Validation;

/// <summary>
/// Runs a sequence of <see cref="IFileValidator"/> instances and stops at the first validation failure.
/// </summary>
public sealed class CompositeFileValidator : IFileValidator
{
    private readonly IReadOnlyList<IFileValidator> _validators;

    public CompositeFileValidator(params IFileValidator[] validators)
    {
        ArgumentNullException.ThrowIfNull(validators);
        _validators = validators;
    }

    public FileValidationResult Validate(FileUploadInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);

        foreach (var validator in _validators)
        {
            var result = validator.Validate(file);
            if (!result.IsValid)
            {
                return result;
            }
        }

        return FileValidationResult.Success();
    }
}
