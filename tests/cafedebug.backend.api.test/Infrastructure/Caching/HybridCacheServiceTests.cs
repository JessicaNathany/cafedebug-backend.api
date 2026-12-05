using cafedebug_backend.infrastructure.Caching;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;

namespace cafedebug.backend.api.test.Infrastructure.Caching;

public class HybridCacheServiceTests
{
    private readonly HybridCacheService _cacheService;

    public HybridCacheServiceTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHybridCache();
        var serviceProvider = services.BuildServiceProvider();

        var hybridCache = serviceProvider.GetRequiredService<HybridCache>();
        _cacheService = new HybridCacheService(hybridCache);
    }

    [Fact]
    public async Task GetOrCreateAsync_WhenKeyNotPresent_ExecutesFactoryAndCachesResult()
    {
        // Arrange
        var key = "test_key_1";
        var factoryExecutionCount = 0;

        Task<string> Factory(CancellationToken _)
        {
            factoryExecutionCount++;
            return Task.FromResult("cached_value_1");
        }

        // Act
        var result1 = await _cacheService.GetOrCreateAsync(key, Factory);
        var result2 = await _cacheService.GetOrCreateAsync(key, Factory);

        // Assert
        result1.ShouldBe("cached_value_1");
        result2.ShouldBe("cached_value_1");
        factoryExecutionCount.ShouldBe(1);
    }

    [Fact]
    public async Task GetAsync_WhenKeyIsMissing_LeavesKeyAvailableForFactory()
    {
        // Arrange
        const string key = "missing-key";
        var factoryCalls = 0;

        // Act
        var missing = await _cacheService.GetAsync<string>(key);
        var created = await _cacheService.GetOrCreateAsync(key, _ =>
        {
            factoryCalls++;
            return Task.FromResult("new-value");
        });

        // Assert
        missing.ShouldBeNull();
        created.ShouldBe("new-value");
        factoryCalls.ShouldBe(1);
    }

    [Fact]
    public async Task SetAsync_WhenValueStored_GetAsyncRetrievesValue()
    {
        // Arrange
        var key = "test_key_2";
        var value = "stored_value";

        // Act
        await _cacheService.SetAsync(key, value);
        var retrieved = await _cacheService.GetAsync<string>(key);

        // Assert
        retrieved.ShouldBe(value);
    }

    [Fact]
    public async Task RemoveAsync_WhenKeyExists_EvictsKeyFromCache()
    {
        // Arrange
        var key = "test_key_3";
        await _cacheService.SetAsync(key, "temp_value");

        // Act
        await _cacheService.RemoveAsync(key);
        var retrieved = await _cacheService.GetAsync<string>(key);

        // Assert
        retrieved.ShouldBeNull();
    }

    [Fact]
    public async Task RemoveByTagAsync_WhenTagEvicted_EvictsKeysWithMatchingTag()
    {
        // Arrange
        var tag = "episodes_tag";
        var key1 = "tagged_key_1";
        var key2 = "tagged_key_2";
        var factory1Count = 0;
        var factory2Count = 0;

        await _cacheService.GetOrCreateAsync(key1, _ => { factory1Count++; return Task.FromResult("val1"); }, tags: [tag]);
        await _cacheService.GetOrCreateAsync(key2, _ => { factory2Count++; return Task.FromResult("val2"); }, tags: [tag]);

        factory1Count.ShouldBe(1);
        factory2Count.ShouldBe(1);

        // Act
        await _cacheService.RemoveByTagAsync(tag);

        var retrieved1 = await _cacheService.GetOrCreateAsync(key1, _ => { factory1Count++; return Task.FromResult("new_val1"); }, tags: [tag]);
        var retrieved2 = await _cacheService.GetOrCreateAsync(key2, _ => { factory2Count++; return Task.FromResult("new_val2"); }, tags: [tag]);

        // Assert
        retrieved1.ShouldBe("new_val1");
        retrieved2.ShouldBe("new_val2");
        factory1Count.ShouldBe(2);
        factory2Count.ShouldBe(2);
    }
}
