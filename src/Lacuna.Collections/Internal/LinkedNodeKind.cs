namespace Lacuna.Collections.Internal;

/// <summary>Distinguishes a linked list's element nodes from its sentinel.</summary>
internal enum LinkedNodeKind : byte
{
    /// <summary>A node that holds an element.</summary>
    Element,

    /// <summary>The sentinel of a list whose ends do not wrap around.</summary>
    Sentinel,

    /// <summary>The sentinel of a circular list.</summary>
    CircularSentinel,
}
