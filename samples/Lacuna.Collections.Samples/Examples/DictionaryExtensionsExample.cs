namespace Lacuna.Collections.Samples;

/// <summary>Counting words, and indexing the lines they appear on, straight from spans of the text.</summary>
/// <remarks>
/// The usual count loop is <c>TryGetValue</c> then an indexer set: two hash lookups per word, and a new
/// string for every word even when it is already counted. Through an <c>AlternateLookup</c> keyed by
/// <see cref="ReadOnlySpan{T}"/>, <c>AddOrUpdate</c> finds the entry once and creates a string only the
/// first time a word is seen. <c>GetOrAdd</c> does the same for grouping: the list is created once per key.
/// </remarks>
public static class DictionaryExtensionsExample
{
    public static void Run(TextWriter output)
    {
        string[] lines =
        [
            "The example shop sells example widgets.",
            "Every widget ships from the example warehouse.",
            "The warehouse ships widgets daily, and the shop restocks weekly.",
        ];

        // Words are case-insensitive. StringComparer.OrdinalIgnoreCase can also compare spans with strings.
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var linesByWord = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var countLookup = counts.GetAlternateLookup<ReadOnlySpan<char>>();
        var lineLookup = linesByWord.GetAlternateLookup<ReadOnlySpan<char>>();

        int wordsRead = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            ReadOnlySpan<char> line = lines[i];
            foreach (Range range in line.SplitAny(" ,."))
            {
                ReadOnlySpan<char> word = line[range];
                if (word.IsEmpty) continue;
                wordsRead++;

                countLookup.AddOrUpdate(word, 1, static (_, n) => n + 1);   // one lookup, no string if seen before
                List<int> seenOn = lineLookup.GetOrAdd(word, static _ => []);
                if (seenOn.Count == 0 || seenOn[^1] != i + 1) seenOn.Add(i + 1);
            }
        }

        // Each dictionary made one key string per distinct word, not one per word read.
        output.WriteLine($"{wordsRead} words read, {counts.Count} distinct. Most frequent:");
        foreach (var (word, n) in counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(5))
        {
            output.WriteLine($"  {word,-10} {n}  (lines {string.Join(", ", linesByWord[word])})");
        }

        // TryUpdate changes a key only if it is already there; it never adds one.
        bool corrected = counts.TryUpdate("widgets", counts["widgets"] + counts["widget"]);
        output.WriteLine($"Merged 'widget' into 'widgets': {corrected}, now {counts["widgets"]}; 'gadgets' added? {counts.TryUpdate("gadgets", 1)}");
    }
}
