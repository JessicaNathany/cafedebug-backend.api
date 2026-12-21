using cafedebug_backend.domain.Errors;
using cafedebug_backend.domain.Shared.Errors;

namespace cafedebug_backend.domain.Podcasts;

public sealed class GuestAppearance
{
    private GuestAppearance() { }

    internal GuestAppearance(int episodeId, int guestId, int displayOrder)
    {
        EpisodeId = episodeId;
        GuestId = guestId;
        DisplayOrder = displayOrder;
    }

    public int EpisodeId { get; private set; }
    public int GuestId { get; private set; }
    public int DisplayOrder { get; private set; }
}

public sealed class GuestAssignmentError(Dictionary<string, string[]> fields)
    : Error(ErrorType.ValidationError, "Correct the guest assignments before saving.")
{
    public Dictionary<string, string[]> Fields { get; } = fields;
}
