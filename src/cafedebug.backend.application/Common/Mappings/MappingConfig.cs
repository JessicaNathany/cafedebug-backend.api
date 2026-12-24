using cafedebug.backend.application.Accounts.DTOs.Response;
using cafedebug.backend.application.Banners.DTOs.Responses;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug_backend.domain.Accounts;
using cafedebug_backend.domain.Accounts.Tokens;
using cafedebug_backend.domain.Banners;
using cafedebug_backend.domain.Podcasts;

namespace cafedebug.backend.application.Common.Mappings;
public static class MappingConfig
{
    public static BannerResponse ToBanner(this Banner banner)
    {
        return new BannerResponse
        {
            Id = banner.Id,
            Name = banner.Name,
            UrlImage = banner.UrlImage,
            Url = banner.Url,
            StartDate = banner.StartDate.ToString("yyyy-MM-dd"),
            EndDate = banner.EndDate.ToString("yyyy-MM-dd"),
            UpdateDate = banner.UpdatedAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? string.Empty,
            Active = banner.Active.ToString(),
            Order = banner.Order
        };
    }
    
    public static EpisodeResponse ToEpisode(this Episode episode, IEnumerable<Guest>? guests = null)
    {
        return new EpisodeResponse
        {
            Id = episode.Id,
            Version = episode.Version,
            Guests = (guests ?? []).Select(g => new GuestSummary(g.Id, g.Name, g.ProfilePhotoUrl,
                g.JobTitle, g.Company, g.IsRetired)).ToList(),
            Title = episode.Title,
            Description = episode.Description,
            ShortDescription = episode.ShortDescription,
            Url = episode.Url,
            ImageUrl = episode.ImageUrl,
            Tags = episode.Tags,
            PublishedAt = episode.PublishedAt,
            UpdatedAt = episode.UpdatedAt,
            CreatedAt = episode.CreatedAt,
            Status = episode.Status,
            Slug = episode.Slug,
            DurationSeconds = episode.DurationSeconds,
            AudioUrl = episode.AudioUrl,
            Number = episode.Number,
            Category = episode.Category.ToCategory(),
            Views = episode.Views,
            Likes = episode.Likes
        };
    }

    public static PublicEpisodeItemResponse ToPublicEpisodeItem(this Episode episode, IEnumerable<Guest> guests)
    {
        return new PublicEpisodeItemResponse
        {
            Slug = episode.Slug,
            Number = episode.Number,
            Title = episode.Title,
            ShortDescription = episode.ShortDescription,
            PublishedAt = episode.PublishedAt.ToString("yyyy-MM-dd"),
            DurationSeconds = episode.DurationSeconds,
            AudioUrl = episode.AudioUrl,
            Url = episode.Url,
            ImageUrl = episode.ImageUrl,
            Category = episode.Category.ToPublicCategory(),
            Guests = guests.Select(g => new PublicGuestSummary(g.Id, g.Name, g.ProfilePhotoUrl)).ToList()
        };
    }

    public static PublicEpisodeDetailResponse ToPublicEpisodeDetail(this Episode episode, IEnumerable<Guest> guests)
    {
        return new PublicEpisodeDetailResponse
        {
            Slug = episode.Slug,
            Number = episode.Number,
            Title = episode.Title,
            Description = episode.Description,
            ShortDescription = episode.ShortDescription,
            Url = episode.Url,
            ImageUrl = episode.ImageUrl,
            AudioUrl = episode.AudioUrl,
            DurationSeconds = episode.DurationSeconds,
            PublishedAt = episode.PublishedAt.ToString("yyyy-MM-dd"),
            Tags = episode.Tags,
            Category = episode.Category.ToPublicCategory(),
            Guests = guests.Select(g => new PublicGuestDetail(g.Id, g.Name, g.ProfilePhotoUrl, g.JobTitle,
                g.Company, g.LinkedInUrl, g.GitHubUrl, g.ShortDescription)).ToList()
        };
    }

    private static PublicCategoryResponse ToPublicCategory(this Category? category) =>
        new(category?.Key ?? string.Empty, category?.Name ?? string.Empty);

    public static CategoryResponse? ToCategory(this Category? category)
    {
        if (category == null)
            return null;
        
        return new CategoryResponse
        {
            Id = category.Id,
            Name = category.Name,
            CreatedAt = category.CreatedAt,
            UpdatedAt = category.UpdatedAt
        };
    }

    public static UserAdminResponse ToUserAdmin(this UserAdmin user)
    {
        return new UserAdminResponse
        {
            Id = user.Id,
            CreatedDate = user.CreatedAt,
            Name = user.Name,
            Email = user.Email,
            HashedPassword = user.HashedPassword,
            LastUpdate = user.UpdatedAt
        };
    }

    public static JWTTokenResponse? ToToken(this JWTToken? token)
    {
        if (token == null)
            return null;

        return new JWTTokenResponse
        {
            AccessToken = token.AccessToken,
            TokenType = token.TokenType,
            ExpiresIn = token.ExpiresIn,
            RefreshToken = new RefreshTokenResponse
            {
                Token = token.RefreshToken.Token,
                ExpirationDate = token.RefreshToken.ExpirationDate
            }
        };
    }
}
