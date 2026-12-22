namespace Lacuna.Collections.Samples;

/// <summary>A small web shop: route requests by longest prefix, autocomplete search, and suggest spellings.</summary>
/// <remarks>
/// A hash table answers "is this exact key here?" and nothing else. Routing needs "the longest registered
/// path the URL starts with", search needs "every key starting with what was typed", and spelling needs
/// "keys within a couple of edits, closest first". A radix tree walks only the characters involved for the
/// first two, and prunes every branch already too far away for the third, instead of scanning all keys.
/// </remarks>
public static class RadixTreeExample
{
    public static void Run(TextWriter output)
    {
        var routes = new RadixTree<string>
        {
            ["/"] = "Home page",
            ["/products/"] = "Product page",
            ["/products/featured/"] = "Featured products",
            ["/account/"] = "Account page",
            ["/account/orders/"] = "Order history",
        };

        foreach (string path in (string[])["/products/featured/summer", "/products/1042", "/account/orders/7",
                                           "/account/settings", "/blog/news"])
        {
            routes.TryGetLongestPrefix(path, out string? route, out string? handler);   // O(path length)
            output.WriteLine($"{path,-26} -> {route,-20} {handler}");
        }

        var products = new RadixTree<int>   // product name -> stock level
        {
            ["laptop"] = 12, ["laptop bag"] = 30, ["laptop stand"] = 8, ["lamp"] = 15, ["clamp"] = 7,
            ["desk"] = 4, ["desk lamp"] = 9, ["monitor"] = 6, ["monitor arm"] = 11,
        };

        foreach (string typed in (string[])["lap", "desk", "mon"])
        {
            var matches = products.EnumeratePrefix(typed).Select(p => $"{p.Key} ({p.Value})");
            output.WriteLine($"Typed '{typed}': {products.CountPrefix(typed)} matches: {string.Join(", ", matches)}");
        }

        foreach (string typo in (string[])["labtop", "lamb", "moniter"])
        {
            var suggestions = products.FindWithinEditDistance(typo, maxDistance: 2)   // closest first
                                      .Select(m => $"{m.Key} (distance {m.Distance})");
            output.WriteLine($"Did you mean, for '{typo}': {string.Join(", ", suggestions)}");
        }

        // The "monitor" range is discontinued: drop every key under the prefix in one call.
        int removed = products.RemovePrefix("monitor");
        output.WriteLine($"Removed {removed} discontinued products; {products.Count} remain.");
    }
}
