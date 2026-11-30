using Backend.DTOs.Setup;
using Backend.Enumerations;
using Backend.Validators;

namespace Backend.Tests.UnitTests.Validators;

public class ElectionStep2DtoValidatorTests
{
    private readonly ElectionStep2DtoValidator _validator = new();

    [Fact]
    public void MissingChoices_Fail()
    {
        var result = _validator.Validate(new ElectionStep2Dto
        {
            ElectionGuid = Guid.NewGuid()
        });

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ElectionStep2Dto.NumberToElect)
            && e.ErrorMessage == "Number to elect is required");
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ElectionStep2Dto.ElectionType)
            && e.ErrorMessage == "Election type is required");
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ElectionStep2Dto.ElectionMode)
            && e.ErrorMessage == "Election mode is required");
    }

    [Fact]
    public void ZeroToElect_Fails()
    {
        var dto = Valid();
        dto.NumberToElect = 0;

        var result = _validator.Validate(dto);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(ElectionStep2Dto.NumberToElect));
    }

    [Fact]
    public void ChosenTypeNumberAndMode_Pass()
    {
        var result = _validator.Validate(Valid());

        Assert.True(result.IsValid);
    }

    private static ElectionStep2Dto Valid() => new()
    {
        ElectionGuid = Guid.NewGuid(),
        NumberToElect = 9,
        ElectionType = ElectionTypeCode.Con,
        ElectionMode = ElectionModeCode.T
    };
}
