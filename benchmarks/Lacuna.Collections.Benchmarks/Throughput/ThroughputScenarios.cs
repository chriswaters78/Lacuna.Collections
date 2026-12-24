using System.Runtime.CompilerServices;
using Lacuna.Collections.Internal;

namespace Lacuna.Collections.Benchmarks.Throughput;

/// <summary>Every throughput scenario, in the order they run.</summary>
public static class ThroughputScenarios
{
    /// <summary>Operations a worker does between checks of the stop flag.</summary>
    internal const int Batch = 64;

    public static IReadOnlyList<ThroughputScenario> All { get; } =
    [
        CounterScenario(),
        .. BoundedQueueScenarios.All(),
        .. HashSetScenarios.All(),
        .. DictionaryScenarios.All(),
        .. FewKeysScenarios.All(),
        .. StackScenarios.All(),
        .. QueueScenarios.All(),
    ];

    /// <summary>
    /// Every thread adds to one counter (D3's <c>Count</c>): one shared <see cref="long"/> updated with
    /// <see cref="Interlocked.Increment(ref long)"/>, against the internal <see cref="StripedCounter"/>.
    /// </summary>
    private static ThroughputScenario CounterScenario() => new(
        "Counter: every thread increments",
        "increments",
        _ => true,
        [
            new("Interlocked.Increment on one long (baseline)", _ =>
            {
                var shared = new StrongBox<long>();
                return (_, stop) =>
                {
                    long ops = 0;
                    while (!stop.IsSet)
                    {
                        for (int i = 0; i < Batch; i++)
                        {
                            Interlocked.Increment(ref shared.Value);
                        }

                        ops += Batch;
                    }

                    return ops;
                };
            }),
            new("StripedCounter", _ =>
            {
                var counter = new StripedCounter();
                return (_, stop) =>
                {
                    long ops = 0;
                    while (!stop.IsSet)
                    {
                        for (int i = 0; i < Batch; i++)
                        {
                            counter.Increment();
                        }

                        ops += Batch;
                    }

                    return ops;
                };
            }),
        ]);
}
