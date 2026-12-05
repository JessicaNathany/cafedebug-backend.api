using cafedebug_backend.domain.Podcasts;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Domain.Podcasts;

public class CategoryTests
{
    [Theory]
    [InlineData("  Dev Ops  ", "dev-ops")]
    [InlineData("Café & C#  ", "cafe-c")]
    public void Create_WhenNameNeedsNormalization_GeneratesFilterableKey(string name, string expected)
    {
        // Act
        var category = new Category(name);

        // Assert
        category.Key.ShouldBe(expected);
    }

    [Fact]
    public void Update_WhenNameChanges_PreservesCategoryKey()
    {
        // Arrange
        var category = new Category("Dev Ops");

        // Act
        category.Update("Engineering");

        // Assert
        category.Key.ShouldBe("dev-ops");
    }
}
