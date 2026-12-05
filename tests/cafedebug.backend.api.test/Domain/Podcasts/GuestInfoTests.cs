using cafedebug_backend.domain.Podcasts;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Domain.Podcasts;

public class GuestInfoTests
{
    [Fact]
    public void Create_WhenNameAndAvatarProvided_ReturnsGuestInfoWithTrimmedProperties()
    {
        // Act
        var result = GuestInfo.Create("  Martin Fowler  ", "  https://example.com/avatar.jpg  ");

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.Name.ShouldBe("Martin Fowler");
        result.Value.AvatarUrl.ShouldBe("https://example.com/avatar.jpg");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WhenAvatarIsWhitespaceOrEmpty_NormalizesAvatarUrlToNull(string? avatarUrl)
    {
        // Act
        var result = GuestInfo.Create("Kent Beck", avatarUrl);

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldNotBeNull();
        result.Value.Name.ShouldBe("Kent Beck");
        result.Value.AvatarUrl.ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WhenNameIsNullOrWhitespace_ReturnsSuccessWithNull(string? name)
    {
        // Act
        var result = GuestInfo.Create(name, "https://example.com/avatar.jpg");

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeNull();
    }

    [Fact]
    public void Create_WhenNameExceedsMaxLength_ReturnsInvalidGuestNameError()
    {
        // Arrange
        var longName = new string('a', 151);

        // Act
        var result = GuestInfo.Create(longName, "https://example.com/avatar.jpg");

        // Assert
        result.IsFailure.ShouldBeTrue();
    }
}
