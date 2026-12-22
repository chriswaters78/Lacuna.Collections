using System.Diagnostics.CodeAnalysis;

namespace Lacuna.Collections.Internal;

/// <summary>
/// Reports a broken structural invariant from a collection's <c>CheckInvariants</c> method (in its
/// <c>.Diagnostics.cs</c> file), which the tests call after every operation. Every collection words
/// the failure the same way: "&lt;collection&gt; invariant violated: &lt;message&gt;".
/// </summary>
internal static class Invariant
{
    /// <summary>Throws <see cref="InvalidOperationException"/> if <paramref name="condition"/> is false.</summary>
    /// <param name="condition">The invariant.</param>
    /// <param name="collection">The collection's name as it reads in a sentence, such as "Skip list".</param>
    /// <param name="message">What is wrong.</param>
    internal static void Require([DoesNotReturnIf(false)] bool condition, string collection, string message)
    {
        if (!condition)
        {
            Fail(collection, message);
        }
    }

    /// <summary>Throws <see cref="InvalidOperationException"/> for a broken invariant.</summary>
    [DoesNotReturn]
    private static void Fail(string collection, string message) =>
        throw new InvalidOperationException(collection + " invariant violated: " + message);
}
