using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.Validators.Episodes;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Application.Podcasts.Validators;

public class PublicEpisodePageRequestValidatorTests
{
    private readonly PublicEpisodePageRequestValidator _validator = new();

    [Fact]
    public void Validate_WhenValidDefaultParameters_PassesValidation()
    {
        // Arrange
        var request = new PublicEpisodePageRequest
        {
            Page = 1,
            PageSize = 6,
            SortBy = "publishedAt",
            Descending = true
        };

        // Act
        var result = _validator.Validate(request);

        // Assert
        result.IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_WhenPageIsZeroOrNegative_FailsValidation(int invalidPage)
    {
        // Arrange
        var request = new PublicEpisodePageRequest { Page = invalidPage };

        // Act
        var result = _validator.Validate(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(PublicEpisodePageRequest.Page));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(51)]
    [InlineData(100)]
    public void Validate_WhenPageSizeOutOfRange_FailsValidation(int invalidPageSize)
    {
        // Arrange
        var request = new PublicEpisodePageRequest { PageSize = invalidPageSize };

        // Act
        var result = _validator.Validate(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(PublicEpisodePageRequest.PageSize));
    }

    [Theory]
    [InlineData("invalid_column")]
    [InlineData("views")]
    [InlineData("likes")]
    public void Validate_WhenSortByIsUnwhitelisted_FailsValidation(string invalidSortBy)
    {
        // Arrange
        var request = new PublicEpisodePageRequest { SortBy = invalidSortBy };

        // Act
        var result = _validator.Validate(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(PublicEpisodePageRequest.SortBy));
    }

    [Theory]
    [InlineData("carreira")]
    [InlineData("ia-dados")]
    [InlineData("backend-10")]
    public void Validate_WhenCategoryIsValidSlug_PassesValidation(string validCategory)
    {
        // Arrange
        var request = new PublicEpisodePageRequest { Category = validCategory };

        // Act
        var result = _validator.Validate(request);

        // Assert
        result.IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Invalid Category!")]
    [InlineData("carreira/geral")]
    [InlineData("ia_dados")]
    [InlineData("Tecnologia")]
    [InlineData("backend\n")]
    public void Validate_WhenCategoryIsNotALowercaseSlug_FailsValidation(string category)
    {
        // Arrange
        var request = new PublicEpisodePageRequest { Category = category };

        // Act
        var result = _validator.Validate(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == nameof(PublicEpisodePageRequest.Category));
    }

    [Theory]
    [InlineData(50, true)]
    [InlineData(51, false)]
    public void Validate_WhenCategoryLengthIsAtOrAboveLimit_EnforcesLimit(int length, bool isValid)
    {
        // Arrange
        var request = new PublicEpisodePageRequest { Category = new string('a', length) };

        // Act
        var result = _validator.Validate(request);

        // Assert
        result.IsValid.ShouldBe(isValid);
        result.Errors.Any(e => e.PropertyName == nameof(PublicEpisodePageRequest.Category)).ShouldBe(!isValid);
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Validate_WhenSearchLengthIsAtOrAboveLimit_EnforcesLimit(int length, bool isValid)
    {
        // Arrange
        var request = new PublicEpisodePageRequest { Search = new string('á', length) };

        // Act
        var result = _validator.Validate(request);

        // Assert
        result.IsValid.ShouldBe(isValid);
        result.Errors.Any(e => e.PropertyName == nameof(PublicEpisodePageRequest.Search)).ShouldBe(!isValid);
    }
}
