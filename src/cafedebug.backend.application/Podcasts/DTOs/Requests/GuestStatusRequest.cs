using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace cafedebug.backend.application.Podcasts.DTOs.Requests;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GuestStatusRequest
{
    [Required]
    public long Version { get; init; }
    [Required]
    public bool? IsRetired { get; init; }
}
