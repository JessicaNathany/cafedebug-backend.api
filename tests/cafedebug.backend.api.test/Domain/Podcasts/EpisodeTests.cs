using System;
using System.Collections.Generic;
using cafedebug_backend.domain.Podcasts;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Domain.Podcasts;

public class EpisodeTests
{
    [Fact]
    public void ReplaceGuests_ReportsAllInvalidPositionsAndKeepsPreviousOrder()
    {
        var episode = CreateTestEpisode();
        var panel = new Dictionary<int, bool> { [3] = false, [4] = false, [5] = true };
        episode.ReplaceGuests([4, 3], panel).IsSuccess.ShouldBeTrue();

        var invalid = episode.ReplaceGuests([4, 4, 999, 5, 5], panel);

        invalid.Error.ShouldBeOfType<GuestAssignmentError>().Fields.Keys
            .ShouldBe(new[] { "guestIds[1]", "guestIds[2]", "guestIds[3]", "guestIds[4]" });
        episode.Appearances.Select(a => a.GuestId).ShouldBe(new[] { 4, 3 });
        episode.Appearances.Select(a => a.DisplayOrder).ShouldBe(new[] { 0, 1 });
    }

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

        // Act
        episode.UpdateMetadata(slug, "https://audio.cafedebug.com/updated.mp3", 1800);

        // Assert
        episode.Slug.ShouldBe("updated-slug");
        episode.AudioUrl.ShouldBe("https://audio.cafedebug.com/updated.mp3");
        episode.DurationSeconds.ShouldBe(1800);
        episode.UpdatedAt.ShouldNotBeNull();
    }

    [Fact]
    public void UpdateMetadata_WhenSlugIsNull_ThrowsArgumentNullException()
    {
        // Arrange
        var episode = CreateTestEpisode();

        // Act & Assert
        Should.Throw<ArgumentNullException>(() =>
            episode.UpdateMetadata(null!, "https://audio.cafedebug.com/audio.mp3", 1800));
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
            episode.UpdateMetadata(slug, "https://audio.cafedebug.com/audio.mp3", duration));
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
