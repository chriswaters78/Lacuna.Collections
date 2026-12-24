using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Runtime;

namespace Lacuna.Collections.Benchmarks.Memory;

/// <summary>A number of objects and their size.</summary>
internal readonly record struct Tally(long Objects, long Bytes)
{
    public static Tally operator +(Tally a, Tally b) => new(a.Objects + b.Objects, a.Bytes + b.Bytes);
}

/// <summary>What one walk of a child process's heap found.</summary>
internal sealed class HeapReading
{
    /// <summary>The collection's own objects, by kind: everything reachable from it except the user's items.</summary>
    public SortedDictionary<string, Tally> Own { get; } = new(StringComparer.Ordinal);

    /// <summary>The keys or queued items reachable from the collection that the workload still counts as present.</summary>
    public Tally LiveItems { get; set; }

    /// <summary>The keys or queued items reachable from the collection that the workload has removed.</summary>
    public Tally RemovedItems { get; set; }

    /// <summary>The dictionary values reachable from the collection, live or not.</summary>
    public Tally Values { get; set; }

    /// <summary>The strings reachable from the collection, live or not.</summary>
    public Tally Strings { get; set; }

    /// <summary>How the removed items are reached: a chain of kinds, with runs of one kind shown once.</summary>
    public Dictionary<string, long> RemovedPaths { get; } = [];

    /// <summary>Objects the probe's second root reaches and the collection doesn't, by kind (items included).</summary>
    public SortedDictionary<string, Tally> ExtraOnly { get; } = new(StringComparer.Ordinal);

    /// <summary>The collection's kinds of object, and items, on the heap but reachable from neither: "kind, generation".</summary>
    public SortedDictionary<string, Tally> Unreached { get; } = new(StringComparer.Ordinal);

    public Tally OwnTotal => Own.Values.Aggregate(default(Tally), static (sum, t) => sum + t);

    /// <summary>Every byte the collection keeps alive, items included.</summary>
    public long ReachableBytes => OwnTotal.Bytes + LiveItems.Bytes + RemovedItems.Bytes + Values.Bytes + Strings.Bytes;
}

/// <summary>
/// Reads exactly what a collection in another process keeps alive. It takes a snapshot of the process (a copy-on-write
/// clone: no dump file, and the process carries on unchanged), finds its <see cref="MemoryProbe"/> on the heap, and
/// follows every reference from there.
/// </summary>
/// <remarks>
/// Whether an item is live is decided from marks the workload keeps in the item and the probe, never from the
/// collection's own state, so an item the collection wrongly keeps can't pass as live.
/// </remarks>
internal static class HeapWalker
{
    /// <summary>The runtime's debugging library, installed beside it. Named outright, since ClrMD would download its own copy.</summary>
    private static readonly string DebuggingLibrary =
        OperatingSystem.IsWindows() ? "mscordaccore.dll" : OperatingSystem.IsMacOS() ? "libmscordaccore.dylib" : "libmscordaccore.so";

    public static HeapReading Read(int processId)
    {
        using DataTarget target = DataTarget.CreateSnapshotAndAttach(processId, new DataTargetOptions { FileLocator = new NoDownloads() });
        ClrInfo clr = target.ClrVersions.Single();
        using ClrRuntime runtime = clr.CreateRuntime(Path.Combine(Path.GetDirectoryName(clr.ModuleInfo.FileName)!, DebuggingLibrary));
        ClrHeap heap = runtime.Heap;
        if (!heap.CanWalkHeap)
        {
            throw new InvalidOperationException("The child's heap can't be walked at this point.");
        }

        ClrObject probe = heap.EnumerateObjects().Single(o => o.Type?.Name == typeof(MemoryProbe).FullName);
        var walk = new Walk(probe);
        walk.From(probe.ReadObjectField(nameof(MemoryProbe.Subject)), extra: false);
        walk.From(probe.ReadObjectField(nameof(MemoryProbe.Extra)), extra: true);
        walk.TallyUnreached(heap);
        return walk.Reading;
    }

    private sealed class Walk(ClrObject probe)
    {
        private readonly HashSet<ulong> _seen = [];
        private readonly Queue<(ClrObject Object, int Path)> _pending = new();
        private readonly Dictionary<(int Parent, string Kind), int> _pathIds = [];
        private readonly List<(int Parent, string Kind)> _paths = [];
        private readonly long[] _low = Longs(probe, nameof(MemoryProbe.Low));
        private readonly long[] _high = Longs(probe, nameof(MemoryProbe.High));
        private readonly bool _emptied = probe.ReadField<bool>(nameof(MemoryProbe.Emptied));

        // Working a kind out from a type's name is slow, and there are far fewer types than objects.
        private readonly Dictionary<(ulong Type, string? ParentKind), string> _kinds = [];
        private readonly Dictionary<ulong, bool> _unmistakable = [];
        private ClrInstanceField? _removed;
        private ClrInstanceField? _owner;
        private ClrInstanceField? _sequence;

        public HeapReading Reading { get; } = new();

