using cafedebug_backend.domain.Shared;
namespace cafedebug_backend.domain.Podcasts;

public class Category : Entity
{
    public const int MaxKeyLength = 50;

    public string Name { get; private set; } = string.Empty;
    public string Key { get; private set; } = string.Empty;
    public DateTime? UpdatedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private Category() { }
    public Category(string name, string? key = null)
    {
        Name = name;
        Key = NormalizeKey(key ?? name);
        CreatedAt = DateTime.Now;
    }

    public void Update(string name, string? key = null)
    {
        Name = name;
        if (!string.IsNullOrWhiteSpace(key))
        {
            Key = NormalizeKey(key);
        }
        UpdatedAt = DateTime.Now;
    }

    private static string NormalizeKey(string value)
    {
        var key = CatalogSlug.Normalize(value, MaxKeyLength);
        return key.Length == 0 ? $"category-{Guid.NewGuid():N}" : key;
    }
}