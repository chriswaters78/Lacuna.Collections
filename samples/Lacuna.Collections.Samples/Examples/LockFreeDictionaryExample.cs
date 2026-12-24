namespace Lacuna.Collections.Samples;

/// <summary>
/// Hit counters for a web server: request threads count hits per page with <c>AddOrUpdate</c>, a dashboard thread
/// reads the totals and <c>Count</c> while they run, and <c>GetOrAdd</c> caches each page's title.
/// </summary>
/// <remarks>
/// <c>AddOrUpdate</c> replaces exactly the value its update factory saw, so racing increments are never lost: the
/// totals add up to the requests made. <c>ConcurrentDictionary</c> does the same with a lock per write, and its
/// <c>Count</c> takes every lock; here neither writes nor <c>Count</c> lock anything, so the dashboard doesn't slow
/// the request threads down. A factory may run more than once if two threads race on one key, as with
/// <c>ConcurrentDictionary</c>: keep factories free of side effects, or cache a <see cref="Lazy{T}"/>.
/// </remarks>
public static class LockFreeDictionaryExample
{
    public static void Run(TextWriter output)
    {
        // The rules first, on one thread.
        var stock = new LockFreeDictionary<string, int>();
        output.WriteLine($"TryAdd(\"apples\", 5): {stock.TryAdd("apples", 5)}, again: {stock.TryAdd("apples", 9)}");
        output.WriteLine($"TryUpdate(\"apples\", 4, expected 5): {stock.TryUpdate("apples", 4, 5)}, expected 5 again: {stock.TryUpdate("apples", 3, 5)}");
        output.WriteLine($"AddOrUpdate(\"pears\", 1, +1): {stock.AddOrUpdate("pears", 1, (_, n) => n + 1)}, again: {stock.AddOrUpdate("pears", 1, (_, n) => n + 1)}");
        stock.TryRemove("apples", out int removed);
        output.WriteLine($"TryRemove(\"apples\") returned {removed}; {stock.Count} key left");

        // Hit counters: eight request threads, 200,000 requests over 50 pages, and a dashboard reading as they run.
        const int Requests = 200_000;
        const int Pages = 50;
        // int counts: values of 4 bytes or less are packed into the table, so counting allocates nothing.
        var hits = new LockFreeDictionary<string, int>();
        var titles = new LockFreeDictionary<string, string>();
        bool done = false;

        var dashboard = Task.Run(() =>
        {
            while (!Volatile.Read(ref done))
            {
                _ = hits.Count;                          // never stalls the writers
                hits.TryGetValue("/page/0", out int _);
            }
        });

        Parallel.For(0, 8, worker =>
        {
            for (int i = worker; i < Requests; i += 8)
            {
                string page = $"/page/{i * 7 % Pages}";
                hits.AddOrUpdate(page, 1, static (_, n) => n + 1);
                titles.GetOrAdd(page, static p => $"Title of {p}");   // "loaded" once, then cached
            }
        });

        Volatile.Write(ref done, true);
        dashboard.Wait();

        int total = hits.Values.Sum();
        output.WriteLine($"{hits.Count} pages, {total} hits counted for {Requests} requests: none lost? {total == Requests}");
        output.WriteLine($"/page/7 has {hits["/page/7"]} hits; its cached title: {titles["/page/7"]}");
    }
}
