using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Stress tests (every key's adds and removes balance, stable keys are always found while the table grows, two
/// threads adding one key claim one slot, Clear loses no racing add halfway, an exact count once quiet) and per-key
/// linearizability runs with the concurrency hooks on, during forced resizes and Clear.
/// </summary>
public class LockFreeHashSetConcurrencyTests(ITestOutputHelper output)
{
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
    /// Threads add, remove and look up shared keys, and add fresh keys that they mostly remove again, so the table
    /// grows from its smallest size, fills with tombstones and is copied over and over. Every successful add and
    /// remove is counted per key: once the threads stop, each key's adds minus removes must be 0 or 1 and match
    /// <see cref="LockFreeHashSet{T}.Contains"/>, and <see cref="LockFreeHashSet{T}.Count"/> must be exact. With
    /// stacked migrations, the monitor thread also starts same-size migrations at any moment.
    /// </summary>
    [Theory]
    [MemberData(nameof(ChurnCases))]
    public void Churn_ConservesEveryKey_AndCountsExactly(int threads, int keySpace, bool hooks, bool stacked)
    {
        var set = new LockFreeHashSet<int>();
        var net = new int[threads][];
        var kept = new List<int>[threads];
        var dropped = new List<int>[threads];
        long negativeCounts = 0;

        StressRunner.Run(
            output,
            $"Hash set churn, {threads} threads, {keySpace} shared keys{(stacked ? ", stacked migrations" : "")}",
            threads + 1,
            worker =>
            {
                int index = worker.Index;
                if (index == threads)
                {
                    // A monitor polls Count, which must never go negative.
                    while (worker.KeepRunning)
                    {
                        if (set.Count < 0)
                        {
                            Interlocked.Increment(ref negativeCounts);
                        }

                        if (stacked && worker.Random.Next(256) == 0 && set.TableChainLength() < 4)
                        {
                            set.BeginMigration(grow: false);
                        }
                    }

                    return;
                }

                int[] mine = net[index] = new int[keySpace];
                var keep = kept[index] = [];
                var drop = dropped[index] = [];
                int fresh = 0;
                Random random = worker.Random;
                while (worker.KeepRunning)
                {
                    int op = random.Next(10);
                    if (op < 7)
                    {
                        int key = random.Next(keySpace);
                        switch (op)
                        {
                            case < 3:
                                mine[key] += set.Add(key) ? 1 : 0;
                                break;
                            case < 5:
                                mine[key] -= set.Remove(key) ? 1 : 0;
                                break;
                            default:
                                set.Contains(key);
                                break;
                        }
                    }
                    else
                    {
                        // A fresh key no other thread uses: added, then usually removed, which leaves a tombstone.
                        int key = keySpace + (fresh++ * threads) + index;
                        Assert.True(set.Add(key));
                        Assert.Contains(key, set);
                        if (random.Next(10) != 0)
                        {
                            Assert.True(set.Remove(key));
                            if (drop.Count < 1_000)
                            {
                                drop.Add(key);
                            }
                        }
                        else
                        {
                            keep.Add(key);
                        }
                    }
                }
            },
            () =>
            {
                Assert.Equal(0, negativeCounts);
                set.CheckInvariants();
                int present = 0;
                for (int key = 0; key < keySpace; key++)
                {
                    int balance = net.Sum(n => n[key]);
                    Assert.InRange(balance, 0, 1);
                    Assert.Equal(balance == 1, set.Contains(key));
                    present += balance;
                }

                Assert.All(kept.SelectMany(k => k), key => Assert.Contains(key, set));
                Assert.All(dropped.SelectMany(k => k), key => Assert.DoesNotContain(key, set));
                int total = present + kept.Sum(k => k.Count);
                Assert.Equal(total, set.Count);
                Assert.Equal(total, set.ToArray().Length);
                output.WriteLine($"{total:N0} keys at the end in a table of {set.ProbeStatistics().Length:N0} slots.");
            },
            hooks: hooks);
    }

    /// <summary>
    /// Keys added before the run and never removed must be found by every lookup and every enumeration, and keys
    /// never added never found, while writers make the table grow and copy itself again and again. This is where a
    /// reader that looked in the new table before a key was copied there would answer "not found". With stacked
    /// migrations, one writer also starts same-size migrations at any moment, so tables start migrating while copies
    /// into them are still on their way.
    /// </summary>
    [Theory]
    [InlineData(4, 2, false, false)]
    [InlineData(8, 4, false, false)]
    [InlineData(3, 3, true, false)]
    [InlineData(4, 2, false, true)]
    [InlineData(3, 3, true, true)]
    public void StableKeys_AreAlwaysFound_WhileTheTableMigrates(int writers, int readers, bool hooks, bool stacked)
    {
        const int Stable = 500;
        var set = new LockFreeHashSet<int>(Enumerable.Range(0, Stable));
        long misses = 0;
        long phantoms = 0;
        long badEnumerations = 0;
        long enumerations = 0;

        StressRunner.Run(
            output,
            $"Hash set stable keys, {writers} writers, {readers} readers{(stacked ? ", stacked migrations" : "")}",
            writers + readers + 1,
            worker =>
            {
                Random random = worker.Random;
                if (worker.Index < writers)
                {
                    // Fresh keys only, so the stable ones never change; the table grows and fills with tombstones.
                    int fresh = 0;
                    while (worker.KeepRunning)
                    {
                        if (stacked && worker.Index == 0 && random.Next(64) == 0 && set.TableChainLength() < 4)
                        {
                            set.BeginMigration(grow: false);   // a same-size copy, started at any moment
                        }

                        int key = Stable + (fresh++ * writers) + worker.Index;
                        set.Add(key);
                        if (random.Next(4) != 0)
                        {
                            set.Remove(key);
                        }
                    }
                }
                else if (worker.Index < writers + readers)
                {
                    while (worker.KeepRunning)
                    {
                        int key = random.Next(Stable);
                        if (!set.Contains(key) || !set.TryGetValue(key, out int actual) || actual != key)
                        {
                            Interlocked.Increment(ref misses);
                        }

                        if (set.Contains(-1 - key))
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
                        foreach (int item in set)
                        {
                            ok &= seen.Add(item);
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
                set.CheckInvariants();
                Assert.All(Enumerable.Range(0, Stable), key => Assert.Contains(key, set));
                output.WriteLine($"{enumerations:N0} enumerations; table of {set.ProbeStatistics().Length:N0} slots at the end.");
            },
            hooks: hooks);
    }

    /// <summary>
    /// Threads start together and add the same keys into a new, smallest-size set, so every add races the others and
    /// several resizes. Each key must be added exactly once, and no table may hold two slots for one key.
    /// </summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(8, false)]
    [InlineData(4, true)]
    public void ThreadsAddingOneKey_ClaimOneSlot_EvenDuringResizes(int threads, bool hooks)
    {
        if (hooks && !ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine(ReleaseNote);
        }

        const int Keys = 64;
        const int Rounds = 300;
        int seed = StressRunner.NewSeed();
        output.WriteLine($"Seed {seed}.");
        LockFreeHashSet<int> set = null!;
        int[] wins = new int[Keys];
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
                        if (set.Add(key))
                        {
                            Interlocked.Increment(ref wins[key]);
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
            set = new LockFreeHashSet<int>();
            Array.Clear(wins);
            watchdog.Wait(barrier);
            watchdog.Wait(barrier);
            Assert.Null(failure);
            Assert.All(wins, w => Assert.Equal(1, w));
            Assert.Equal(Keys, set.Count);
            set.CheckInvariants();   // no two slots of one table hold one key
        }

        watchdog.Join(workers);
    }

    /// <summary>
    /// Copies that run into the reprobe limit while placing (see <see cref="HashCluster"/>), raced: every round starts
    /// a same-size migration of a set whose colliding keys fill a probe path to one short of the limit, then each
    /// thread adds new colliding keys (so the copies overrun the limit and move entries on to a third table), removes
    /// and re-adds the old colliding keys it owns at the end of the path (the ones that get moved on), and checks that
    /// the keys at the start of the path are always found.
    /// </summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public void CopiesThatOverrunTheReprobeLimit_LoseNothing_UnderRacingWrites(int threads, bool hooks)
    {
        if (hooks && !ConcurrencyHooks.IsCompiledIn)
        {
            output.WriteLine(ReleaseNote);
        }

        const int Rounds = 150;
        const int Stable = 100;   // −1 to −100: never written during a round
        const int Toggled = 40;   // the last 40 old keys: each owned by one thread, removed and re-added
        int seed = StressRunner.NewSeed();
        output.WriteLine($"Seed {seed}.");
        LockFreeHashSet<int> set = null!;
        int[] oldKeys = [.. HashCluster.OldKeys];
        int[] toggled = oldKeys[^Toggled..];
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
                    for (int step = 0; step < 4; step++)
                    {
                        if (!set.Add(-(2_000 + (index * 4) + step)))
                        {
                            throw new InvalidOperationException($"A new key {-(2_000 + (index * 4) + step)} was already present.");
                        }

                        for (int t = index; t < Toggled; t += threads)
                        {
                            int key = toggled[t];
                            if (!set.Remove(key) || set.Contains(key) || !set.Add(key) || !set.Contains(key))
                            {
                                throw new InvalidOperationException($"The owner of {key} saw it in the wrong state.");
                            }
                        }

                        int stable = oldKeys[random.Next(Stable)];
                        if (!set.Contains(stable))
                        {
                            throw new InvalidOperationException($"Stable key {stable} wasn't found.");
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
            set = new LockFreeHashSet<int>(HashCluster.Capacity, new HashCluster.Comparer());
            foreach (int key in oldKeys)
            {
                set.Add(key);
            }

            set.BeginMigration(grow: false);
            watchdog.Wait(barrier);
            watchdog.Wait(barrier);
            Assert.Null(failure);
            int[] expected = [.. oldKeys, .. Enumerable.Range(0, threads * 4).Select(i => -(2_000 + i))];
            Assert.Equal(expected.Length, set.Count);
            Assert.All(expected, key => Assert.True(set.Contains(key), $"Key {key} was lost."));
            set.CheckInvariants();
            overran += set.TableChainLength() > 1 || set.ProbeStatistics().Length > HashCluster.Length ? 1 : 0;
        }

        watchdog.Join(workers);
        output.WriteLine($"{overran} of {Rounds} rounds ended with a third table or a larger one.");
    }

    /// <summary>
    /// Each thread owns its keys and adds and removes them while another thread clears the set over and over. An
    /// owner's add must never find its key present when it isn't, nor its remove find it present when it isn't;
    /// a key may vanish only if a Clear overlapped. At the end the count is exact.
    /// </summary>
    [Theory]
    [InlineData(4, false)]
    [InlineData(3, true)]
    public void Clear_LosesNoRacingWriteHalfway(int threads, bool hooks)
    {
        const int KeysPerThread = 200;
        var set = new LockFreeHashSet<int>();
        long clearsStarted = 0;
        long clearsDone = 0;
        long errors = 0;
        string? firstError = null;
        var believed = new bool[threads][];
        var addedAt = new long[threads][];

        StressRunner.Run(
            output,
            $"Hash set Clear, {threads} owners",
            threads + 1,
            worker =>
            {
                if (worker.Index == threads)
                {
                    while (worker.KeepRunning)
                    {
                        Thread.SpinWait(worker.Random.Next(2_000));
                        Interlocked.Increment(ref clearsStarted);
                        set.Clear();
                        Interlocked.Increment(ref clearsDone);
                    }

                    return;
                }

                bool[] present = believed[worker.Index] = new bool[KeysPerThread];
                long[] doneAtAdd = addedAt[worker.Index] = new long[KeysPerThread];
                void Fail(string message)
                {
                    Interlocked.Increment(ref errors);
                    Interlocked.CompareExchange(ref firstError, message, null);
                }

                while (worker.KeepRunning)
                {
                    int k = worker.Random.Next(KeysPerThread);
                    int key = (k * threads) + worker.Index;
                    if (worker.Random.Next(2) == 0)
                    {
                        long done = Volatile.Read(ref clearsDone);
                        bool added = set.Add(key);
                        if (added == present[k] && !(present[k] && Volatile.Read(ref clearsStarted) > doneAtAdd[k]))
                        {
                            Fail($"Add({key}) returned {added} but the key was {(present[k] ? "present" : "absent")}.");
                        }

                        if (added)
                        {
                            doneAtAdd[k] = done;
                        }

                        present[k] = true;
                    }
                    else
                    {
                        bool removed = set.Remove(key);
                        if (removed && !present[k])
                        {
                            Fail($"Remove({key}) returned true but the key was absent.");
                        }

                        if (!removed && present[k] && Volatile.Read(ref clearsStarted) <= doneAtAdd[k])
                        {
                            Fail($"Remove({key}) returned false, but the key was added and no Clear overlapped since.");
                        }

                        present[k] = false;
                    }
                }
            },
            () =>
            {
                Assert.True(errors == 0, firstError);
                set.CheckInvariants();
                int live = 0;
                for (int thread = 0; thread < threads; thread++)
                {
                    for (int k = 0; k < KeysPerThread; k++)
                    {
                        int key = (k * threads) + thread;
                        bool contains = set.Contains(key);
                        live += contains ? 1 : 0;
                        Assert.True(!contains || believed[thread][k], $"Key {key} is present but its owner removed it.");
                    }
                }

                Assert.Equal(live, set.Count);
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
    /// Short histories on a few keys, each run starting from a set at the edge of a resize (and half the time with
    /// a migration already installed but not copied), so writes copy the table while the others read and write. With
    /// stacked migrations, threads also start further migrations at random before their operations, so a table can
    /// start migrating while copies into it are still on their way. Each key's history must be linearizable; Clear
    /// belongs to every key's history.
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
            $"Hash set, {threads} threads, {keys} keys{(withClear ? ", with Clear" : "")}{(stacked ? ", stacked migrations" : "")}",
            threads,
            opsPerThread,
            runs: 2_000,
            random =>
            {
                // The smallest table (8 slots) grows when 4 are claimed: fill 3 with other keys, some removed (so
                // the next growth may be a same-size copy), so the first new key starts a migration.
                var set = new LockFreeHashSet<int>();
                for (int filler = 100; filler < 103; filler++)
                {
                    set.Add(filler);
                    if (random.Next(2) == 0)
                    {
                        set.Remove(filler);
                    }
                }

                if (random.Next(2) == 0)
                {
                    set.BeginMigration(grow: random.Next(2) == 0);
                }

                return set;
            },
            (set, random, _) =>
            {
                if (stacked && random.Next(3) == 0 && set.TableChainLength() < 4)
                {
                    set.BeginMigration(grow: random.Next(2) == 0);
                }

                int key = random.Next(keys);
                int roll = random.Next(20);
                if (withClear && roll == 19)
                {
                    return Clear(set);
                }

                return roll switch
                {
                    < 7 => new SetOp(SetOpKind.Add, key, set.Add(key)),
                    < 13 => new SetOp(SetOpKind.Remove, key, set.Remove(key)),
                    < 16 => new SetOp(SetOpKind.Contains, key, set.Contains(key)),
                    _ => new SetOp(SetOpKind.Contains, key, set.TryGetValue(key, out _)),
                };
            },
            (_, history) => CheckPerKey(history, keys));

        report.AssertLinearizable("Hash set");
    }

    private static SetOp Clear(LockFreeHashSet<int> set)
    {
        set.Clear();
        return new SetOp(SetOpKind.Clear, -1, true);
    }

    /// <summary>Checks each key's history, with every Clear in each of them.</summary>
    private static bool CheckPerKey(Operation<SetOp>[] history, int keys)
    {
        var spec = new SetKeySpec();
        for (int key = 0; key < keys; key++)
        {
            Operation<SetOp>[] part = [.. history.Where(o => o.Op.Kind == SetOpKind.Clear || o.Op.Key == key)];
            if (part.Length > 0 && !LinearizabilityChecker.Check(part, spec))
            {
                return false;
            }
        }

        return true;
    }
}
