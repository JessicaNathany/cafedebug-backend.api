using cafedebug_backend.domain.Podcasts;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Domain.Podcasts;

public class GuestTests
{
    [Theory]
    [InlineData("https://github.com/ana/repo", null, null)]
    [InlineData("http://github.com/ana", null, null)]
    [InlineData("https://github.com.example.org/ana", null, null)]
    [InlineData("https://github.com/settings", null, null)]
    [InlineData(null, "https://linkedin.com/posts/ana", null)]
    [InlineData(null, "https://linkedin.com/in/ana/posts", null)]
    [InlineData(null, "https://linkedin.com/in/", null)]
    [InlineData(null, "https://example.com/in/ana", null)]
    [InlineData(null, null, "file:///tmp/photo.png")]
    [InlineData(null, null, "/relative/path")]
    public void Create_WithInvalidProfileLink_RejectsProfile(string? github, string? linkedIn, string? photo)
    {
        Guest.Create(new GuestProfile("Ana", photo, GitHubUrl: github, LinkedInUrl: linkedIn))
            .IsFailure.ShouldBeTrue();
    }

    [Theory]
    [InlineData("https://media.licdn.com/dms/image/id?e=42&sig=abc")]
    [InlineData("http://localhost:9000/uploads/ana")]
    public void Create_WithProfileLinks_PreservesDirectPhotoUrl(string photo)
    {
        var result = Guest.Create(new GuestProfile("Ana", photo, GitHubUrl: "https://www.github.com/ana-dev/",
            LinkedInUrl: "https://br.linkedin.com/in/ana-silva/"));
        result.Value.ProfilePhotoUrl.ShouldBe(photo);
    }

    [Fact]
    public void Create_AtTrimmedLimits_AcceptsEveryFieldAndRejectsOneExtraCharacter()
    {
        var profile = new GuestProfile(
            Name: new string('a', 150), Company: new string('b', 150), JobTitle: new string('c', 100),
            ShortDescription: new string('d', 1000),
            ProfilePhotoUrl: "https://example.com/photo?size=".PadRight(2000, 'x'),
            LinkedInUrl: "https://www.linkedin.com/in/ana?source=".PadRight(500, 'x'),
            GitHubUrl: "https://github.com/ana?source=".PadRight(500, 'x'));
        var padded = profile with { Name = $" {profile.Name} ", ProfilePhotoUrl = $" {profile.ProfilePhotoUrl} " };

        var saved = Guest.Create(padded).Value;

        saved.Name.ShouldBe(profile.Name);
        saved.ProfilePhotoUrl.ShouldBe(profile.ProfilePhotoUrl);
        saved.LinkedInUrl.ShouldBe(profile.LinkedInUrl);
        saved.GitHubUrl.ShouldBe(profile.GitHubUrl);
        foreach (var invalid in new[]
        {
            profile with { Name = profile.Name + "x" },
            profile with { JobTitle = profile.JobTitle + "x" },
            profile with { Company = profile.Company + "x" },
            profile with { ShortDescription = profile.ShortDescription + "x" },
            profile with { ProfilePhotoUrl = profile.ProfilePhotoUrl + "x" },
            profile with { LinkedInUrl = profile.LinkedInUrl + "x" },
            profile with { GitHubUrl = profile.GitHubUrl + "x" }
        })
            Guest.Create(invalid).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public void Create_WithNameOnly_StartsActiveAtVersionOne()
    {
        var guest = Guest.Create(new GuestProfile(" Ana Silva ", Company: "   ")).Value;

        guest.Name.ShouldBe("Ana Silva");
        guest.Company.ShouldBeNull();
        guest.IsRetired.ShouldBeFalse();
        guest.Version.ShouldBe(1L);
        Guest.Create(new GuestProfile("   ")).IsFailure.ShouldBeTrue();
    }
}