        public void From(ClrObject root, bool extra)
        {
            Visit(root, -1);
            while (_pending.TryDequeue(out var next))
            {
                (ClrObject o, int parent) = next;
                string kind = KindOf(o.Type!, parent < 0 ? null : _paths[parent].Kind);
                int path = parent >= 0 && _paths[parent].Kind == kind ? parent : PathId(parent, kind);
                var one = new Tally(1, Aligned(o.Size));
                if (extra)
                {
                    Add(Reading.ExtraOnly, kind, one);
                }
                else
                {
                    Count(o, kind, one, path);
                }

                foreach (ClrObject child in o.EnumerateReferences())
                {
                    Visit(child, path);
                }
            }
        }

        public void TallyUnreached(ClrHeap heap)
        {
            foreach (ClrSegment segment in heap.Segments)
            {
                foreach (ClrObject o in segment.EnumerateObjects())
                {
                    if (o.Type is { } type && !o.IsFree && IsUnmistakable(type) && !_seen.Contains(o.Address))
                    {
                        string generation = segment.Kind == GCSegmentKind.Large ? "LOH" : segment.GetGeneration(o.Address).ToString().Replace("Generation", "gen ", StringComparison.Ordinal);
                        Add(Reading.Unreached, $"{KindOf(type, null)}, {generation}", new Tally(1, Aligned(o.Size)));
                    }
                }
            }
        }

        private void Visit(ClrObject o, int path)
        {
            if (o.IsValid && _seen.Add(o.Address))
            {
                _pending.Enqueue((o, path));
            }
        }

        private void Count(ClrObject o, string kind, Tally one, int path)
        {
            switch (kind)
            {
                case Kinds.Item when IsRemoved(o):
                    Reading.RemovedItems += one;
                    string text = Describe(path);
                    Reading.RemovedPaths[text] = Reading.RemovedPaths.GetValueOrDefault(text) + 1;
                    break;
                case Kinds.Item:
                    Reading.LiveItems += one;
                    break;
                case Kinds.Value:
                    Reading.Values += one;
                    break;
                case Kinds.Text:
                    Reading.Strings += one;
                    break;
                default:
                    Add(Reading.Own, kind, one);
                    break;
            }
        }

        private string KindOf(ClrType type, string? parentKind)
        {
            ref string? kind = ref CollectionsMarshal.GetValueRefOrAddDefault(_kinds, (type.MethodTable, parentKind), out _);
            return kind ??= Kinds.Of(type, parentKind);
        }

        private bool IsUnmistakable(ClrType type)
        {
            ref bool answer = ref CollectionsMarshal.GetValueRefOrAddDefault(_unmistakable, type.MethodTable, out bool known);
            return known ? answer : answer = Kinds.IsUnmistakable(type);
        }

        private bool IsRemoved(ClrObject item)
        {
            _removed ??= item.Type!.GetFieldByName(nameof(Payload.Removed))!;
            if (_emptied || _removed.Read<int>(item.Address, interior: false) != 0)
            {
                return true;
            }

            _owner ??= item.Type!.GetFieldByName(nameof(Payload.Owner))!;
            _sequence ??= item.Type!.GetFieldByName(nameof(Payload.Sequence))!;
            int owner = _owner.Read<int>(item.Address, interior: false);
            long sequence = _sequence.Read<long>(item.Address, interior: false);
            return owner < _low.Length && (sequence < _low[owner] || sequence >= _high[owner]);
        }

        private int PathId(int parent, string kind)
        {
            ref int id = ref CollectionsMarshal.GetValueRefOrAddDefault(_pathIds, (parent, kind), out bool exists);
            if (!exists)
            {
                id = _paths.Count;
                _paths.Add((parent, kind));
            }

            return id;
        }

        private string Describe(int path)
        {
            var kinds = new Stack<string>();
            for (int p = path; p >= 0; p = _paths[p].Parent)
            {
                kinds.Push(_paths[p].Kind);
            }

            return string.Join(" → ", kinds);
        }

        private static long[] Longs(ClrObject probe, string field)
        {
            ClrArray array = probe.ReadObjectField(field).AsArray();
            return array.Length == 0 ? [] : array.ReadValues<long>(0, array.Length) ?? [];
        }

        private static void Add(SortedDictionary<string, Tally> tallies, string kind, Tally one) =>
            tallies[kind] = tallies.GetValueOrDefault(kind) + one;

        /// <summary>The bytes an object takes on the heap: sizes are rounded up to 8.</summary>
        private static long Aligned(ulong size) => (long)((size + 7) & ~7UL);
    }

    /// <summary>Makes sure a walk never goes to a symbol server.</summary>
    private sealed class NoDownloads : IFileLocator
    {
        public string? FindElfImage(string fileName, SymbolProperties archivePrefix, ImmutableArray<byte> buildId, bool checkProperties) => null;

        public string? FindMachOImage(string fileName, SymbolProperties archivePrefix, ImmutableArray<byte> uuid, bool checkProperties) => null;

        public string? FindPEImage(string fileName, int buildTimeStamp, int imageSize, bool checkProperties) => null;

        public string? FindPEImage(string fileName, SymbolProperties archivePrefix, ImmutableArray<byte> buildIdOrUUID, OSPlatform originalPlatform, bool checkProperties) => null;
    }
}
