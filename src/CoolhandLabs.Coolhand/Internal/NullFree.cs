using System.Collections.ObjectModel;

namespace CoolhandLabs.Internal;

/// <summary>Normalises bound collections: a JSON null (or a null element) never reaches a non-nullable member.</summary>
internal static class NullFree
{
    public static IReadOnlyList<T> List<T>(IReadOnlyList<T>? items) where T : class =>
        items is null ? Array.Empty<T>() : items.All(item => item is not null) ? items : items.Where(item => item is not null).ToList();

    public static IReadOnlyDictionary<string, T> EmptyMap<T>() where T : class => ReadOnlyDictionary<string, T>.Empty;

    public static IReadOnlyDictionary<string, T> Map<T>(IReadOnlyDictionary<string, T>? map) where T : class =>
        map is null ? EmptyMap<T>()
        : map.Values.All(value => value is not null) ? map
        : map.Where(pair => pair.Value is not null).ToDictionary(pair => pair.Key, pair => pair.Value);
}
