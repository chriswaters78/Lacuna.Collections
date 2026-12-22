using System.Runtime.CompilerServices;

namespace Lacuna.Collections.Internal;

/// <summary>Argument checks and copying shared by the collections' constructors and <c>CopyTo</c> members.</summary>
internal static class CollectionHelpers
{
    /// <summary>
    /// Returns the number of items in <paramref name="collection"/> if it is known without enumerating, otherwise 0,
    /// for a constructor that sizes its storage before it adds the items.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="collection"/> is <see langword="null"/>.</exception>
    internal static int GetCountIfKnown<T>(IEnumerable<T> collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return collection.TryGetNonEnumeratedCount(out int count) ? count : 0;
    }

    /// <summary>
    /// Checks that <paramref name="index"/> and <paramref name="count"/> describe a range inside a collection of
    /// <paramref name="size"/> items, with the exceptions <see cref="List{T}.GetRange(int, int)"/> documents.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void ValidateRange(int index, int count, int size)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (size - index < count)
        {
            ThrowHelper.ThrowInvalidOffsetLength();
        }
    }

    /// <summary>
    /// Checks the arguments of a <c>CopyTo(T[] array, int arrayIndex)</c> that copies
    /// <paramref name="count"/> items, with the exceptions <see cref="List{T}.CopyTo(T[], int)"/> documents.
    /// </summary>
    internal static void ValidateCopyToArguments<T>(int count, T[] array, int arrayIndex)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentOutOfRangeException.ThrowIfNegative(arrayIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(arrayIndex, array.Length);
        if (array.Length - arrayIndex < count)
        {
            ThrowHelper.ThrowArrayTooSmall();
        }
    }

    /// <summary>
    /// Implements the non-generic <see cref="System.Collections.ICollection.CopyTo(Array, int)"/> for a
    /// collection of <paramref name="count"/> items. A <typeparamref name="T"/>[] destination goes through
    /// the source's own <see cref="ICollection{T}.CopyTo"/> when it has one; an <see cref="object"/>[] (or
    /// any array whose element type every item converts to) is filled item by item.
    /// </summary>
    /// <remarks>Not for hot paths: the non-generic interface boxes the source's enumerator.</remarks>
    internal static void CopyTo<T>(IEnumerable<T> items, int count, Array array, int index)
    {
        ArgumentNullException.ThrowIfNull(array);
        if (array.Rank != 1)
        {
            throw new ArgumentException(SR.MultiDimensionalArray, nameof(array));
        }

        if (array.GetLowerBound(0) != 0)
        {
            throw new ArgumentException(SR.NonZeroLowerBound, nameof(array));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, array.Length);
        if (array.Length - index < count)
        {
            ThrowHelper.ThrowArrayTooSmall();
        }

        if (array is T[] typed)
        {
            if (items is ICollection<T> collection)
            {
                collection.CopyTo(typed, index);
                return;
            }

            foreach (T item in items)
            {
                typed[index++] = item;
            }

            return;
        }

        if (array is not object?[] objects)
        {
            ThrowHelper.ThrowIncompatibleArrayType();
            return;
        }

        try
        {
            foreach (T item in items)
            {
                objects[index++] = item;
            }
        }
        catch (ArrayTypeMismatchException)
        {
            ThrowHelper.ThrowIncompatibleArrayType();
        }
    }

    /// <summary>
    /// Like <see cref="Range.GetOffsetAndLength(int)"/>, but the <see cref="ArgumentOutOfRangeException"/> it
    /// throws names the <c>range</c> parameter, as the public members that take a <see cref="Range"/> document.
    /// </summary>
    internal static (int Index, int Count) GetOffsetAndLength(Range range, int length)
    {
        int start = range.Start.GetOffset(length);
        int end = range.End.GetOffset(length);
        if ((uint)end > (uint)length || (uint)start > (uint)end)
        {
            throw new ArgumentOutOfRangeException(nameof(range));
        }

        return (start, end - start);
    }
}
