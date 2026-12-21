using cafedebug_backend.domain.Shared;
using static cafedebug_backend.domain.Podcasts.EpisodeStatus;

namespace cafedebug_backend.domain.Podcasts;

public class Episode : Entity
{
    private TimeProvider _timeProvider = TimeProvider.System;

    public string Title { get; private set; }
    public string Description { get; private set; }
    public string ShortDescription { get; private set; }
    public string Url { get; private set; }
    public string ImageUrl { get; private set; }
    public IReadOnlyCollection<string>? Tags { get; private set; }
    public DateTime PublishedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    
    public EpisodeStatus Status
    {
        get => field == Draft || field == Archived
            ? field
            : PublishedAt <= _timeProvider.GetUtcNow().UtcDateTime ? Published : Scheduled;
        private set;
    }

    public string Slug { get; private set; } = string.Empty;
    public int DurationSeconds { get; private set; }
    public string AudioUrl { get; private set; } = string.Empty;

    public int Number { get; private set; }
    public int CategoryId { get; private set; }
    public Category Category { get; private set; }
    public long Views { get; private set; }
    public long Likes { get; private set; }
    public long Version { get; private set; } = 1;

    private readonly List<GuestAppearance> _appearances = [];
    public IReadOnlyList<GuestAppearance> Appearances => _appearances.AsReadOnly();

    public Result ReplaceGuests(IReadOnlyList<int> ids, IReadOnlyDictionary<int, bool> retirementById)
    {
        var existing = _appearances.Select(a => a.GuestId).ToHashSet();
        var seen = new HashSet<int>();
        var errors = new Dictionary<string, string[]>();
        for (var index = 0; index < ids.Count; index++)
        {
            var id = ids[index];
            var messages = new List<string>();
            if (!seen.Add(id))
                messages.Add("This guest is already credited on the episode.");
            if (!retirementById.TryGetValue(id, out var retired))
                messages.Add("Choose an existing guest.");
            else if (retired && !existing.Contains(id))
                messages.Add("Reactivate this guest before assigning them.");
            if (messages.Count > 0)
                errors[$"guestIds[{index}]"] = messages.ToArray();
        }

        if (errors.Count > 0)
            return Result.Failure(new GuestAssignmentError(errors));

        _appearances.Clear();
        _appearances.AddRange(ids.Select((id, order) => new GuestAppearance(Id, id, order)));
        return Result.Success();
    }

    // EF Core will use this constructor 
    private Episode() { }
    public Episode(
        string title,
        string description,
        string shortDescription,
        string url,
        string imageUrl,
        List<string>? tags,
        DateTime publishedAt,
        EpisodeStatus status,
        int number,
        int categoryId,
        TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        Title = title;
        Description = description;
        ShortDescription = shortDescription;
        Url = url;
        ImageUrl = imageUrl;
        Tags = tags?.AsReadOnly();
        PublishedAt = NormalizeUtc(publishedAt);
        Status = status;
        Number = number;
        CategoryId = categoryId;
        Views = 0;
        Likes = 0;
        CreatedAt = _timeProvider.GetLocalNow().DateTime;
    }

    public void Update(
        string title,
        string description,
        string shortDescription,
        string url,
        string imageUrl,
        List<string>? tags,
        DateTime publishedAt,
        EpisodeStatus status,
        int number,
        int categoryId,
        TimeProvider? timeProvider = null)
    {
       _timeProvider = timeProvider ?? TimeProvider.System;
       Title = title;
       Description = description;
       ShortDescription = shortDescription;
       Url = url;
       ImageUrl = imageUrl;
       Tags = tags?.AsReadOnly();
       PublishedAt = NormalizeUtc(publishedAt);
       UpdatedAt = _timeProvider.GetLocalNow().DateTime;
       Version++;
       Status = status;
       Number = number;
       CategoryId = categoryId;
    }

    public void UpdateMetadata(EpisodeSlug slug, string audioUrl, int durationSeconds)
    {
        ArgumentNullException.ThrowIfNull(slug);
        if (durationSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationSeconds), "Duration must be greater than zero.");

        Slug = slug.Value;
        AudioUrl = audioUrl ?? string.Empty;
        DurationSeconds = durationSeconds;
        UpdatedAt = _timeProvider.GetLocalNow().DateTime;
    }

    private static DateTime NormalizeUtc(DateTime dt) =>
        dt.Kind switch
        {
            DateTimeKind.Local => dt.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(dt, DateTimeKind.Utc),
            _ => dt
        };

    public void SetCategory(Category category)
    {
        Category = category;
    }

    public void SetDuration(int durationSeconds)
    {
        if (durationSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationSeconds), "Duration must be greater than zero.");

        DurationSeconds = durationSeconds;
        UpdatedAt = _timeProvider.GetLocalNow().DateTime;
    }

    public void SetSlug(EpisodeSlug slug)
    {
        ArgumentNullException.ThrowIfNull(slug);
        Slug = slug.Value;
        UpdatedAt = _timeProvider.GetLocalNow().DateTime;
    }

    public void SetAudioUrl(string audioUrl)
    {
        AudioUrl = audioUrl ?? string.Empty;
        UpdatedAt = _timeProvider.GetLocalNow().DateTime;
    }
}
