using cafedebug.backend.application.Common.Mappings;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug_backend.domain.Podcasts;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Application.Common.Mappings;

public class MappingConfigTests
{
    private static Episode CreateSampleEpisode()
    {
        var episode = new Episode(
            "Episode 42: Clean Architecture",
            "Full episode description and show notes",
            "Short summary of episode 42",
            "https://cafedebug.com/episodes/42",
            "https://cafedebug.com/images/ep42.jpg",
            new List<string> { "architecture", "csharp" },
            new DateTime(2026, 5, 10, 14, 0, 0, DateTimeKind.Utc),
            EpisodeStatus.Published,
            42,
            1,
            false
        );

        var slug = EpisodeSlug.Create("clean-architecture-ep42").Value;
        episode.UpdateMetadata(slug, "https://omny.fm/shows/caf-debug-seu-podcast-de-tecnologia/202-desenvolvedores-como-maestros-quem-est-conduzindo-o-software-na-era-da-ia");
        episode.SetCategory(new Category("Architecture", "architecture"));

        return episode;
    }

    [Fact]
    public void ToPublicEpisodeDetail_WhenValidEpisode_MapsAllDetailFields()
    {
        // Arrange
        var episode = CreateSampleEpisode();
        var guest = Guest.Create(new("Robert Martin", "https://avatar.url/bob.png")).Value;

        // Act
        var detail = episode.ToPublicEpisodeDetail([guest]);

        // Assert
        detail.ShouldNotBeNull();
        detail.Slug.ShouldBe("clean-architecture-ep42");
        detail.Number.ShouldBe(42);
        detail.Title.ShouldBe("Episode 42: Clean Architecture");
        detail.Description.ShouldBe("Full episode description and show notes");
        detail.ShortDescription.ShouldBe("Short summary of episode 42");
        detail.Url.ShouldBe("https://omny.fm/shows/caf-debug-seu-podcast-de-tecnologia/202-desenvolvedores-como-maestros-quem-est-conduzindo-o-software-na-era-da-ia");
        detail.ImageUrl.ShouldBe("https://cafedebug.com/images/ep42.jpg");
        detail.PublishedAt.ShouldBe("2026-05-10");
        detail.Tags.ShouldBe(new List<string> { "architecture", "csharp" });
        detail.IsEnglish.ShouldBeFalse();
        detail.Category.ShouldNotBeNull();
        detail.Category.Key.ShouldBe("architecture");
        detail.Category.Name.ShouldBe("Architecture");
        detail.Guests.Single().ShouldNotBeNull();
        detail.Guests.Single().Name.ShouldBe("Robert Martin");
        detail.Guests.Single().ProfilePhotoUrl.ShouldBe("https://avatar.url/bob.png");
    }

    [Fact]
    public void ToPublicEpisodeItem_WhenValidEpisode_MapsItemFieldsWithSharedGuestResponse()
    {
        // Arrange
        var episode = CreateSampleEpisode();
        var guest = Guest.Create(new("Robert Martin", "https://avatar.url/bob.png")).Value;

        // Act
        var item = episode.ToPublicEpisodeItem([guest]);

        // Assert
        item.ShouldNotBeNull();
        item.Slug.ShouldBe("clean-architecture-ep42");
        item.Number.ShouldBe(42);
        item.Title.ShouldBe("Episode 42: Clean Architecture");
        item.ShortDescription.ShouldBe("Short summary of episode 42");
        item.PublishedAt.ShouldBe("2026-05-10");
        item.Url.ShouldBe("https://omny.fm/shows/caf-debug-seu-podcast-de-tecnologia/202-desenvolvedores-como-maestros-quem-est-conduzindo-o-software-na-era-da-ia");
        item.ImageUrl.ShouldBe("https://cafedebug.com/images/ep42.jpg");
        item.IsEnglish.ShouldBeFalse();
        item.Category.Key.ShouldBe("architecture");
        item.Guests.Single().ShouldNotBeNull();
        item.Guests.Single().ShouldBeOfType<PublicGuestSummary>();
        item.Guests.Single().Name.ShouldBe("Robert Martin");
    }
}
