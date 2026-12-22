using cafedebug.backend.application.Podcasts.DTOs.Requests;

namespace cafedebug.backend.api.integration.test.Fixtures;

internal static class PodcastTestData
{
    public static UpdateEpisodeRequest EpisodeEdit(int categoryId = 1) => new()
    {
        Version = 1, Title = "Panel", CategoryId = categoryId, Description = "Panel description",
        ShortDescription = "Interview summary", Number = 10, Status = "published",
        PublishedAt = DateTime.UnixEpoch, Url = "https://example.com/episode", ImageUrl = "https://example.com/photo.jpg",
        AudioUrl = "https://example.com/audio.mp3", DurationSeconds = 42
    };
}
