# Plan: a monoid-augmented sorted dictionary

Status: all four phases done (see the results of [phase 1](#phase-1-result), [phase 2](#phase-2-result),
[phase 3](#phase-3-result) and [phase 4](#phase-4-result)). The four design decisions were settled on 2026-12-19:

1. Values are the monoid elements (option A): `AggregatingSortedDictionary<TKey, TValue, TOp>`.
2. The name is `AggregatingSortedDictionary`.
3. `MinLeft` is in version 1, using back links in the upper slots' unused `Prev` fields.
4. The skip-list code is shared: an internal engine under both dictionaries.

## Goal

A sorted dictionary that also answers "combine the values of every key in this range" in O(log n) expected,
for any `IMonoid<T>`, while keys are added and removed anywhere. `SegmentTree<T, TOp>` already does range
aggregates, but only over a fixed-length sequence of positions. This type does them over a changing set of
sparse keys: timestamps, prices, dates, version numbers.

```csharp
var readings = new AggregatingSortedDictionary<DateTime, double, MaxMonoid<double>>();
readings[t] = 71.5;                                       // O(log n), a late reading can land anywhere
double peak = readings.AggregateBetween(from, to);        // max over every key in [from, to], O(log n)
double all  = readings.Aggregate();                       // O(1)
int i = readings.MaxRight(0, total => total <= budget);   // prefix search, O(log n)
```

What it adds to `IndexableSortedDictionary<TKey, TValue>`: range aggregates by key and by index, the total in
O(1), and prefix and suffix search over aggregates (`MaxRight`, `MinLeft`).

## Shape of the type

**Decided (1): values are summaries (A).**

| | A. Value is the monoid element (chosen) | B. A measure policy maps each entry to a summary |
| --- | --- | --- |
| Declaration | `AggregatingSortedDictionary<TKey, TValue, TOp> where TOp : struct, IMonoid<TValue>` | `…<TKey, TValue, TSummary, TPolicy> where TPolicy : struct, IMeasure<TKey, TValue, TSummary>` |
| Ready-made monoids | Used directly: `…<DateTime, double, MaxMonoid<double>>` | Need an adapter type, so every declaration is long |
| Matches | `SegmentTree<T, TOp>` | Finger trees, rope libraries |
| Rich values (an `Order` with a customer name) | Store a record struct that is its own summary, as `LazySegmentTreeExample` does with `PriceSummary` | Natural |
| Memory | **No change** from `IndexableSortedDictionary`: the unused `Value` field of each upper-level slot holds that link's summary | One extra `TSummary` field in every slot |

A for version 1. B can be added later as a second public type over the same engine, because the engine is
written against a summary policy. B would need its own `TSummary` field per slot, or separate level-0 and
upper-level slot types.

**Decided (2): the name is `AggregatingSortedDictionary<TKey, TValue, TOp>`.** It is easy to find and says
what it adds. The alternatives were `AugmentedSortedDictionary`, and `IndexableSortedDictionary` at a third
generic arity, which .NET allows but which makes IntelliSense, search results and docs ambiguous.

## Data structure

Use the skip list behind `IndexableSortedDictionary`, generalising what it already does. Each forward link
at level i > 0 already stores its **width**, the number of entries it skips. Width is the count monoid.
Each link will also store its **summary**: `Combine` of the values of the entries from the link's own node
(inclusive) to its `Next` (exclusive). A level-0 link's summary is the node's own value, so it needs no
storage.

Invariant (added to `CheckInvariants`): every level-i link's summary equals the `Combine`, in order, of the
level-(i-1) links it spans.

Why a skip list rather than a balanced tree of keys (an AVL tree as in `IntervalTree`):

- Every other operation (floor/ceiling, rank, index access, range removal, bulk build, enumerators, views)
  already exists and is tested. A tree would need all of it again.
- Summaries fit in the slot layout with no extra memory (option A).
- Back links for `MinLeft` fit in the upper slots' unused `Prev` fields, again with no extra memory.
- Cost: bounds are expected, not worst case.

### Keeping summaries correct

Width updates rely on subtraction (`Width++`, `Width += link.Width - 1`). A general monoid has no inverse,
so a summary that changes is **recomputed** from the level below. With p = 1/4 that is about 4 `Combine`
calls per level, so about 2 log₂ n per update.

| Operation | Summaries to recompute |
| --- | --- |
| Insert | The new node's own links at levels 1 to h-1, and the split predecessor links. Then, at every higher level, the one link that now spans the new node |
| Remove | The predecessor links that absorb the removed node's links, and the links above it that spanned it |
| Set a value (indexer, `SetValueAtIndex`) | The node's own upper links, and the links above them that span it. The search path is already in the `update` array |
| `RemoveRange`, `RemoveBetween` (`SpliceOut`) | The one bridging link per level, after splicing. Still O(log n + k) |
| `AddRange` bulk build (`LinkSorted`) | Built level by level, bottom up: O(n) `Combine` calls in total |
| `Clear` | Nothing |

Upper-level back links (`Prev` at levels i > 0) are kept the same way as forward links: an O(1) update per
level on insert, remove and splice, and set in one pass by `LinkSorted`. The head's upper `Prev` fields hold
the last node on each level, mirroring `head[0].Prev`, so `MinLeft` from `Count` can start at the end. The
engine skips this upkeep when the augmentation is off, so `IndexableSortedDictionary` doesn't pay for it.

The head's level-0 `Value` holds the identity, so a head link's summary is folded the same way as any other
link's. Setting a value on an augmented list takes the full search path, because every link above the entry
must be recomputed; the unaugmented upsert still stops at the first cached key that matches.

The total is cached in a field and refreshed after each change from the top-level links (expected O(1)
links), so `Aggregate()` is O(1).

### Queries

- **Range aggregate** `[first, last)`: find the first entry (one search), then walk forward. At each node,
  take its highest link that doesn't pass the end, and fold that link's summary into the result. Upper
  slots already cache `Next`'s key, so the walk compares keys without loading the next node. Expected
  O(log n), the same argument as a search path. A test that counts `Combine` calls guards it (see Tests).
- **`MaxRight(int start, Predicate<T>)`**: the same walk, taking a link only while
  `predicate(Combine(acc, link.Summary))` holds. From index 0 it's a plain descent from the head.
  O(log n) expected, with the same rules as `SegmentTree.MaxRight`: true for the identity, and monotone.
- **`MinLeft(int end, Predicate<T>)`** (decided (3): in version 1): the mirror image of `MaxRight`, walking
  backwards along the upper-level back links, and folding each link's summary in on the *left*
  (`Combine(link.Summary, acc)`) to keep sequence order. From `Count` it's a descent from the last node.
  It answers look-backs from the newest entry, such as "the latest readings whose total stays within a
  budget". O(log n) expected, with the same predicate rules.

## Public API (version 1)

Everything `IndexableSortedDictionary<TKey, TValue>` has, with the same names, exceptions and complexity,
**except by-reference value access**: a write through a `ref` would skip recomputing summaries. So there's
no `…Marshal` class, and values change only through the indexer setter and `SetValueAtIndex` (both O(log n)).

New members:

| Member | Time | Notes |
| --- | --- | --- |
| `Aggregate()` | O(1) | The identity when empty |
| `AggregateBetween(TKey lowerKey, TKey upperKey)` | O(log n) expected | Both bounds inclusive, like `CountBetween` and `RemoveBetween`. Throws if lower > upper |
| `AggregateRange(int index, int count)`, `AggregateRange(Range)` | O(log n) expected | By position, like `SegmentTree.Aggregate(int, int)` |
| `MaxRight(int start, Predicate<TValue>)` | O(log n) expected | Largest `end` with `predicate(AggregateRange(start..end))`. Index-based, as in `SegmentTree`; `GetKeyAtIndex` turns the answer into a key |
| `MinLeft(int end, Predicate<TValue>)` | O(log n) expected | Smallest `start` with `predicate(AggregateRange(start..end))` |

Naming note: the methods by key and by index need different names. With `TKey = int`,
`Aggregate(TKey, TKey)` and `Aggregate(int, int)` would have the same signature, and C# silently picks the
`int` one. `IndexableSortedDictionary` avoids this the same way (`CountBetween` against `EnumerateRange`).
For half-open key ranges, callers combine `LowerBound` with `AggregateRange`.

## How the code is shared

**Decided (4): share an engine.**

Move the skip-list fields and algorithms out of `IndexableSortedDictionary` into an internal
`SkipListEngine<TKey, TValue, TAug>`. `TAug` is a static-abstract struct policy. `NoAugmentation.IsEnabled`
is a `const false`, so the JIT removes every summary and back-link branch from `IndexableSortedDictionary`;
`NoAugmentation` is a value type, so this holds even when the key and value are reference types. The public
classes are thin wrappers around the engine. Enumerators, the `Keys`/`Values` views, the debugger view and
`IndexableSortedDictionaryMarshal` reach the engine through their dictionary.

**Struct or class.** Start with a `struct` held in a non-`readonly` field, which adds no indirection. The
risk is a silent copy: a `readonly` field, or passing the engine by value, would make writes land on the
copy. So the engine is only ever used through the field itself or by `ref`. If the struct can't meet the
benchmark gate cleanly, use a sealed class, at the cost of one pointer lookup per operation.

**The gate.** Phase 1 changes no public API and must keep `IndexableSortedDictionary`'s benchmarks within
run-to-run noise (about ±10%). If neither form can, fall back to a copy of `IndexableSortedDictionary`
(about 1,900 lines, with every later fix made twice).

## Phases (one commit each)

1. **Extract the engine.** Move `IndexableSortedDictionary` onto `SkipListEngine<…, NoAugmentation>`. The
   existing unit and model tests pass unchanged, and the `IndexableSortedDictionary*` benchmarks are within
   noise of `main`.
2. **Maintain summaries in the engine.** Cover insert, remove, set value, splice and bulk build, plus the
   cached total, upper-level back links, and the `CheckInvariants` rules for both. Only internal tests at
   this stage.
3. **Public type and queries.** `AggregatingSortedDictionary<TKey, TValue, TOp>`, with `Aggregate`,
   `AggregateBetween`, `AggregateRange`, `MaxRight` and `MinLeft`, XML docs on every member, `DebuggerDisplay` and a
   debugger proxy.
4. **Tests, sample, README, benchmarks.** See below. (The sample moved to phase 3; see its result.)

## Phase 1 result

`IndexableSortedDictionary` now forwards to `Internal/SkipListEngine.cs` (a struct field), with the slot type in
`Internal/SkipListSlot.cs` and the policy in `Internal/SkipListAugmentation.cs`. Its public API and XML docs are
unchanged, and all 1,300 tests pass, including the model tests and `CheckInvariants`.

Benchmark gate: the nine `IndexableSortedDictionary` benchmarks at N = 1,000 and 100,000, run back to back on
`main` (52214e4) and on the branch, with the suite's usual job (in-process, 3 warmup and 10 measured iterations).

| Benchmark | N = 1,000 | N = 100,000 |
| --- | --- | --- |
| Add | +1.7% | -1.2% |
| Upsert (by ref) | -2.2% | -0.9% |
| TryGetValue | -17.1% | -4.8% |
| TryGetFloor | -22.9% | +1.7% |
| LowerBound (rank) | +2.1% | -3.2% |
| GetKeyAtIndex (select) | -4.2% | -8.5% |
| EnumerateBetween | -1.1% | +0.3% |
| TryRemoveMin + Add | +0.0% | +0.2% |
| foreach | +3.6% | -1.3% |

Negative is faster. Nothing is slower by more than 3.6%, inside the ±10% noise band, and allocations are
identical. The two large gains at N = 1,000 are most likely code layout or noise rather than a real
improvement, so the struct engine stays; no fallback to a class or a copy is needed.

## Phase 2 result

`SkipListEngine` keeps a summary in every upper-level slot's `Value`, a back link in every upper-level slot's
`Prev`, and the total in a field, when `TAug.IsEnabled`. `ISkipListAugmentation<TValue>` gained `Identity` and
`Combine`, and `MonoidAugmentation<TValue, TOp>` adapts any `IMonoid<TValue>`. Nothing public changed.

`CheckInvariants` now checks, for an augmented list, that every link's summary is the fold of the links one
level down that it spans, that every back link points at the node whose link points here (the head's at the
last node on that level), that the head holds the identity, and that the total is the fold of the top level.
For `IndexableSortedDictionary` it checks that all of these fields stay untouched, so its existing model
tests now also guard that the upkeep is switched off.

New internal tests (`SkipListEngineAugmentationTests`, 13 tests; 1,313 in all, all passing):

- Model tests over every mutating engine method, with `SumMonoid<int>` and with string concatenation (not
  commutative), comparing the cached total with a brute-force fold after every step.
- Edge cases: empty, `Clear`, removing everything, several levels built one at a time and in bulk.
- Combine counts at n = 2^16: about 39 per insert, 39 per set and 40 per remove (2.4 log₂ n), and exactly 1
  per entry for a bulk build. The test fails above 4 log₂ n per update or 2 per bulk-built entry.
- Breaking the upkeep on purpose (skipping one recompute on insert, or one back link on remove) fails 11 to
  12 of the 13 tests.

Cost to `IndexableSortedDictionary`: none. The test is the JIT's output rather than timings. A small program
calling its lookup and write paths was run against phase 1 (60ac095) and phase 2 with full optimisation.
`FindNode` compiled to identical instructions (280 bytes), and `InsertAfterPredecessors`, `Unlink`,
`SpliceOut`, `TrimLevels` and `LinkSorted` to the same sizes (981, 268, 435, 59 and 1,046 bytes), so every
augmentation branch is removed. The listing first showed that `SetValue` and `SetValueAtIndex` were no
longer inlined, because the unused augmented branch made their IL too large. Moving that branch into
separate methods brought back the inlining.

The same nine benchmarks were also run back to back on both builds, and the four lookups twice more,
alternating. Writes, enumeration and allocations were within ±4%. The lookups moved by up to ±20% in both
directions between runs: phase 1's own Floor time went from 13 ns to 27 ns from one run to the next. Timings
on this machine can't separate changes smaller than that, which is why the machine code is the evidence.

## Phase 3 result

`AggregatingSortedDictionary<TKey, TValue, TOp>` (four partial files, like `IndexableSortedDictionary`) has that
type's whole public API except by-reference access, plus `Aggregate()`, `AggregateBetween`, `AggregateRange`
(by index and by `Range`), `MaxRight` and `MinLeft`, with the same argument checks and exceptions as
`SegmentTree`. It has `DebuggerDisplay` with the aggregate, and its own three-parameter debugger proxies for
the dictionary and its key and value views: a proxy must have the same type parameters as its target.

The queries live in the engine:

- `AggregateRange` and `AggregateBetween` find the first entry, then fold forward, at each node taking its
  highest link whose width doesn't pass the end of the range. A range of every entry returns the cached total.
- `MaxRight` walks forward from the start (from the head for index 0), trying each node's links from the
  highest down. After a link fails on level i, every node in its span has height at most i, so the levels
  tried only fall from then on.
- `MinLeft` is the mirror image along the back links, folding each summary in on the left. From `Count` it
  starts at the head, whose back links point at the last node on each level.

Tests so far (`AggregatingSortedDictionaryTests`, 5 tests; 1,319 in all, all passing): every range of
dictionaries of 0 to 40 entries, random key ranges over 3,000 entries, and `MaxRight` and `MinLeft` against
linear scans for a length predicate and a content predicate (all with string concatenation, so order
matters), plus a sum model with updates between queries, and the argument checks.

The sample (a building's power meter, with a custom peak-and-energy monoid) was written now rather than in
phase 4, because `SamplesSmokeTests.EveryPublicStructure_HasAnExample` requires an example for every public
type. Its output was checked by hand and is pinned in the smoke tests.

## Phase 4 result

- **Model tests** (`AggregatingSortedDictionaryModelTests`, 10 tests): 20,000 random operations over every
  member against a `SortedList`, with `SumMonoid<long>` and with string concatenation. They compare `Aggregate()`
  with a brute-force fold after every step, `AggregateRange` and `AggregateBetween` with folds of the model, and
  `MaxRight` and `MinLeft` with incremental linear scans, and call `CheckInvariants` every 250 steps.
- **Combine-count test** at n = 2^16: about 34 combines per `AggregateRange`, 28 per `AggregateBetween` and 32 per
  search, with 33 predicate calls per search (about 2 log₂ n each). The test fails above 4 log₂ n.
- **README:** a section in the usual layout, a row in the structure table and in "When they pay off", a pointer
  in "`IndexableSkipList` or `IndexableSortedDictionary`?", a note on the shared engine in
  `IndexableSortedDictionary`'s design choices, and the `IMonoid<T>` note now names this type. A test checks the
  results stated in the section's API example.
- **Benchmarks** (`AggregatingSortedDictionaryQueryBenchmarks`, `AggregatingSortedDictionaryMixedBenchmarks`,
  N = 10³, 10⁵ and 10⁶): figures and conclusions are in the README. In short, wide windows over changing keys
  are 46× faster than `SortedList`'s binary search and loop at 10⁵ keys, and 75–390× at 10⁶ in the mixed
  workloads. Narrow windows are 3–5× slower than that loop, and a static `SegmentTree` is 2–4× faster when keys
  never change.

After phase 4: ready-made statistics monoids in `StatisticsMonoids.cs`: `MeanMonoid` and `VarianceMonoid` (Chan's
parallel formula), `ArgMaxMonoid` and `ArgMinMonoid` (first of equal values wins, like `MaxBy`), and `OhlcMonoid`, each
with a summary record struct. They are documented under "Statistics" in the README's `IMonoid<T>` section, tested in
`StatisticsMonoidTests` (laws, numerics, and windows of an `AggregatingSortedDictionary` against brute force), and shown
in the `AggregatingSortedDictionaryStatistics` sample.

Then: more standard monoids (`AnyMonoid`, `AllMonoid`, `MinMaxMonoid`, `MaxCountMonoid`, `MinCountMonoid`,
`FirstLastMonoid`, `WeightedMeanMonoid`, `RegressionMonoid`), samples that use every ready-made monoid, the custom sample
monoids rewritten as values that are their own monoid (`SegmentTree<Runs, Runs>`), and an order-statistics sample:
keyed by value with counts and `SumMonoid`, `MaxRight` is select and `AggregateBetween` is rank, which gives exact
percentiles of a changing collection.

Then: named order-statistic recipes, `OrderStatisticExtensions`. Order statistics are not a new monoid or a new type
but a use of this one: weights per key with `SumMonoid<TWeight>`, for any `INumber<TWeight>`. A second layer of
extension methods names the common queries: `GetKeyAtRank`/`IndexOfRank` (select, `MaxRight`), `WeightBelow`/
`WeightAtOrBelow` (rank, `AggregateRange` up to `LowerBound`/`UpperBound`), `GetQuantile` (nearest rank, with
`double` and `decimal` overloads so that counts get exact ranks from `0.95m`), `GetMedian` (computed as
`w < total - w`, so exact and free of overflow), and `AddWeight`/`RemoveWeight`. They use only public members,
so they can't break the summaries. Decisions:

- **No `Select` method,** which would collide with LINQ on this `IEnumerable`; the names follow `GetKeyAtIndex` and
  `LowerBound`/`UpperBound`.
- **Weights must not be negative, and that is documented rather than checked,** since checking costs O(n). The
  recipes keep it (they never store a zero or a negative weight). A zero set through the indexer is never
  selected; a negative one makes the answers unspecified but leaves the dictionary valid.
- **Selects are clamped to the last index.** With `double` weights the running total that `MaxRight` builds
  rounds in a different order from `Aggregate()`, so a rank equal to the total can fall just past the end. A test
  shows this happens.
- **Not built:** `Try` variants for an empty window. (`SortedBag<T>` came later: see below.)

Then: threshold searches for `MaxMonoid`, `ThresholdSearchExtensions`. `IndexOfFirstAtLeast(threshold, startIndex)`
is `MaxRight(startIndex, max => max < threshold)`, and `IndexOfLastAtLeast(threshold, startIndex)` is
`MinLeft(startIndex + 1, …) - 1`. Decisions:

- **`List<T>.FindIndex` and `FindLastIndex` conventions,** not `MaxRight`/`MinLeft`'s: -1 for none, an inclusive
  backward start index, and their start-index exceptions. The model test compares results and exceptions with
  `List<T>` directly.
- **The threshold comes first,** as the item does in `IndexOf(item, index)`. With `start` first, `int` values made
  `IndexOfFirstAtLeast(3, 90)` and `IndexOfFirstAtLeast(90, 3)` both compile.
- **A threshold at or below the identity** (`T.MinValue`, or −∞) is met by every value. The predicate would reject
  the identity there, so it is answered directly instead of calling `MaxRight`. A NaN threshold throws
  `ArgumentOutOfRangeException`.
- **NaN values stop a search,** because `MaxMonoid` propagates NaN and nothing past one can be seen.
- **Then the minimum and keys.** `MinMonoid` has the same four overloads named `AtMost`, with `min > x` as the
  predicate. Each search also has a version by key, `TryGetFirstAtLeast(x, fromKey, out entry)` and the like,
  shaped like `TryGetCeiling`/`TryGetFloor`: an inclusive start key that need not be present, `false` for none. A key
  is turned into an index with `LowerBound` going forwards and `UpperBound - 1` going backwards. All sixteen share
  two private searches (first and last) that take the predicate and the "every value meets it" flag, so the
  identity and NaN rules are written once.
- **Key parameters say their direction:** `fromKey` for the forward searches (`TryGetFirst*`) and `throughKey` for the
  backward ones (`TryGetLast*`), both inclusive. (First built as `startKey` in both directions; see the naming
  decisions below.) The index forms keep `startIndex` both ways, as `List<T>.FindIndex` and `FindLastIndex` do.
- **Not built:** budgets with `SumMonoid`, and both directions on `MinMaxMonoid`. (`AnyMonoid` searches came later:
  see the naming decisions below.)

Then: find every match, `EnumerateMatches`, `EnumerateMatchesRange` and `EnumerateMatchesBetween`, the third query of an
augmented structure after folding a range and searching for one boundary. It lists every entry in a range whose value
passes a predicate, skipping each link whose summary the predicate rules out, as `IntervalTree`'s overlap queries skip
subtrees by their max end point. The engine's `NextMatch` reuses `MaxRight`'s level handling: at each node take the
highest link that fits in the range (`FoldForward`'s rule); jump past it if the predicate rejects its summary, otherwise
drop a level; at level 0 test the entry. Decisions:

- **One predicate, sound by contract:** false for a run's summary must imply false for every value in it. The result
  is exactly the filtered window; an unsound predicate can only miss entries, never add one, because each result was
  tested on its own value. The predicate never sees the identity: a head link to the first node spans no entry, so the
  walk steps over it without a call (the first version tested it, and the model test caught the identity).
- **Cost:** O((k + 1) log n) expected predicate calls when the predicate is exact on summaries. At p = 1/4 the cost
  test measures at most 2.94 (k + 1) log₂ n at n = 2^14 and 2^16 (it fails above 6). A loose predicate tests each
  link at most once, about 4/3 calls per entry.
- **Lazy struct enumerable,** `MatchEnumerable`/`MatchEnumerator`, version-checked like `RangeEnumerable`. Between
  `MoveNext` calls the walk keeps only a node and a budget (positions to the end of the range, one more while at the
  head), never a part-way descent. So a value changed during enumeration is simply seen as it is now, and a predicate
  that throws leaves the enumerator usable.
- **Names:** first `EnumerateWhere`, then renamed `EnumerateMatches` (see the naming decisions below); the forms by index and key take the
  `AggregateRange`/`AggregateBetween` suffixes. No `Range` overload (`EnumerateRange` has none) and no index form
  (`IndexOfKey` per match keeps the bound).
- **Recipes:** `EnumerateAtLeast*` (`MaxMonoid`), `EnumerateAtMost*` (`MinMonoid`) and `EnumerateTrue*`
  (`AnyMonoid`). The threshold tests are `!(v < x)` and `!(v > x)`: with `v >= x`, a run whose maximum is NaN would be
  skipped along with its real matches.
- **Benchmark** (`AggregatingSortedDictionaryEnumerateMatchesBenchmarks`, windows of N / 10 entries, values uniform in
  [0, 1000)): with 0.1% of values matching it is 12–16× faster
  than scanning the same dictionary's window and 2–4× faster than `SortedList`'s binary search and loop at 10⁵ and
  10⁶ keys. With 50% matching it is 1.2–1.9× slower than the dictionary's own scan and 2–3× slower than
  `SortedList`, because it descends everywhere. Figures are in the README.

Possible follow-up: `AggregateBetween` makes three passes (two key searches, then the fold). Folding during the
search for the upper key would save one, which matters most for narrow windows.

### Naming decisions

Settled with the user after the recipes and find-every-match had landed:

- **`EnumerateWhere` became `EnumerateMatches`** (and `…Range`, `…Between`). LINQ's `Where` takes any predicate; this
  one must also be false only for summaries of runs with no match, and a predicate that breaks the rule silently
  returns part of the answer. A name borrowed from LINQ hid that. `MatchEnumerable` and `MatchEnumerator` keep their
  names, which now line up with the method.
- **`startKey` became `fromKey` (forward) and `throughKey` (backward)** on the by-key threshold searches, because one
  name for both directions read as "search forward from here" in both.
- **`AnyMonoid` got single-position searches** to close the gap beside `EnumerateTrue*`: `IndexOfFirstTrue`,
  `IndexOfLastTrue`, `TryGetFirstTrue` and `TryGetLastTrue`, with the same overloads as the `AtLeast` family. They are
  `MaxRight(start, any => !any)` and its mirror.

### `SortedBag<T>`

A counted sorted multiset over `AggregatingSortedDictionary<T, long, SumMonoid<long>>` and the order-statistic
recipes. It reverses an older README decision that a counted multiset was left out because `IndexableSkipList<T>`
already is a multiset and `SortedDictionary<T, int>` covers counting: neither gives rank, select or quantiles over the
copies in O(log d) for d distinct values, which is what the bag is for. Decisions:

- **It enumerates `(value, count)` pairs** (chosen by the user over enumerating every copy): `Count` is the number of
  distinct values, so it implements `IReadOnlyCollection<KeyValuePair<T, long>>`, and `TotalCount` (`long`) counts
  copies. Enumerating every copy would cost O(copies) and could not report a `long` count through `ICollection<T>`.
- **Positions count copies and are zero-based:** `GetAt(i)` for `i` in `[0, TotalCount)`, with `CountBelow(x)` and
  `CountAtOrBelow(x)` bounding x's copies, as `LowerBound` and `UpperBound` do in `IndexableSkipList<T>`. `GetAt` is
  `MaxRight(0, c => c <= i)`; the quantiles and the median call the recipes.
- **Counts are `long` and checked against `long.MaxValue`.** `Add(x, 0)` and `Remove(x, 0)` do nothing; a negative
  count throws. `Remove(x, n)` removes at most what is there and returns how many it removed, unlike
  `RemoveWeight`, which throws, because `bool Remove(x)` already treats a missing copy as an answer, not an error.
- **Its own exceptions:** null arguments name the bag's parameters (`item`, `value`), and an empty bag throws
  "The bag is empty." from `GetQuantile` and `GetMedian`, where the recipes speak of the total weight.
- **Changing a count is not a structural change:** setting an existing key's value in the dictionary does not bump
  its version, so an enumerator survives `Add` or `Remove` on a value that stays, as with `Dictionary<TKey, TValue>`.
  Adding a new value or removing one invalidates it.
- **Not built:** an indexer (it would read as a count lookup), range enumeration (`EnumerateBetween`), `Reverse`, and
  weighted counts, which stay with the dictionary and the recipes.

## Tests

- **Back links:** `CheckInvariants` checks that every upper-level `Prev` is the node whose link at that level
  points here, and that they're left alone when the augmentation is off.
- **Model test**, like `IndexableSortedDictionaryModelTests`: random operations compared with a
  `SortedList` plus brute-force folds. Run it twice: once with `SumMonoid<int>`, and once with a
  non-commutative monoid (string concatenation, or `MaxWithCount`) so any combining out of order fails.
  Call `CheckInvariants` every few hundred steps.
- **Combine-count test:** a counting monoid over 2^16 entries. The mean `Combine` calls per insert, remove
  and range query must stay under c·log₂ n, which pins down the expected-O(log n) claims.
- **`MaxRight` and `MinLeft`:** compare with a linear scan for random monotone predicates, including the identity and
  empty-range edge cases.
- **Unchanged API:** every existing `IndexableSortedDictionary` test still passes after phase 1.

## Sample and documentation

- Sample `AggregatingSortedDictionary`: sensor readings keyed by timestamp, with late readings inserted
  into the past and the peak in any time window. Also a prefix search: "when did the day's energy use pass
  the budget?". The `<remarks>` say why `SegmentTree` doesn't fit: the keys are sparse and arrive out of
  order.
- README section with the usual layout (example, API and complexity, .NET conventions, design choices,
  benchmarks). Update the `IMonoid<T>` section, which already says later augmented structures will take
  the same interface.

## Benchmarks

`AggregatingSortedDictionary<Scenario>Benchmarks`, with baselines:

- `SortedDictionary` plus a LINQ fold over `EnumerateBetween`-style scans (what people do today).
- `IndexableSortedDictionary` plus `EnumerateBetween` and a fold (the same structure without summaries).
- An offline `SegmentTree` over index-compressed keys, for the static case, to show the cost of handling
  dynamic keys.

Scenarios: a mix of inserts and range queries at n = 10³, 10⁵ and 10⁶, and query-heavy against
update-heavy workloads.

## Risks

- The forward-walk range query must be shown to be O(log n) expected in practice. The combine-count test
  covers this.
- With p = 1/4, updates cost about 2 log₂ n `Combine` calls against about log₂ n for an AVL tree. That's
  fine for cheap monoids, but worth measuring for heavy ones such as `BigInteger` gcd.
- Phase 1 touches a mature type. Keep it behaviour-neutral and land it separately, so it can be reverted
  on its own.
