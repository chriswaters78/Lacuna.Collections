using System.Diagnostics;
using Lacuna.Collections.Internal;
using Lacuna.Collections.Tests.Concurrency;
using Xunit.Abstractions;

namespace Lacuna.Collections.Tests;

/// <summary>What other threads can do while the thread that finished copying a hash table is held up.</summary>
public class LockFreeStalledCopierTests(ITestOutputHelper output)
{
    /// <summary>
    /// The thread that marks the last chunk copied moves the root to the next table. Here it is held up just before it does, so
    /// the others must move it. When they didn't, no later table was ever copied, as writes help only the root's copy, and
    /// 10,000 keys that came and went left 1,252 tables in use. See docs/design/proofs/hash-table.md.
    /// </summary>
    [Fact]
    public void AThreadHeldUpBeforeItMovesTheRoot_DoesNotKeepOldTablesInUse() =>
        CheckTablesInUse(calls: 10_000, (set, key) =>
        {
            set.Add(-key);
            set.Remove(-key);
        });

    /// <summary>
    /// The same with nothing but calls to <c>Clear</c>, which copies without helping as a write does. When it didn't move the
    /// root itself, each call added a table.
    /// </summary>
    [Fact]
    public void AThreadHeldUpBeforeItMovesTheRoot_DoesNotKeepOldTablesInUse_WhenOthersOnlyClear() =>
        CheckTablesInUse(calls: 300, (set, _) => set.Clear());

    private void CheckTablesInUse(int calls, Action<LockFreeHashSet<int>, int> call)
    {
        if (!ConcurrencyHooks.IsCompiledIn)
        {
            return;
        }

        var set = new LockFreeHashSet<int>();
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using Watchdog watchdog = Watchdog.Start("a copier held up", seed: 0);
        Thread copier = watchdog.Worker("copier", () =>
        {
            ConcurrencyHooks.CallAtPointsOnCurrentThread(() =>
            {
                if (!held.IsSet && new StackTrace().GetFrames().Any(frame => frame.GetMethod()?.Name == "Promote"))
                {
                    held.Set();
                    release.Wait();
                }
            });
            for (int key = 0; !held.IsSet; key++)
            {
                set.Add(key);
                set.Remove(key);
            }
        });
        copier.Start();
        held.Wait();

        for (int key = 1; key <= calls; key++)
        {
            call(set, key);
        }

        int tables = set.TableChainLength();
        release.Set();
        copier.Join();
        output.WriteLine($"{tables:N0} tables in use while the copier was held up, {set.TableChainLength():N0} just after.");
        Assert.True(tables <= 4, $"{tables:N0} tables are in use for a set that never held more than two keys.");
    }
}
