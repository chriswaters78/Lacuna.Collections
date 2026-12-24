using System.Collections.Concurrent;

namespace Lacuna.Collections.Samples;

/// <summary>
/// A crawler's "seen" set: worker threads follow links, and <c>Add</c> returning <see langword="true"/> decides
/// which thread visits a page, so each page is visited once without a lock.
/// </summary>
/// <remarks>
/// <c>Add</c> is the whole protocol: it answers "was it absent, and is it mine now?" in one linearizable step, so two
/// threads that find the same link can't both visit it. <c>ConcurrentDictionary.TryAdd</c> does the same but takes a
/// lock per write; <c>LockFreeHashSet</c> takes none, and polling <c>Count</c> (for progress) doesn't stall the
/// workers. The last part interns words from a buffer with an alternate lookup, allocating a string only for a word
/// the set hasn't seen.
/// </remarks>
public static class LockFreeHashSetExample
{
    public static void Run(TextWriter output)
    {
        // The rules first, on one thread.
        var set = new LockFreeHashSet<string>();
        output.WriteLine($"Add(\"alpha\"): {set.Add("alpha")}, again: {set.Add("alpha")}");
        output.WriteLine($"Remove(\"alpha\"): {set.Remove("alpha")}, Contains(\"alpha\"): {set.Contains("alpha")}");

        // The crawler: 5,000 pages, each linking to three others; eight workers share the queue and the seen set.
        const int Pages = 5_000;
        static int[] LinksOf(int page) => [(page * 7 + 1) % Pages, (page * 13 + 5) % Pages, (page + 1) % Pages];

        var seen = new LockFreeHashSet<int>();
        var frontier = new ConcurrentQueue<int>();
        int[] visits = new int[Pages];
        int pending = 1;   // pages queued or being visited; the crawl ends when it reaches 0
        seen.Add(0);
        frontier.Enqueue(0);

        Parallel.For(0, 8, _ =>
        {
            while (Volatile.Read(ref pending) > 0)
            {
                if (!frontier.TryDequeue(out int page))
                {
                    Thread.Yield();
                    continue;
                }

                Interlocked.Increment(ref visits[page]);   // "fetch" the page
                foreach (int link in LinksOf(page))
                {
                    if (seen.Add(link))                     // true for exactly one thread per page
                    {
                        Interlocked.Increment(ref pending);
                        frontier.Enqueue(link);
                    }
                }

                Interlocked.Decrement(ref pending);
            }
        });

        output.WriteLine($"Crawled {seen.Count} pages; every page visited exactly once? {visits.All(v => v == 1)}");

        // Interning: words parsed from a buffer are looked up as spans; only a new word becomes a string.
        var words = new LockFreeHashSet<string>();
        LockFreeHashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = words.GetAlternateLookup<ReadOnlySpan<char>>();
        ReadOnlySpan<char> text = "the cat and the hat and the bat sat on the mat";
        int added = 0;
        foreach (Range range in text.Split(' '))
        {
            added += lookup.Add(text[range]) ? 1 : 0;
        }

        lookup.TryGetValue("the", out string? canonical);
        output.WriteLine($"Interned {added} distinct words out of 12; 'the' maps to one shared string: {canonical}");
    }
}
