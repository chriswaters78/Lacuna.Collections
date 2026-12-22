using System.Globalization;

namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives a <see cref="CircularBuffer{T}"/> and a <see cref="List{T}"/> model with the same random operations. Adds
/// outnumber removals, so the buffer spends most of its time full and overwriting, with its head moving all the way
/// round. The values are strings, so the invariant check also proves that every free slot was cleared.
/// </summary>
public class CircularBufferModelTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(42)]
    [InlineData(1234)]
    [InlineData(98765)]
    public void RandomOperations_MatchListModel(int seed)
    {
        var random = new Random(seed);
        int capacity = random.Next(1, 9);
        var buffer = new CircularBuffer<string>(capacity);
        var model = new List<string>();
        int nextValue = 0;
        string NewValue() => (nextValue++).ToString(CultureInfo.InvariantCulture);

        for (int step = 0; step < 20_000; step++)
        {
            switch (random.Next(12))
            {
                case 0 or 1 or 2:
                {
                    string value = NewValue();
                    bool full = model.Count == capacity;
                    Assert.Equal(full, buffer.AddLast(value, out string? overwritten));
                    if (full)
                    {
                        Assert.Equal(model[0], overwritten);
                        model.RemoveAt(0);
                    }

                    model.Add(value);
                    break;
                }

                case 3:
                {
                    string value = NewValue();
                    bool full = model.Count == capacity;
                    Assert.Equal(full, buffer.AddFirst(value, out string? overwritten));
                    if (full)
                    {
                        Assert.Equal(model[^1], overwritten);
                        model.RemoveAt(model.Count - 1);
                    }

                    model.Insert(0, value);
                    break;
                }

                case 4:
                {
                    Assert.Equal(model.Count > 0, buffer.TryRemoveFirst(out string? value));
                    if (model.Count > 0)
                    {
                        Assert.Equal(model[0], value);
                        model.RemoveAt(0);
                    }

                    break;
                }

                case 5:
                {
                    Assert.Equal(model.Count > 0, buffer.TryRemoveLast(out string? value));
                    if (model.Count > 0)
                    {
                        Assert.Equal(model[^1], value);
                        model.RemoveAt(model.Count - 1);
                    }

                    break;
                }

                case 6 when model.Count > 0:
                {
                    int index = random.Next(model.Count);
                    string value = NewValue();
                    buffer[index] = value;
                    model[index] = value;
                    break;
                }

                case 7 when random.Next(10) == 0:
                {
                    capacity = random.Next(1, 9);
                    buffer.SetCapacity(capacity);
                    if (model.Count > capacity)
                    {
                        model.RemoveRange(0, model.Count - capacity);
                    }

                    break;
                }

                case 8 when random.Next(20) == 0:
                    buffer.Clear();
                    model.Clear();
                    break;

                case 9 when model.Count > 0:
                {
                    string value = random.Next(4) == 0 ? "absent" : model[random.Next(model.Count)];
                    Assert.Equal(model.IndexOf(value), buffer.IndexOf(value));
                    break;
                }

                default:
                {
                    Assert.Equal(model.Count > 0, buffer.TryPeekFirst(out string? first));
                    Assert.Equal(model.Count > 0, buffer.TryPeekLast(out string? last));
                    if (model.Count > 0)
                    {
                        Assert.Equal(model[0], first);
                        Assert.Equal(model[^1], last);
                        int index = random.Next(model.Count);
                        Assert.Equal(model[index], buffer[index]);
                    }

                    break;
                }
            }

            Assert.Equal(model.Count, buffer.Count);
            Assert.Equal(capacity, buffer.Capacity);
            Assert.Equal(model.Count == capacity, buffer.IsFull);
            buffer.CheckInvariants();
            if (step % 25 == 0)
            {
                Assert.Equal(model, buffer);
                Assert.Equal(Enumerable.Reverse(model), buffer.EnumerateBackward());
                buffer.GetSpans(out ReadOnlySpan<string> first, out ReadOnlySpan<string> second);
                Assert.Equal(model, [.. first, .. second]);
            }
        }
    }
}
