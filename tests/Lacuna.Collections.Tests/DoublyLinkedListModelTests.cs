namespace Lacuna.Collections.Tests;

/// <summary>
/// Drives several linked lists, and a <see cref="List{T}"/> model of each, with the same random operations,
/// including moves, splices and splits between the lists. Every value is unique, so the test can look up a
/// value's node and check that every node reports the list the model says it is in.
/// </summary>
public class DoublyLinkedListModelTests
{
    private const int ListCount = 3;

    // Sorting and merging compare only Key (value % 7), so equal keys exercise stability.
    private static readonly Comparer<int> ByKey = Comparer<int>.Create((x, y) => (x % 7).CompareTo(y % 7));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(42)]
    [InlineData(1234)]
    [InlineData(98765)]
    public void RandomOperations_MatchListModels(int seed)
    {
        var random = new Random(seed);
        var lists = new DoublyLinkedList<int>[ListCount];
        var models = new List<int>[ListCount];
        for (int i = 0; i < ListCount; i++)
        {
            lists[i] = new DoublyLinkedList<int> { IsCircular = random.Next(2) == 0 };
            models[i] = [];
        }

        var nodes = new Dictionary<int, DoublyLinkedListNode<int>>();
        var detached = new List<DoublyLinkedListNode<int>>();
        int nextValue = 0;

        for (int step = 0; step < 20_000; step++)
        {
            int a = random.Next(ListCount);
            DoublyLinkedList<int> list = lists[a];
            List<int> model = models[a];

            switch (random.Next(20))
            {
                case 0 or 1 or 2:
                {
                    // Add a new value, or a detached node, at a random position.
                    DoublyLinkedListNode<int> node;
                    if (detached.Count > 0 && random.Next(4) == 0)
                    {
                        node = detached[^1];
                        detached.RemoveAt(detached.Count - 1);
                    }
                    else
                    {
                        node = new DoublyLinkedListNode<int>(nextValue++);
                    }

                    nodes[node.Value] = node;
                    int index = random.Next(model.Count + 1);
                    if (model.Count == 0 || random.Next(3) == 0)
                    {
                        if (index == 0) list.AddFirst(node); else { list.AddLast(node); index = model.Count; }
                    }
                    else if (index < model.Count)
                    {
                        list.AddBefore(nodes[model[index]], node);
                    }
                    else
                    {
                        list.AddAfter(nodes[model[index - 1]], node);
                    }

                    model.Insert(index, node.Value);
                    break;
                }

                case 3 when model.Count > 0:
                {
                    int index = random.Next(model.Count);
                    DoublyLinkedListNode<int> node = nodes[model[index]];
                    list.Remove(node);
                    model.RemoveAt(index);
                    nodes.Remove(node.Value);
                    detached.Add(node);
                    Assert.Null(node.List);
                    break;
                }

                case 4 when model.Count > 0:
                {
                    bool fromFront = random.Next(2) == 0;
                    int value = fromFront ? model[0] : model[^1];
                    Assert.True(fromFront ? list.TryRemoveFirst(out int removed) : list.TryRemoveLast(out removed));
                    Assert.Equal(value, removed);
                    model.Remove(value);
                    detached.Add(nodes[value]);
                    nodes.Remove(value);
                    break;
                }

                case 5 or 6 when nodes.Count > 0:
                {
                    // Move a random node, from any list, to a random place in list a.
                    int value = nodes.Keys.ElementAt(random.Next(nodes.Count));
                    DoublyLinkedListNode<int> node = nodes[value];
                    int source = Array.FindIndex(models, m => m.Contains(value));
                    models[source].Remove(value);

                    int index = random.Next(model.Count + 1);
                    switch (random.Next(3))
                    {
                        case 0:
                            if (index == 0) list.MoveFirst(node); else { list.MoveLast(node); index = model.Count; }
                            break;
                        case 1 when index < model.Count:
                            list.MoveBefore(nodes[model[index]], node);
                            break;
                        case 2 when index > 0:
                            list.MoveAfter(nodes[model[index - 1]], node);
                            break;
                        default:
                            list.MoveLast(node);
                            index = model.Count;
                            break;
                    }

                    model.Insert(index, value);
                    break;
                }

                case 7 or 8:
                {
                    // Move a random range from list b to a random place in list a (possibly the same list).
                    int b = random.Next(ListCount);
                    List<int> sourceModel = models[b];
                    if (sourceModel.Count == 0)
                    {
                        break;
                    }

                    int start = random.Next(sourceModel.Count);
                    int length = 1 + random.Next(Math.Min(sourceModel.Count - start, 40));
                    List<int> range = sourceModel.GetRange(start, length);
                    DoublyLinkedListNode<int> first = nodes[range[0]], last = nodes[range[^1]];

                    // Choose the destination among positions of list a outside the range.
                    List<int> remaining = b == a ? [.. model.Take(start), .. model.Skip(start + length)] : model;
                    int index = random.Next(remaining.Count + 1);
                    int mode = random.Next(3);
                    if (mode == 1 && index < remaining.Count)
                    {
                        list.MoveBefore(nodes[remaining[index]], first, last);
                    }
                    else if (mode == 2 && index > 0)
                    {
                        list.MoveAfter(nodes[remaining[index - 1]], first, last);
                    }
                    else if (index == 0)
                    {
                        list.MoveFirst(first, last);
                    }
                    else
                    {
                        list.MoveLast(first, last);
                        index = remaining.Count;
                    }

                    sourceModel.RemoveRange(start, length);
                    if (b == a)
                    {
                        remaining.InsertRange(index, range);
                        models[a] = remaining;
                    }
                    else
                    {
                        model.InsertRange(index, range);
                    }

                    break;
                }

                case 9:
                {
                    // Splice all of list b into list a.
                    int b = random.Next(ListCount);
                    if (b == a)
                    {
                        Assert.Throws<ArgumentException>(() => list.SpliceLast(list));
                        break;
                    }

                    List<int> moved = models[b];
                    int index = random.Next(model.Count + 1);
                    int mode = random.Next(4);
                    if (mode == 0 || model.Count == 0)
                    {
                        if (index == 0) list.SpliceFirst(lists[b]); else { list.SpliceLast(lists[b]); index = model.Count; }
                    }
                    else if (mode == 1 && index < model.Count)
                    {
                        list.SpliceBefore(nodes[model[index]], lists[b]);
                    }
                    else if (index > 0)
                    {
                        list.SpliceAfter(nodes[model[index - 1]], lists[b]);
                    }
                    else
                    {
                        list.SpliceFirst(lists[b]);
                    }

                    model.InsertRange(index, moved);
                    models[b] = [];
                    break;
                }

                case 10 when model.Count > 0:
                {
                    // Split list a, check the halves, then splice the tail into a random list.
                    int index = random.Next(model.Count);
                    DoublyLinkedList<int> tail = list.SplitAfter(nodes[model[index]]);
                    List<int> tailModel = model.GetRange(index + 1, model.Count - index - 1);
                    model.RemoveRange(index + 1, model.Count - index - 1);
                    Assert.Equal(tailModel, tail);
                    Assert.Equal(list.IsCircular, tail.IsCircular);
                    tail.CheckInvariants();
                    list.CheckInvariants();
                    foreach (int value in tailModel)
                    {
                        Assert.Same(tail, nodes[value].List);
                    }

                    int target = random.Next(ListCount);
                    lists[target].SpliceLast(tail);
                    models[target].AddRange(tailModel);
                    break;
                }

                case 11:
                    list.Reverse();
                    model.Reverse();
                    break;

                case 12 when model.Count > 0:
                {
                    int start = random.Next(model.Count);
                    int length = 1 + random.Next(model.Count - start);
                    list.Reverse(nodes[model[start]], nodes[model[start + length - 1]]);
                    model.Reverse(start, length);
                    break;
                }

                case 13:
                {
                    int count = random.Next(-50, 50);
                    list.Rotate(count);
                    if (model.Count > 0)
                    {
                        int k = ((count % model.Count) + model.Count) % model.Count;
                        models[a] = [.. model.Skip(k), .. model.Take(k)];
                    }

                    break;
                }

                case 14 when model.Count > 0:
                {
                    int k = random.Next(model.Count);
                    list.RotateTo(nodes[model[k]]);
                    models[a] = [.. model.Skip(k), .. model.Take(k)];
                    break;
                }

                case 15 when model.Count > 1:
                {
                    int i = random.Next(model.Count), j = random.Next(model.Count);
                    list.Swap(nodes[model[i]], nodes[model[j]]);
                    (model[i], model[j]) = (model[j], model[i]);
                    break;
                }

                case 16 when random.Next(4) == 0:
                {
                    // Sort list a and list b by key, then merge b into a; both must be stable.
                    int b = random.Next(ListCount);
                    list.Sort(ByKey);
                    models[a] = [.. model.OrderBy(v => v % 7)];
                    Assert.Equal(models[a], list);
                    if (b == a)
                    {
                        break;
                    }

                    lists[b].Sort(ByKey);
                    List<int> other = [.. models[b].OrderBy(v => v % 7)];
                    list.Merge(lists[b], ByKey);
                    models[a] = [.. models[a].Select((v, i) => (v, src: 0, i)).Concat(other.Select((v, i) => (v, src: 1, i)))
                        .OrderBy(t => t.v % 7).ThenBy(t => t.src).ThenBy(t => t.i).Select(t => t.v)];
                    models[b] = [];
                    break;
                }

                case 17 when random.Next(10) == 0:
                {
                    int modulus = random.Next(2, 9);
                    List<int> removed = model.Where(v => v % modulus == 0).ToList();
                    Assert.Equal(removed.Count, list.RemoveAll(v => v % modulus == 0));
                    model.RemoveAll(v => v % modulus == 0);
                    foreach (int value in removed)
                    {
                        detached.Add(nodes[value]);
                        nodes.Remove(value);
                    }

                    break;
                }

                case 18 when random.Next(100) == 0:
                    foreach (int value in model)
                    {
                        detached.Add(nodes[value]);
                        nodes.Remove(value);
                    }

                    list.Clear();
                    model.Clear();
                    break;

                case 19:
                    list.IsCircular = !list.IsCircular;
                    break;
            }

            for (int i = 0; i < ListCount; i++)
            {
                Assert.Equal(models[i].Count, lists[i].Count);
            }

            if (step % 250 == 0)
            {
                CheckAll(lists, models, nodes);
            }
        }

        CheckAll(lists, models, nodes);
    }

    private static void CheckAll(DoublyLinkedList<int>[] lists, List<int>[] models, Dictionary<int, DoublyLinkedListNode<int>> nodes)
    {
        for (int i = 0; i < lists.Length; i++)
        {
            DoublyLinkedList<int> list = lists[i];
            List<int> model = models[i];
            list.CheckInvariants();
            Assert.Equal(model, list);
            Assert.Equal(Enumerable.Reverse(model), list.EnumerateBackward());

            for (int k = 0; k < model.Count; k++)
            {
                DoublyLinkedListNode<int> node = nodes[model[k]];
                Assert.Same(list, node.List);

                int next = k + 1 < model.Count ? model[k + 1] : -1;
                int previous = k > 0 ? model[k - 1] : -1;
                if (list.IsCircular)
                {
                    next = model[(k + 1) % model.Count];
                    previous = model[(k - 1 + model.Count) % model.Count];
                }

                Assert.Equal(next, node.Next?.Value ?? -1);
                Assert.Equal(previous, node.Previous?.Value ?? -1);
            }

            if (model.Count > 0)
            {
                int start = model.Count / 2;
                IEnumerable<int> expected = list.IsCircular
                    ? model.Skip(start).Concat(model.Take(start))
                    : model.Skip(start);
                Assert.Equal(expected, list.EnumerateFrom(nodes[model[start]]));
            }
        }
    }
}
