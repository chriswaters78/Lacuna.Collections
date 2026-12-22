namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives a <see cref="Deque{T}"/> and a <see cref="List{T}"/> model with the same random operations. The deque
/// starts with a small capacity and the mix keeps it near its capacity, so the elements wrap past the end of the
/// array, grow while wrapped, and shift on both sides. The values are strings, so the invariant check also proves
/// that every free slot was cleared.
/// </summary>
public class DequeModelTests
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
        var deque = new Deque<string>(random.Next(5));
        var model = new List<string>();
        int nextValue = 0;
        string NewValue() => (nextValue++).ToString(System.Globalization.CultureInfo.InvariantCulture);

        for (int step = 0; step < 20_000; step++)
        {
            // Drift the size up and down between 0 and about 40 so growth, shrinking and wrapping all recur.
            bool grow = model.Count < 4 || (step / 500 % 2 == 0 ? random.Next(5) < 3 : random.Next(5) < 2);

            switch (random.Next(14))
            {
                case 0 when grow:
                {
                    string value = NewValue();
                    deque.AddFirst(value);
                    model.Insert(0, value);
                    break;
                }

                case 1 when grow:
                {
                    string value = NewValue();
                    deque.AddLast(value);
                    model.Add(value);
                    break;
                }

                case 2 when grow:
                {
                    int index = random.Next(model.Count + 1);
                    string value = NewValue();
                    deque.Insert(index, value);
                    model.Insert(index, value);
                    break;
                }

                case 3 when grow:
                {
                    string[] values = [.. Enumerable.Range(0, random.Next(6)).Select(_ => NewValue())];
                    IEnumerable<string> source = random.Next(2) == 0 ? values : values.Select(v => v);
                    deque.AddRange(source);
                    model.AddRange(values);
                    break;
                }

                case 4 when !grow:
                {
                    bool removed = deque.TryRemoveFirst(out string? value);
                    Assert.Equal(model.Count > 0, removed);
                    if (removed)
                    {
                        Assert.Equal(model[0], value);
                        model.RemoveAt(0);
                    }

                    break;
                }

                case 5 when !grow:
                {
                    bool removed = deque.TryRemoveLast(out string? value);
                    Assert.Equal(model.Count > 0, removed);
                    if (removed)
                    {
                        Assert.Equal(model[^1], value);
                        model.RemoveAt(model.Count - 1);
                    }

                    break;
                }

                case 6 when !grow && model.Count > 0:
                {
                    int index = random.Next(model.Count);
                    deque.RemoveAt(index);
                    model.RemoveAt(index);
                    break;
                }

                case 7 when !grow:
                {
                    int index = random.Next(model.Count + 1);
                    int count = random.Next(Math.Min(6, model.Count - index) + 1);
                    deque.RemoveRange(index, count);
                    model.RemoveRange(index, count);
                    break;
                }

                case 8 when !grow && model.Count > 0:
                {
                    // Remove a present value, or look for one that is absent.
                    string value = random.Next(4) == 0 ? "absent" : model[random.Next(model.Count)];
                    Assert.Equal(model.IndexOf(value), deque.IndexOf(value));
                    Assert.Equal(model.Remove(value), deque.Remove(value));
                    break;
                }

                case 9:
                {
                    int count = random.Next(-50, 51);
                    deque.Rotate(count);
                    if (model.Count > 0)
                    {
                        int k = ((count % model.Count) + model.Count) % model.Count;
                        List<string> rotated = [.. model[k..], .. model[..k]];
                        model = rotated;
                    }

                    break;
                }

                case 10 when model.Count > 0:
                {
                    int index = random.Next(model.Count);
                    string value = NewValue();
                    deque[index] = value;
                    model[index] = value;
                    break;
                }

                case 11:
                {
                    switch (random.Next(4))
                    {
                        case 0:
                            deque.TrimExcess();
                            break;
                        case 1:
                            deque.TrimExcess(model.Count + random.Next(3));
                            break;
                        case 2:
                            deque.EnsureCapacity(model.Count + random.Next(10));
                            break;
                        default:
                            if (random.Next(20) == 0)
                            {
                                deque.Clear();
                                model.Clear();
                            }

                            break;
                    }

                    break;
                }

                default:
                {
                    Assert.Equal(model.Count > 0, deque.TryPeekFirst(out string? first));
                    Assert.Equal(model.Count > 0, deque.TryPeekLast(out string? last));
                    if (model.Count > 0)
                    {
                        Assert.Equal(model[0], first);
                        Assert.Equal(model[^1], last);
                        int index = random.Next(model.Count);
                        Assert.Equal(model[index], deque[index]);
                    }

                    break;
                }
            }

            Assert.Equal(model.Count, deque.Count);
            deque.CheckInvariants();
            if (step % 50 == 0)
            {
                Assert.Equal(model, deque);
                Assert.Equal(Enumerable.Reverse(model), deque.EnumerateBackward());
                Assert.Equal(model, deque.ToArray());
            }
        }

        Assert.Equal(model, deque);
    }
}
