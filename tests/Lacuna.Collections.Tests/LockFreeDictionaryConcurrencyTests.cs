using System.Numerics;
using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Stress tests (no increment is ever lost or counted twice, stable keys keep their values while the table grows,
/// racing adds of one key agree on one winner, Clear loses no racing write halfway, an exact count once quiet) and
/// per-key linearizability runs with the concurrency hooks on, during forced resizes and Clear.
/// </summary>
/// <typeparam name="TValue">
/// The value type: <see cref="int"/> values are packed into the entries' 64-bit states, <see cref="long"/> values
/// live in state objects, so each representation gets every test.
/// </typeparam>
public abstract class LockFreeDictionaryConcurrencyTests<TValue>(ITestOutputHelper output)
    where TValue : INumber<TValue>
{
    private static TValue V(int value) => TValue.CreateChecked(value);

    private static int I(TValue value) => int.CreateChecked(value);

    private const string ReleaseNote = "The library is a Release build, so the hooks that widen races are compiled out: this run checks less. Run the tests in Debug.";

    // ---- Stress ----

    public static TheoryData<int, int, bool, bool> ChurnCases() => new()
    {
        // threads, shared key space, hooks, stacked migrations
        { 2, 4, false, false },
        { 4, 64, false, false },
        { 8, 1_000, false, false },
        { 16, 100_000, false, false },
        { 4, 16, true, false },
        { 6, 500, true, false },
        { 4, 64, false, true },
        { 4, 16, true, true },
    };

    /// <summary>
    /// Threads increment shared counters with <c>AddOrUpdate</c>, take them out with <c>TryRemove</c>, swap them with
    /// <c>TryUpdate</c>, and add fresh keys that they mostly remove again, so the table grows from its smallest size,
    /// fills with tombstones and is copied over and over. Every increment is accounted for: once the threads stop,
    /// the values left plus the values removed must equal the increments made, so an update lost or applied twice
    /// (by a write that landed in a table that was being copied, say) shows up. With stacked migrations, the
    /// monitor thread also starts same-size migrations at any moment.
    /// </summary>
    [Theory]
    [MemberData(nameof(ChurnCases))]
    public void Churn_LosesNoIncrement_AndCountsExactly(int threads, int keySpace, bool hooks, bool stacked)
    {
        var dictionary = new LockFreeDictionary<int, TValue>();
        var increments = new long[threads];
        var removedTotal = new long[threads];
        var kept = new List<int>[threads];
        long negativeCounts = 0;

        StressRunner.Run(
            output,
            $"Dictionary churn, {threads} threads, {keySpace} shared keys{(stacked ? ", stacked migrations" : "")}",
            threads + 1,
            worker =>
            {
                int index = worker.Index;
                if (index == threads)
                {
                    while (worker.KeepRunning)
                    {
                        if (dictionary.Count < 0)
                        {
                            Interlocked.Increment(ref negativeCounts);
                        }

                        if (stacked && worker.Random.Next(256) == 0 && dictionary.TableChainLength() < 4)
                        {
                            dictionary.BeginMigration(grow: false);
                        }
                    }

                    return;
                }

                var keep = kept[index] = [];
                int fresh = 0;
                Random random = worker.Random;
                while (worker.KeepRunning)
                {
                    int op = random.Next(10);
                    int key = random.Next(keySpace);
                    switch (op)
                    {
                        case < 4:
                            dictionary.AddOrUpdate(key, TValue.One, static (_, v) => v + TValue.One);
                            increments[index]++;
                            break;
                        case 4:
                            if (dictionary.TryRemove(key, out TValue? removed))
                            {
                                removedTotal[index] += I(removed);
                            }

                            break;
                        case 5:
                            // Moves one increment out of the counter and into the removed total, atomically.
                            if (dictionary.TryGetValue(key, out TValue? current) && current > TValue.Zero && dictionary.TryUpdate(key, current - TValue.One, current))
                            {
                                removedTotal[index]++;
                            }

                            break;
                        case 6:
                            if (dictionary.TryGetValue(key, out TValue? seen) && seen < TValue.Zero)
                            {
                                throw new InvalidOperationException($"Key {key} holds {seen}.");
                            }

                            break;
                        default:
                        {
                            // A fresh key no other thread uses: added, then usually removed, which leaves a tombstone.
                            int own = keySpace + (fresh++ * threads) + index;
                            Assert.True(dictionary.TryAdd(own, V(-own)));
                            Assert.Equal(V(-own), dictionary[own]);
                            if (random.Next(10) != 0)
                            {
                                Assert.True(dictionary.TryRemove(own, out TValue? value));
                                Assert.Equal(V(-own), value);
                            }
                            else if (keep.Count < 2_000)
                            {
                                keep.Add(own);
                            }
                            else
                            {
                                Assert.True(dictionary.TryRemove(KeyValuePair.Create(own, V(-own))));
                            }

                            break;
                        }
                    }
                }
            },
            () =>
            {
                Assert.Equal(0, negativeCounts);
                dictionary.CheckInvariants();
                long left = 0;
                int present = 0;
                for (int key = 0; key < keySpace; key++)
                {
                    if (dictionary.TryGetValue(key, out TValue? value))
                    {
                        Assert.True(value >= TValue.Zero, $"Key {key} holds {value}.");
                        left += I(value);
                        present++;
                    }
                }

                Assert.Equal(increments.Sum(), left + removedTotal.Sum());
                Assert.All(kept.SelectMany(k => k), key => Assert.Equal(V(-key), dictionary[key]));
                int total = present + kept.Sum(k => k.Count);
                Assert.Equal(total, dictionary.Count);
                Assert.Equal(total, dictionary.ToArray().Length);
                output.WriteLine($"{increments.Sum():N0} increments; {total:N0} keys at the end in a table of {dictionary.ProbeStatistics().Length:N0} slots.");
            },
            hooks: hooks);
    }

    /// <summary>
    /// Keys added before the run are never removed, and an updater flips each one's value between two values with
    /// the indexer and <c>TryUpdate</c>. Every lookup and every enumeration must find each of them with one of its
    /// two values, and never a key that was never added, while writers make the table grow and copy itself again
    /// and again (and, stacked, start same-size migrations at any moment).
    /// </summary>
    [Theory]
    [InlineData(4, 2, false, false)]
    [InlineData(8, 4, false, false)]
    [InlineData(3, 3, true, false)]
    [InlineData(4, 2, false, true)]
    [InlineData(3, 3, true, true)]
    public void StableKeys_KeepTheirValues_WhileTheTableMigrates(int writers, int readers, bool hooks, bool stacked)
    {
        const int Stable = 500;
        var dictionary = new LockFreeDictionary<int, TValue>(Enumerable.Range(0, Stable).Select(k => KeyValuePair.Create(k, V(k * 2))));
        long misses = 0;
        long phantoms = 0;
        long badEnumerations = 0;
        long enumerations = 0;

        StressRunner.Run(
            output,
            $"Dictionary stable keys, {writers} writers, {readers} readers{(stacked ? ", stacked migrations" : "")}",
            writers + readers + 2,
            worker =>
            {
                Random random = worker.Random;
                if (worker.Index < writers)
                {
                    int fresh = 0;
                    while (worker.KeepRunning)
                    {
                        if (stacked && worker.Index == 0 && random.Next(64) == 0 && dictionary.TableChainLength() < 4)
                        {
                            dictionary.BeginMigration(grow: false);
                        }

                        int key = Stable + (fresh++ * writers) + worker.Index;
                        dictionary[key] = V(key);
                        if (random.Next(4) != 0)
                        {
                            dictionary.TryRemove(key, out _);
                        }
                    }
                }
                else if (worker.Index == writers)
                {
                    // The updater: flips stable keys between k * 2 and k * 2 + 1.
                    while (worker.KeepRunning)
                    {
                        int key = random.Next(Stable);
                        if (random.Next(2) == 0)
                        {
                            dictionary[key] = V((key * 2) + random.Next(2));
                        }
                        else
                        {
                            dictionary.TryUpdate(key, V(key * 2), V((key * 2) + 1));
                        }
                    }
                }
                else if (worker.Index < writers + 1 + readers)
                {
                    while (worker.KeepRunning)
                    {
                        int key = random.Next(Stable);
                        if (!dictionary.TryGetValue(key, out TValue? value) || I(value) >> 1 != key)
                        {
                            Interlocked.Increment(ref misses);
                        }

                        if (dictionary.ContainsKey(-1 - key))
                        {
                            Interlocked.Increment(ref phantoms);
                        }
                    }
                }
                else
                {
                    var seen = new HashSet<int>();
                    while (worker.KeepRunning)
                    {
                        seen.Clear();
                        bool ok = true;
                        foreach (KeyValuePair<int, TValue> pair in dictionary)
                        {
                            ok &= seen.Add(pair.Key);
                            ok &= pair.Key >= Stable ? I(pair.Value) == pair.Key : I(pair.Value) >> 1 == pair.Key;
                        }

                        for (int key = 0; key < Stable; key++)
                        {
                            ok &= seen.Contains(key);
                        }

                        Interlocked.Increment(ref enumerations);
                        if (!ok)
                        {
                            Interlocked.Increment(ref badEnumerations);
                        }
                    }
                }
            },
            () =>
            {
                Assert.Equal(0, misses);
                Assert.Equal(0, phantoms);
                Assert.Equal(0, badEnumerations);
                dictionary.CheckInvariants();
                Assert.All(Enumerable.Range(0, Stable), key => Assert.Equal(key, I(dictionary[key]) >> 1));
                output.WriteLine($"{enumerations:N0} enumerations; table of {dictionary.ProbeStatistics().Length:N0} slots at the end.");
            },
            hooks: hooks);
    }

    /// <summary>
    /// Threads start together and race to add the same keys, each with its own value, into a new, smallest-size
    /// dictionary, so every add races the others and several resizes. Each key must be added exactly once, with the
    /// winner's value, every <c>GetOrAdd</c> must return that value, and no table may hold two slots for one key.
    /// </summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(8, false)]
    [InlineData(4, true)]
    public void ThreadsAddingOneKey_AgreeOnOneWinner_EvenDuringResizes(int threads, bool hooks)
    {
        if (hooks && !ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine(ReleaseNote);
        }

        const int Keys = 64;
        const int Rounds = 300;
        int seed = StressRunner.NewSeed();
        output.WriteLine($"Seed {seed}.");
        LockFreeDictionary<int, TValue> dictionary = null!;
        int[] winners = new int[Keys];
        int[] wins = new int[Keys];
        int[][] answers = [.. Enumerable.Range(0, threads).Select(_ => new int[Keys])];
        using var watchdog = Watchdog.Start($"{threads} threads, hooks {(hooks ? "on" : "off")}", seed);
        var barrier = new Barrier(threads + 1);
        Exception? failure = null;

        var workers = Enumerable.Range(0, threads).Select(index => watchdog.Worker($"worker {index}", () =>
        {
            if (hooks)
            {
                ConcurrencyHooks.EnableForCurrentThread(StressRunner.Mix(seed, index));
            }

            var random = new Random(StressRunner.Mix(seed, ~index));
            int[] order = [.. Enumerable.Range(0, Keys)];
            try
            {
                for (int round = 0; round < Rounds; round++)
                {
                    barrier.SignalAndWait(watchdog.Token);
                    random.Shuffle(order);
                    foreach (int key in order)
                    {
                        if (random.Next(2) == 0)
                        {
                            if (dictionary.TryAdd(key, V(index)))
                            {
                                Interlocked.Increment(ref wins[key]);
                                winners[key] = index;
                            }

                            answers[index][key] = I(dictionary[key]);
                        }
                        else
                        {
                            answers[index][key] = I(dictionary.GetOrAdd(key, _ => V(index)));
                        }
                    }

                    barrier.SignalAndWait(watchdog.Token);
                }
            }
            catch (Exception e) when (!watchdog.Expired)
            {
                failure ??= e;
                barrier.RemoveParticipant();
            }
        })).ToArray();

        foreach (Thread worker in workers)
        {
            worker.Start();
        }

        for (int round = 0; round < Rounds; round++)
        {
            dictionary = new LockFreeDictionary<int, TValue>();
            Array.Clear(wins);
            watchdog.Wait(barrier);
            watchdog.Wait(barrier);
            Assert.Null(failure);
            Assert.All(wins, w => Assert.InRange(w, 0, 1));
            for (int key = 0; key < Keys; key++)
            {
                int value = I(dictionary[key]);
                Assert.True(wins[key] == 0 || winners[key] == value, $"Key {key}: TryAdd by {winners[key]} won but the value is {value}.");
                Assert.All(answers, a => Assert.Equal(value, a[key]));
            }

            Assert.Equal(Keys, dictionary.Count);
            dictionary.CheckInvariants();
        }

        watchdog.Join(workers);
    }

    /// <summary>
    /// Copies that run into the reprobe limit while placing (see <see cref="HashCluster"/>), raced: every round starts
    /// a same-size migration of a dictionary whose colliding keys fill a probe path to one short of the limit, then
    /// each thread adds new colliding keys (so the copies overrun the limit and move entries on to a third table),
    /// increments the old colliding keys at the end of the path (the ones that get moved on) with
    /// <c>AddOrUpdate</c>, and checks that the keys at the start of the path keep their values. No increment may be
    /// lost while an entry's generation is raised twice.
    /// </summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public void CopiesThatOverrunTheReprobeLimit_LoseNoIncrement(int threads, bool hooks)
    {
        if (hooks && !ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine(ReleaseNote);
        }

        const int Rounds = 150;
        const int Stable = 100;
        const int Incremented = 40;
        const int Steps = 4;
        int seed = StressRunner.NewSeed();
        output.WriteLine($"Seed {seed}.");
        LockFreeDictionary<int, TValue> dictionary = null!;
        int[] oldKeys = [.. HashCluster.OldKeys];
        int[] incremented = oldKeys[^Incremented..];
        using var watchdog = Watchdog.Start($"{threads} threads, hooks {(hooks ? "on" : "off")}", seed);
        var barrier = new Barrier(threads + 1);
        Exception? failure = null;

        var workers = Enumerable.Range(0, threads).Select(index => watchdog.Worker($"worker {index}", () =>
        {
            if (hooks)
            {
                ConcurrencyHooks.EnableForCurrentThread(StressRunner.Mix(seed, index));
            }

            var random = new Random(StressRunner.Mix(seed, ~index));
            try
            {
                for (int round = 0; round < Rounds; round++)
                {
                    barrier.SignalAndWait(watchdog.Token);
                    for (int step = 0; step < Steps; step++)
                    {
                        int fresh = -(2_000 + (index * Steps) + step);
                        if (!dictionary.TryAdd(fresh, V(index)))
                        {
                            throw new InvalidOperationException($"A new key {fresh} was already present.");
                        }

                        foreach (int key in incremented)
                        {
                            dictionary.AddOrUpdate(key, V(-1_000_000), (_, value) => value + TValue.One);
                        }

                        int stable = oldKeys[random.Next(Stable)];
                        if (!dictionary.TryGetValue(stable, out TValue? value) || I(value) != stable)
                        {
                            throw new InvalidOperationException($"Stable key {stable} wasn't found with its value.");
                        }
                    }

                    barrier.SignalAndWait(watchdog.Token);
                }
            }
            catch (Exception e) when (!watchdog.Expired)
            {
                failure ??= e;
                barrier.RemoveParticipant();
            }
        })).ToArray();

        foreach (Thread worker in workers)
        {
            worker.Start();
        }

        int overran = 0;
        for (int round = 0; round < Rounds; round++)
        {
            dictionary = new LockFreeDictionary<int, TValue>(HashCluster.Capacity, new HashCluster.Comparer());
            foreach (int key in oldKeys)
            {
                dictionary.TryAdd(key, V(key));
            }

            dictionary.BeginMigration(grow: false);
            watchdog.Wait(barrier);
            watchdog.Wait(barrier);
            Assert.Null(failure);
            Assert.Equal(oldKeys.Length + (threads * Steps), dictionary.Count);
            foreach (int key in oldKeys)
            {
                int expected = key + (Array.IndexOf(incremented, key) >= 0 ? threads * Steps : 0);
                Assert.Equal(expected, I(dictionary[key]));
            }

            dictionary.CheckInvariants();
            overran += dictionary.TableChainLength() > 1 || dictionary.ProbeStatistics().Length > HashCluster.Length ? 1 : 0;
        }

        watchdog.Join(workers);
        output.WriteLine($"{overran} of {Rounds} rounds ended with a third table or a larger one.");
    }

    /// <summary>
    /// Each thread owns its keys and sets and removes them while another thread clears the dictionary over and over.
    /// An owner's removal must return the value it last stored, unless a Clear overlapped; it never finds a key it
    /// removed. At the end the count is exact.
    /// </summary>
    [Theory]
    [InlineData(4, false)]
    [InlineData(3, true)]
    public void Clear_LosesNoRacingWriteHalfway(int threads, bool hooks)
    {
        const int KeysPerThread = 200;
        var dictionary = new LockFreeDictionary<int, TValue>();
        long clearsStarted = 0;
        long clearsDone = 0;
        long errors = 0;
        string? firstError = null;
        var stored = new int[threads][];
        var storedAt = new long[threads][];

        StressRunner.Run(
            output,
            $"Dictionary Clear, {threads} owners",
            threads + 1,
            worker =>
            {
                if (worker.Index == threads)
                {
                    while (worker.KeepRunning)
                    {
                        Thread.SpinWait(worker.Random.Next(2_000));
                        Interlocked.Increment(ref clearsStarted);
                        dictionary.Clear();
                        Interlocked.Increment(ref clearsDone);
                    }

                    return;
                }

                int[] mine = stored[worker.Index] = new int[KeysPerThread];   // 0: absent; otherwise the value stored
                long[] doneAtStore = storedAt[worker.Index] = new long[KeysPerThread];
                int version = 0;
                void Fail(string message)
                {
                    Interlocked.Increment(ref errors);
                    Interlocked.CompareExchange(ref firstError, message, null);
                }

                while (worker.KeepRunning)
                {
                    int k = worker.Random.Next(KeysPerThread);
                    int key = (k * threads) + worker.Index;
                    switch (worker.Random.Next(3))
                    {
                        case 0:
                        {
                            long done = Volatile.Read(ref clearsDone);
                            int value = ++version;
                            dictionary[key] = V(value);
                            mine[k] = value;
                            doneAtStore[k] = done;
                            break;
                        }

                        case 1:
                        {
                            bool removed = dictionary.TryRemove(key, out TValue? removedValue);
                            int value = removed ? I(removedValue!) : 0;
                            if (removed && (mine[k] == 0 || value != mine[k]))
                            {
                                Fail($"TryRemove({key}) returned {value}, but the owner stored {mine[k]}.");
                            }

                            if (!removed && mine[k] != 0 && Volatile.Read(ref clearsStarted) <= doneAtStore[k])
                            {
                                Fail($"TryRemove({key}) returned false, but the key was stored and no Clear overlapped since.");
                            }

                            mine[k] = 0;
                            break;
                        }

                        default:
                        {
                            bool found = dictionary.TryGetValue(key, out TValue? foundValue);
                            int value = found ? I(foundValue!) : 0;
                            if (found && value != mine[k])
                            {
                                Fail($"TryGetValue({key}) returned {value}, but the owner stored {mine[k]}.");
                            }

                            if (!found && mine[k] != 0 && Volatile.Read(ref clearsStarted) <= doneAtStore[k])
                            {
                                Fail($"TryGetValue({key}) found nothing, but the key was stored and no Clear overlapped since.");
                            }

                            break;
                        }
                    }
                }
            },
            () =>
            {
                Assert.True(errors == 0, firstError);
                dictionary.CheckInvariants();
                int live = 0;
                for (int thread = 0; thread < threads; thread++)
                {
                    for (int k = 0; k < KeysPerThread; k++)
                    {
                        int key = (k * threads) + thread;
                        if (dictionary.TryGetValue(key, out TValue? value))
                        {
                            live++;
                            Assert.Equal(stored[thread][k], I(value));
                        }
                    }
                }

                Assert.Equal(live, dictionary.Count);
                output.WriteLine($"{clearsDone:N0} clears; {live} keys at the end.");
            },
            hooks: hooks);
    }

    // ---- Linearizability ----

    public static TheoryData<int, int, int, bool, bool> LinearizabilityCases() => new()
    {
        // threads, operations per thread, keys, with Clear, with stacked migrations
        { 3, 8, 2, false, false },
        { 4, 8, 3, false, false },
        { 4, 10, 2, false, false },
        { 3, 8, 2, true, false },
        { 4, 8, 3, true, false },
        { 3, 8, 2, false, true },
        { 4, 8, 3, false, true },
        { 4, 8, 2, true, true },
    };

    /// <summary>
    /// Short histories on a few keys and a few values, each run starting from a dictionary at the edge of a resize
    /// (and half the time with a migration already installed but not copied), so writes copy the table while the
    /// others read and write. With stacked migrations, threads also start further migrations at random. Each key's
    /// history must be linearizable; Clear belongs to every key's history.
    /// </summary>
    [Theory]
    [MemberData(nameof(LinearizabilityCases))]
    public void EveryOperation_IsLinearizable_ThroughResizesAndClear(int threads, int opsPerThread, int keys, bool withClear, bool stacked)
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine(ReleaseNote);
        }

        LinearizabilityReport report = LinearizabilityRunner.Run(
            output,
            $"Dictionary, {threads} threads, {keys} keys{(withClear ? ", with Clear" : "")}{(stacked ? ", stacked migrations" : "")}",
            threads,
            opsPerThread,
            runs: 2_000,
            random =>
            {
                // The smallest table (8 slots) grows when 4 are claimed: fill 3 with other keys, some removed, so
                // the first new key starts a migration.
                var dictionary = new LockFreeDictionary<int, TValue>();
                for (int filler = 100; filler < 103; filler++)
                {
                    dictionary[filler] = TValue.Zero;
                    if (random.Next(2) == 0)
                    {
                        dictionary.TryRemove(filler, out _);
                    }
                }

                if (random.Next(2) == 0)
                {
                    dictionary.BeginMigration(grow: random.Next(2) == 0);
                }

                return dictionary;
            },
            (dictionary, random, _) =>
            {
                if (stacked && random.Next(3) == 0 && dictionary.TableChainLength() < 4)
                {
                    dictionary.BeginMigration(grow: random.Next(2) == 0);
                }

                int key = random.Next(keys);
                int value = random.Next(3);
                int roll = random.Next(20);
                if (withClear && roll == 19)
                {
                    dictionary.Clear();
                    return new MapOp(MapOpKind.Clear, -1, 0, 0, true, 0);
                }

                switch (roll)
                {
                    case < 3:
                        return new MapOp(MapOpKind.TryAdd, key, value, 0, dictionary.TryAdd(key, V(value)), 0);
                    case < 6:
                    {
                        bool removed = dictionary.TryRemove(key, out TValue? old);
                        return new MapOp(MapOpKind.TryRemove, key, 0, 0, removed, removed ? I(old!) : 0);
                    }

                    case 6:
                        return new MapOp(MapOpKind.TryRemovePair, key, value, 0, dictionary.TryRemove(KeyValuePair.Create(key, V(value))), 0);
                    case < 10:
                    {
                        bool found = dictionary.TryGetValue(key, out TValue? current);
                        return new MapOp(MapOpKind.TryGetValue, key, 0, 0, found, found ? I(current!) : 0);
                    }

                    case < 12:
                        dictionary[key] = V(value);
                        return new MapOp(MapOpKind.Set, key, value, 0, true, 0);
                    case < 14:
                    {
                        int comparison = random.Next(3);
                        return new MapOp(MapOpKind.TryUpdate, key, value, comparison, dictionary.TryUpdate(key, V(value), V(comparison)), 0);
                    }

                    case < 16:
                        return new MapOp(MapOpKind.GetOrAdd, key, value, 0, true, I(random.Next(2) == 0 ? dictionary.GetOrAdd(key, V(value)) : dictionary.GetOrAdd(key, _ => V(value))));
                    default:
                        return new MapOp(MapOpKind.AddOrIncrement, key, value, 0, true, I(dictionary.AddOrUpdate(key, V(value), static (_, v) => v + TValue.One)));
                }
            },
            (_, history) => CheckPerKey(history, keys));

        report.AssertLinearizable("Dictionary");
    }

    /// <summary>Checks each key's history, with every Clear in each of them.</summary>
    private static bool CheckPerKey(Operation<MapOp>[] history, int keys)
    {
        var spec = new MapKeySpec();
        for (int key = 0; key < keys; key++)
        {
            Operation<MapOp>[] part = [.. history.Where(o => o.Op.Kind == MapOpKind.Clear || o.Op.Key == key)];
            if (part.Length > 0 && !LinearizabilityChecker.Check(part, spec))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>Every concurrency test with <see cref="int"/> values, which are packed into the entries' states.</summary>
public class LockFreeDictionaryConcurrencyTests(ITestOutputHelper output) : LockFreeDictionaryConcurrencyTests<int>(output);

/// <summary>Every concurrency test with <see cref="long"/> values, which live in state objects.</summary>
public class LockFreeDictionaryBoxedConcurrencyTests(ITestOutputHelper output) : LockFreeDictionaryConcurrencyTests<long>(output);
