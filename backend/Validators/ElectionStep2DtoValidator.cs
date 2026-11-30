using Backend.Enumerations;
using Backend.DTOs.Setup;
using FluentValidation;

namespace Backend.Validators;

/// <summary>
/// Validator for ElectionStep2Dto that enforces second step election setup requirements.
/// Validates election GUID, number to elect, election type, and election mode.
/// </summary>
public class ElectionStep2DtoValidator : AbstractValidator<ElectionStep2Dto>
{
    /// <summary>
    /// Initializes a new instance of the ElectionStep2DtoValidator with validation rules.
    /// </summary>
    public ElectionStep2DtoValidator()
    {
        RuleFor(x => x.ElectionGuid)
            .NotEmpty().WithMessage("Election GUID is required");

        RuleFor(x => x.NumberToElect)
            .NotNull().WithMessage("Number to elect is required")
            .GreaterThan(0).WithMessage("Number to elect must be greater than 0")
            .LessThanOrEqualTo(100).WithMessage("Number to elect must not exceed 100");

        RuleFor(x => x.ElectionType)
            .NotNull().WithMessage("Election type is required")
            .IsInEnum()
            .WithMessage($"Election type must be one of: {string.Join(", ", ElectionTypeEnum.AllCodes)}");

        RuleFor(x => x.ElectionMode)
            .NotNull().WithMessage("Election mode is required")
            .IsInEnum()
            .WithMessage($"Election mode must be one of: {string.Join(", ", ElectionModeEnum.All.Select(m => $"{m.Code} ({m.Description})"))}");
    }
}



