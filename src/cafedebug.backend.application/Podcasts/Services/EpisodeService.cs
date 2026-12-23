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
using Microsoft.Extensions.Logging;

namespace cafedebug.backend.application.Podcasts.Services;

/// <summary>
/// Service responsible for managing episodes, including creation, updating, deletion, and retrieval operations.
/// </summary>
public class EpisodeService(
    IEpisodeRepository episodeRepository,
    ICategoryRepository categoryRepository,
    ICacheService cacheService,
    TimeProvider timeProvider,
    IServiceScopeFactory serviceScopeFactory,
    ILogger<EpisodeService> logger)
    : IEpisodeService
{
    private static readonly TimeSpan DefaultCacheDuration = TimeSpan.FromMinutes(10);

    public async Task<Result<EpisodeResponse>> CreateAsync(EpisodeRequest request)
    {
        var saved = request.GuestIds is { Length: > 0 } ids
            ? await episodeRepository.SavePanelAsync(null, ids, () => PrepareCreateAsync(request))
            : await PrepareCreateAsync(request);
        if (saved.IsFailure)
            return Result.Failure<EpisodeResponse>(saved.Error);

        if (request.GuestIds is not { Length: > 0 })
            await episodeRepository.SaveAsync(saved.Value);

        await EpisodeCache.InvalidateAfterCommitAsync(cacheService, logger);
        return await AdminResponseAsync(saved.Value);
    }

    private async Task<Result<Episode>> PrepareCreateAsync(EpisodeRequest request)
    {
        var episode = request.ToEpisode(timeProvider);

        var exists = await episodeRepository.AnyAsync(e => e.Title == episode.Title);

        if (exists)
            return Result.Failure<Episode>(EpisodeError.AlreadyExists(request.Title));

        var category = await categoryRepository.GetByIdAsync(episode.CategoryId);
        if (category is null)
            return Result.Failure<Episode>(CategoryError.NotFound(request.CategoryId));

        if (request.AudioUrl is null)
            return Result.Failure<Episode>(EpisodeError.InvalidAudioUrl());
        if (request.DurationSeconds is null)
            return Result.Failure<Episode>(EpisodeError.InvalidDuration("Duration must be greater than zero."));

        var metadata = await ApplyMetadataAsync(episode, request);
        if (metadata.IsFailure)
            return Result.Failure<Episode>(metadata.Error);

        episode.SetCategory(category);
        return episode;
    }

    public async Task<Result<EpisodeResponse>> UpdateAsync(int id, UpdateEpisodeRequest request)
    {
        var prepared = request.GuestIds is { } ids
            ? await episodeRepository.SavePanelAsync(id, ids, () => PrepareEditAsync(id, request))
            : await PrepareEditAsync(id, request);
        if (prepared.IsFailure)
            return Result.Failure<EpisodeResponse>(prepared.Error);

        if (request.GuestIds == null)
        {
            var saved = await episodeRepository.SaveEditAsync(prepared.Value);
            if (saved.IsFailure)
                return Result.Failure<EpisodeResponse>(saved.Error);
        }

        await EpisodeCache.InvalidateAfterCommitAsync(cacheService, logger);
        return await AdminResponseAsync(prepared.Value);
    }

    private async Task<Result<Episode>> PrepareEditAsync(int id, UpdateEpisodeRequest request)
    {
        var episode = await episodeRepository.GetByIdAsync(id);
        if (episode is null)
            return Result.Failure<Episode>(EpisodeError.NotFound(id));

        if (episode.Version != request.Version)
            return Result.Failure<Episode>(EpisodeError.VersionConflict(episode.Version));

        var category = await categoryRepository.GetByIdAsync(request.CategoryId);
        if (category is null)
            return Result.Failure<Episode>(CategoryError.NotFound(request.CategoryId));

        var metadata = await ApplyMetadataAsync(episode, request);
        if (metadata.IsFailure)
            return Result.Failure<Episode>(metadata.Error);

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
        return episode;
    }

    private async Task<EpisodeResponse> AdminResponseAsync(Episode episode)
    {
        var panels = await episodeRepository.GetPanelsAsync([episode.Id]);
        return episode.ToEpisode(panels?[episode.Id]);
    }

    private async Task<Result> ApplyMetadataAsync(Episode episode, EpisodeRequest request)
    {
        var audioUrl = request.AudioUrl?.Trim() ?? episode.AudioUrl;
        if (audioUrl is not null && !FluentValidationExtensions.IsValidHttpUrl(audioUrl))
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

        episode.UpdateMetadata(canonicalSlug.Value, audioUrl, duration);
        return Result.Success();
    }

    public async Task<Result> DeleteAsync(int id, long version)
    {
        var episode = await episodeRepository.GetByIdAsync(id);
        if (episode is null)
            return Result.Failure<Episode>(EpisodeError.NotFound(id));

        if (episode.Version != version)
            return Result.Failure(EpisodeError.VersionConflict(episode.Version));

        var deleted = await episodeRepository.RemoveEpisodeAsync(episode);
        if (deleted.IsFailure)
            return deleted;

        await EpisodeCache.InvalidateAfterCommitAsync(cacheService, logger);

        return Result.Success();
    }

    public async Task<Result<PagedResult<EpisodeResponse>>> GetAllAsync(AdminEpisodePageRequest request)
    {
        var episodes = await episodeRepository.GetPageList(request.Search, request.Page, request.PageSize,
            request.SortBy, request.Descending, request.GuestId);
        var panels = await episodeRepository.GetPanelsAsync(episodes.Select(e => e.Id).ToArray());
        return episodes.MapToPagedResult(e => e.ToEpisode(panels?[e.Id]));
    }

    public async Task<Result<EpisodeResponse>> GetByIdAsync(int id)
    {
        var episode = await episodeRepository.GetByIdAsync(id);
        if (episode is null)
            return Result.Failure<EpisodeResponse>(EpisodeError.NotFound(id));

        var response = await AdminResponseAsync(episode);
        
        return Result.Success(response);
    }

    private sealed record CachedPage(PublicEpisodeListResponse Page, DateTime? NextReleaseUtc);

    private TimeSpan RemainingLifetime(CachedPage page)
    {
        if (page.NextReleaseUtc is not { } release)
            return DefaultCacheDuration;
        var remaining = release - timeProvider.GetUtcNow().UtcDateTime;
        return remaining < DefaultCacheDuration ? remaining : DefaultCacheDuration;
    }

    public async Task<Result<PublicEpisodeListResponse>> GetPublicEpisodesAsync(
        PublicEpisodePageRequest request,
        CancellationToken cancellationToken = default)
    {
        var category = request.Category?.Trim().ToLowerInvariant() ?? string.Empty;
        var search = request.Search?.Trim().ToLowerInvariant() ?? string.Empty;
        var sortBy = request.SortBy?.Trim().ToLowerInvariant() ?? "publishedat";
        var guest = request.GuestId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "all";
        var cacheKey = $"public_panels_v1_{guest}_{category}_{search}_{request.Page}_{request.PageSize}_{sortBy}_{request.Descending}";

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = await cacheService.GetOrCreateIfFoundAsync<CachedPage>(
                cacheKey,
                async ct =>
                {
                    await using var scope = serviceScopeFactory.CreateAsyncScope();
                    var repository = scope.ServiceProvider.GetRequiredService<IEpisodeRepository>();
                    var (episodes, totalCount, nextRelease) = await repository.GetPublicEpisodesAsync(
                        request.Category,
                        request.Search,
                        request.Page,
                        request.PageSize,
                        request.SortBy,
                        request.Descending,
                        request.GuestId,
                        ct);

                    var items = episodes.Select(e => e.Episode.ToPublicEpisodeItem(e.Guests)).ToList();
                    var pageCount = totalCount > 0 ? (int)Math.Ceiling(totalCount / (double)request.PageSize) : 0;

                    return new CachedPage(new PublicEpisodeListResponse
                    {
                        Items = items,
                        Page = request.Page,
                        PageSize = request.PageSize,
                        PageCount = pageCount,
                        TotalCount = totalCount
                    }, nextRelease);
                },
                DefaultCacheDuration,
                [EpisodeCache.Tag],
                cancellationToken,
                RemainingLifetime);

            if (response != null && RemainingLifetime(response) > TimeSpan.Zero)
                return Result.Success(response.Page with { NextReleaseUtc = response.NextReleaseUtc });

            await cacheService.RemoveAsync(cacheKey, cancellationToken);
        }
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
        var cacheKey = $"public_panel_v1_slug_{normalizedSlug}";

        var response = await cacheService.GetOrCreateIfFoundAsync(
            cacheKey,
            async ct =>
            {
                // A shared lookup can outlive the request that started it.
                await using var scope = serviceScopeFactory.CreateAsyncScope();
                var repository = scope.ServiceProvider.GetRequiredService<IEpisodeRepository>();
                var episode = await repository.GetBySlugAsync(normalizedSlug, ct);
                return episode?.Episode.ToPublicEpisodeDetail(episode.Guests);
            },
            DefaultCacheDuration,
            [EpisodeCache.Tag],
            cancellationToken);

        return response is null
            ? Result.Failure<PublicEpisodeDetailResponse>(EpisodeError.NotFoundBySlug(normalizedSlug))
            : Result.Success(response);
    }
}
