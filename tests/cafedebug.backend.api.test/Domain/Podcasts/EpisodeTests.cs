using System;
using System.Collections.Generic;
using cafedebug_backend.domain.Podcasts;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Domain.Podcasts;

public class EpisodeTests
{
    private static Episode CreateTestEpisode()
    {
        return new Episode(
            "Episode Title",
            "Episode Description",
            "Short Description",
            "https://cafedebug.com/episodes/1",
            "https://cafedebug.com/images/ep1.jpg",
            new List<string> { "dotnet", "csharp" },
            DateTime.UtcNow,
            EpisodeStatus.Published,
            1,
            10
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    public void SetDuration_WhenDurationIsZeroOrNegative_ThrowsArgumentOutOfRangeException(int duration)
    {
        // Arrange
        var episode = CreateTestEpisode();

        // Act & Assert
        Should.Throw<ArgumentOutOfRangeException>(() => episode.SetDuration(duration));
    }

    [Fact]
    public void SetDuration_WhenValidDurationProvided_SetsDurationAndUpdatesTimestamp()
    {
        // Arrange
        var episode = CreateTestEpisode();

        // Act
        episode.SetDuration(3600);

        // Assert
        episode.DurationSeconds.ShouldBe(3600);
        episode.UpdatedAt.ShouldNotBeNull();
    }

    [Fact]
    public void SetSlug_WhenValidSlugProvided_SetsSlugAndUpdatesTimestamp()
    {
        // Arrange
        var episode = CreateTestEpisode();
        var slug = EpisodeSlug.Create("episode-one").Value;

        // Act
        episode.SetSlug(slug);

        // Assert
        episode.Slug.ShouldBe("episode-one");
        episode.UpdatedAt.ShouldNotBeNull();
    }

    [Fact]
    public void SetSlug_WhenNullProvided_ThrowsArgumentNullException()
    {
        // Arrange
        var episode = CreateTestEpisode();

        // Act & Assert
        Should.Throw<ArgumentNullException>(() => episode.SetSlug(null!));
    }

    [Fact]
    public void SetGuest_WhenGuestProvided_SetsGuestAndUpdatesTimestamp()
    {
        // Arrange
        var episode = CreateTestEpisode();
        var guest = GuestInfo.Create("Uncle Bob", "https://avatar.url").Value;

        // Act
        episode.SetGuest(guest);

        // Assert
        episode.Guest.ShouldBe(guest);
        episode.UpdatedAt.ShouldNotBeNull();
    }

    [Fact]
    public void SetAudioUrl_WhenAudioUrlProvided_SetsAudioUrlAndUpdatesTimestamp()
    {
        // Arrange
        var episode = CreateTestEpisode();

        // Act
        episode.SetAudioUrl("https://audio.cafedebug.com/ep1.mp3");

        // Assert
        episode.AudioUrl.ShouldBe("https://audio.cafedebug.com/ep1.mp3");
        episode.UpdatedAt.ShouldNotBeNull();
    }

    [Fact]
    public void UpdateMetadata_WhenValidInputsProvided_UpdatesAllFieldsAndTimestamp()
    {
        // Arrange
        var episode = CreateTestEpisode();
        var slug = EpisodeSlug.Create("updated-slug").Value;
        var guest = GuestInfo.Create("Martin Fowler", "https://avatar.url/mf").Value;

        // Act
        episode.UpdateMetadata(slug, "https://audio.cafedebug.com/updated.mp3", 1800, guest);

        // Assert
        episode.Slug.ShouldBe("updated-slug");
        episode.AudioUrl.ShouldBe("https://audio.cafedebug.com/updated.mp3");
        episode.DurationSeconds.ShouldBe(1800);
        episode.Guest.ShouldBe(guest);
        episode.UpdatedAt.ShouldNotBeNull();
    }

    [Fact]
    public void UpdateMetadata_WhenSlugIsNull_ThrowsArgumentNullException()
    {
        // Arrange
        var episode = CreateTestEpisode();

        // Act & Assert
        Should.Throw<ArgumentNullException>(() =>
            episode.UpdateMetadata(null!, "https://audio.cafedebug.com/audio.mp3", 1800, null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void UpdateMetadata_WhenDurationIsZeroOrNegative_ThrowsArgumentOutOfRangeException(int duration)
    {
        // Arrange
        var episode = CreateTestEpisode();
        var slug = EpisodeSlug.Create("some-slug").Value;

        // Act & Assert
        Should.Throw<ArgumentOutOfRangeException>(() =>
            episode.UpdateMetadata(slug, "https://audio.cafedebug.com/audio.mp3", duration, null));
    }

    [Fact]
    public void Constructor_WhenPublishedAtIsUnspecifiedKind_NormalizesToUtcKind()
    {
        // Arrange
        var unspecifiedTime = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Unspecified);

        // Act
        var episode = new Episode(
            "Title", "Desc", "Short", "https://url", "https://img",
            new List<string>(), unspecifiedTime, EpisodeStatus.Published, 1, 10);

        // Assert
        episode.PublishedAt.Kind.ShouldBe(DateTimeKind.Utc);
        episode.PublishedAt.Year.ShouldBe(2026);
    }

    [Fact]
    public void Constructor_WhenPublishedAtIsLocalKind_NormalizesToUtc()
    {
        // Arrange
        var localTime = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Local);

        // Act
        var episode = new Episode(
            "Title", "Desc", "Short", "https://url", "https://img",
            new List<string>(), localTime, EpisodeStatus.Published, 1, 10);

        // Assert
        episode.PublishedAt.Kind.ShouldBe(DateTimeKind.Utc);
        episode.PublishedAt.ShouldBe(localTime.ToUniversalTime());
    }

    [Fact]
    public void Update_WhenPublishedAtIsUnspecifiedKind_NormalizesToUtcKind()
    {
        // Arrange
        var episode = CreateTestEpisode();
        var unspecifiedTime = new DateTime(2026, 8, 1, 15, 30, 0, DateTimeKind.Unspecified);

        // Act
        episode.Update("New Title", "New Desc", "New Short", "https://new-url", "https://new-img",
            new List<string>(), unspecifiedTime, EpisodeStatus.Published, 2, 10);

        // Assert
        episode.PublishedAt.Kind.ShouldBe(DateTimeKind.Utc);
        episode.PublishedAt.Year.ShouldBe(2026);
    }
}
