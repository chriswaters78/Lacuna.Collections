namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives the stack and a <see cref="Stack{T}"/> through the same random single-threaded operations, comparing every
/// result and checking the invariants as it goes. Some pushes and pops go through the elimination array, as contended
/// calls do; with no other thread there, they must behave exactly as plain ones.
/// </summary>
public class LockFreeStackModelTests
{
    public static TheoryData<int> Seeds() => [1, 2, 42, 1234, 99_999];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomOperations_MatchModel(int seed)
    {
        var random = new Random(seed);
        var stack = new LockFreeStack<int>();
        var model = new Stack<int>();
        int next = 0;

        for (int step = 0; step < 20_000; step++)
        {
            // Lean towards pushes or pops in long stretches, so the stack spends time empty and deep.
            bool grow = (step / 700) % 2 == 0;
            switch (random.Next(20))
            {
                case < 6:
                case < 8 when grow:
                    stack.Push(next);
                    model.Push(next++);
                    break;

                case 8:
                {
                    int[] items = [.. Enumerable.Range(next, random.Next(0, 5))];
                    next += items.Length;
                    if (random.Next(2) == 0)
                    {
                        stack.PushRange(items);
                    }
                    else
                    {
                        stack.PushRange(items.AsSpan());
                    }

                    foreach (int item in items)
                    {
                        model.Push(item);
                    }

                    break;
                }

                case < 14:
                    Assert.Equal(model.TryPop(out int expected), stack.TryPop(out int actual));
                    Assert.Equal(expected, actual);
                    break;

                case 14:
                {
                    int[] destination = new int[random.Next(0, 6)];
                    int taken = stack.TryPopRange(destination);
                    Assert.Equal(Math.Min(destination.Length, model.Count), taken);
                    for (int i = 0; i < taken; i++)
                    {
                        Assert.Equal(model.Pop(), destination[i]);
                    }

                    break;
                }

                case 15:
                    Assert.Equal(model.TryPeek(out int top), stack.TryPeek(out int peeked));
                    Assert.Equal(top, peeked);
                    break;

                case 16:
                    Assert.False(stack.PushViaElimination(next));   // no thread to take it, so it goes on top
                    model.Push(next++);
                    break;

                case 17:
                {
                    Assert.Equal(model.TryPop(out int fromModel), stack.TryPopViaElimination(out int fromStack, out bool eliminated));
                    Assert.Equal(fromModel, fromStack);
                    Assert.False(eliminated);
                    break;
                }

                case 18:
                    Assert.Equal(model.Count, stack.Count);
                    Assert.Equal(model.Count == 0, stack.IsEmpty);
                    Assert.Equal(model.ToArray(), stack.ToArray());
                    Assert.Equal(model, stack);
                    break;

                default:
                    if (random.Next(50) == 0)
                    {
                        stack.Clear();
                        model.Clear();
                    }

                    break;
            }

            if (step % 997 == 0)
            {
                stack.CheckInvariants();
            }
        }

        Assert.Equal(model.ToArray(), stack.ToArray());
        stack.CheckInvariants();
    }
}
