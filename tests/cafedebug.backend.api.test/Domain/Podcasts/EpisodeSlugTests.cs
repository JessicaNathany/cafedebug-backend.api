using cafedebug_backend.domain.Podcasts;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Domain.Podcasts;

public class EpisodeSlugTests
{
    [Theory]
    [InlineData("episode-1")]
    [InlineData("clean-architecture-in-dotnet")]
    [InlineData("podcast-100-special-edition")]
    [InlineData("a")]
    [InlineData("ep-2026-launch")]
    public void Create_WhenValidKebabCase_ReturnsSuccess(string value)
    {
        // Act
        var result = EpisodeSlug.Create(value);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.Value.ShouldBe(value);
        result.Value.ToString().ShouldBe(value);
        string stringValue = result.Value;
        stringValue.ShouldBe(value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WhenEmptyOrWhitespace_ReturnsInvalidSlugError(string? value)
    {
        // Act
        var result = EpisodeSlug.Create(value);

        // Assert
        result.IsFailure.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Episode-1")]
    [InlineData("EPISODE")]
    [InlineData("invalid_slug")]
    [InlineData("slug with spaces")]
    [InlineData("slug--double-dash")]
    [InlineData("-leading-dash")]
    [InlineData("trailing-dash-")]
    [InlineData("slug@special!")]
    public void Create_WhenContainsUppercaseOrSpecialChars_ReturnsInvalidSlugError(string value)
    {
        // Act
        var result = EpisodeSlug.Create(value);

        // Assert
        result.IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Create_WhenExceedsMaxLength_ReturnsInvalidSlugError()
    {
        // Arrange
        var longSlug = new string('a', 151);

        // Act
        var result = EpisodeSlug.Create(longSlug);

        // Assert
        result.IsFailure.ShouldBeTrue();
    }

    [Theory]
    [InlineData("123")]
    [InlineData("2026")]
    [InlineData("2147483648")]
    [InlineData("0")]
    public void Create_WhenPurelyNumeric_ReturnsInvalidSlugError(string value)
    {
        // Act
        var result = EpisodeSlug.Create(value);

        // Assert
        result.IsFailure.ShouldBeTrue();
    }
}
