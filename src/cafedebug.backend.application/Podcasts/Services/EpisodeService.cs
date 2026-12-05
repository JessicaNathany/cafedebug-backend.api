using cafedebug.backend.application.Common.Mappings;
using cafedebug.backend.application.Common.Pagination;
using cafedebug.backend.application.Common.Validations;
using cafedebug.backend.application.Podcasts.DTOs.Requests;
using cafedebug.backend.application.Podcasts.DTOs.Responses;
using cafedebug.backend.application.Podcasts.Interfaces.Episodes;
using cafedebug.backend.application.Common.Interfaces;
using cafedebug_backend.domain.Podcasts;
using cafedebug_backend.domain.Podcasts.Errors;
using cafedebug_backend.domain.Podcasts.Repositories;
using cafedebug_backend.domain.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace cafedebug.backend.application.Podcasts.Services;

/// <summary>
/// Service responsible for managing episodes, including creation, updating, deletion, and retrieval operations.
/// </summary>
public class EpisodeService(
    IEpisodeRepository episodeRepository,
    ICategoryRepository categoryRepository,
    ICacheService cacheService,
    TimeProvider timeProvider,
    IServiceScopeFactory serviceScopeFactory)
    : IEpisodeService
{
    internal const string CacheTag = "episodes";
    private static readonly TimeSpan DefaultCacheDuration = TimeSpan.FromMinutes(10);

    public async Task<Result<EpisodeResponse>> CreateAsync(EpisodeRequest request)
    {
        var episode = request.ToEpisode(timeProvider);

        var exists = await episodeRepository.AnyAsync(e => e.Title == episode.Title);

        if (exists)
            return Result.Failure<EpisodeResponse>(EpisodeError.AlreadyExists(request.Title));

        var category = await categoryRepository.GetByIdAsync(episode.CategoryId);
        if (category is null)
            return Result.Failure<EpisodeResponse>(CategoryError.NotFound(request.CategoryId));
        
        var metadata = await ApplyMetadataAsync(episode, request);
        if (metadata.IsFailure)
            return Result.Failure<EpisodeResponse>(metadata.Error);

        episode.SetCategory(category);

        await episodeRepository.SaveAsync(episode);
        await cacheService.RemoveByTagAsync(CacheTag);

        var response = episode.ToEpisode();
        return Result.Success(response);
    }

    public async Task<Result<EpisodeResponse>> UpdateAsync(int id, EpisodeRequest request)
    {
        var episode = await episodeRepository.GetByIdAsync(id);
        if (episode is null)
            return Result.Failure<EpisodeResponse>(EpisodeError.NotFound(id));

        var category = await categoryRepository.GetByIdAsync(request.CategoryId);
        if (category is null)
            return Result.Failure<EpisodeResponse>(CategoryError.NotFound(request.CategoryId));

        var metadata = await ApplyMetadataAsync(episode, request);
        if (metadata.IsFailure)
            return Result.Failure<EpisodeResponse>(metadata.Error);

        episode.Update(
            request.Title,
            request.Description,
            request.ShortDescription,
            request.Url,
            request.ImageUrl,
            request.Tags,
            request.PublishedAt,
            request.Status,
            request.Number,
            request.CategoryId,
            timeProvider);

        episode.SetCategory(category);
        
        await episodeRepository.UpdateAsync(episode);
        await cacheService.RemoveByTagAsync(CacheTag);

        var response = episode.ToEpisode();
        return Result.Success(response);
    }

    private async Task<Result> ApplyMetadataAsync(Episode episode, EpisodeRequest request)
    {
        var audioUrl = request.AudioUrl?.Trim() ?? episode.AudioUrl;
        if (!FluentValidationExtensions.IsValidHttpUrl(audioUrl))
            return Result.Failure(EpisodeError.InvalidAudioUrl());

        var duration = request.DurationSeconds ?? episode.DurationSeconds;
        if (duration <= 0)
            return Result.Failure(EpisodeError.InvalidDuration("Duration must be greater than zero."));

        var slug = request.Slug ?? episode.Slug;
        var canonicalSlug = slug.Length == 0 && request.Slug is null
            ? Result.Success(EpisodeSlug.FromTitle(request.Title, request.Number))
            : EpisodeSlug.Create(slug);

        if (canonicalSlug.IsFailure)
            return Result.Failure(canonicalSlug.Error);

        var slugValue = canonicalSlug.Value.Value;
        if (slugValue != episode.Slug && await episodeRepository.AnyAsync(e => e.Slug == slugValue && e.Id != episode.Id))
            return Result.Failure(EpisodeError.DuplicateSlug(slugValue));

        var guest = request.Guest is null
            ? Result.Success(episode.Guest)
            : GuestInfo.Create(request.Guest.Name, request.Guest.AvatarUrl);
        if (guest.IsFailure)
            return Result.Failure(guest.Error);

        episode.UpdateMetadata(canonicalSlug.Value, audioUrl, duration, guest.Value);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(int id)
    {
        var episode = await episodeRepository.GetByIdAsync(id);
        if (episode is null)
            return Result.Failure<Episode>(EpisodeError.NotFound(id));

        await episodeRepository.DeleteAsync(episode);
        await cacheService.RemoveByTagAsync(CacheTag);

        return Result.Success();
    }

    public async Task<Result<PagedResult<EpisodeResponse>>> GetAllAsync(PageRequest request)
    {
        var episodes = await episodeRepository.GetPageList(request.Search, request.Page, request.PageSize, request.SortBy, request.Descending);
        return episodes.MapToPagedResult(e => e.ToEpisode());
    }

    public async Task<Result<EpisodeResponse>> GetByIdAsync(int id)
    {
        var episode = await episodeRepository.GetByIdAsync(id);
        if (episode is null)
            return Result.Failure<EpisodeResponse>(EpisodeError.NotFound(id));

        var response = episode.ToEpisode();
        
        return Result.Success(response);
    }

    public async Task<Result<PublicEpisodeListResponse>> GetPublicEpisodesAsync(
        PublicEpisodePageRequest request,
        CancellationToken cancellationToken = default)
    {
        var category = request.Category?.Trim().ToLowerInvariant() ?? string.Empty;
        var search = request.Search?.Trim().ToLowerInvariant() ?? string.Empty;
        var sortBy = request.SortBy?.Trim().ToLowerInvariant() ?? "publishedat";
        var cacheKey = $"public_episodes_{category}_{search}_{request.Page}_{request.PageSize}_{sortBy}_{request.Descending}";

        var response = await cacheService.GetOrCreateAsync(
            cacheKey,
            async ct =>
            {
                var (episodes, totalCount) = await episodeRepository.GetPublicEpisodesAsync(
                    request.Category,
                    request.Search,
                    request.Page,
                    request.PageSize,
                    request.SortBy,
                    request.Descending,
                    ct);

                var items = episodes.Select(e => e.ToPublicEpisodeItem()).ToList();
                var pageCount = totalCount > 0 ? (int)Math.Ceiling(totalCount / (double)request.PageSize) : 0;

                return new PublicEpisodeListResponse
                {
                    Items = items,
                    Page = request.Page,
                    PageSize = request.PageSize,
                    PageCount = pageCount,
                    TotalCount = totalCount
                };
            },
            DefaultCacheDuration,
            [CacheTag],
            cancellationToken);

        return Result.Success(response!);
    }

    public async Task<Result<string>> GetPublicEpisodeSlugByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var episode = await episodeRepository.GetPublicByIdAsync(id, cancellationToken);
        var slug = EpisodeSlug.Create(episode?.Slug);

        return slug.IsSuccess
            ? Result.Success(slug.Value.Value)
            : Result.Failure<string>(EpisodeError.NotFound(id));
    }

    public async Task<Result<PublicEpisodeDetailResponse>> GetPublicEpisodeBySlugAsync(
        string slug,
        CancellationToken cancellationToken = default)
    {
        var canonicalSlug = EpisodeSlug.Create(slug?.ToLowerInvariant());
        if (canonicalSlug.IsFailure)
            return Result.Failure<PublicEpisodeDetailResponse>(EpisodeError.NotFoundBySlug(slug ?? string.Empty));

        var normalizedSlug = canonicalSlug.Value.Value;
        var cacheKey = $"public_episode_slug_{normalizedSlug}";

        var response = await cacheService.GetOrCreateIfFoundAsync(
            cacheKey,
            async ct =>
            {
                // A shared lookup can outlive the request that started it.
                await using var scope = serviceScopeFactory.CreateAsyncScope();
                var repository = scope.ServiceProvider.GetRequiredService<IEpisodeRepository>();
                var episode = await repository.GetBySlugAsync(normalizedSlug, ct);
                return episode?.ToPublicEpisodeDetail();
            },
            DefaultCacheDuration,
            [CacheTag],
            cancellationToken);

        return response is null
            ? Result.Failure<PublicEpisodeDetailResponse>(EpisodeError.NotFoundBySlug(normalizedSlug))
            : Result.Success(response);
    }
}
