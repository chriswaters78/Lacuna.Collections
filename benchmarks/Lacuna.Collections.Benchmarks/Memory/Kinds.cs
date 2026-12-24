using Microsoft.Diagnostics.Runtime;

namespace Lacuna.Collections.Benchmarks.Memory;

/// <summary>Sorts heap objects into the kinds the report shows, by type name and by what refers to them.</summary>
internal static class Kinds
{
    public const string Item = "item";
    public const string Value = "value";
    public const string Text = "string";
    private const string Channel = "channel objects";

    public static string Of(ClrType type, string? parentKind)
    {
        string name = type.Name ?? "?";
        if (name == typeof(Payload).FullName) return Item;
        if (name == typeof(PayloadValue).FullName) return Value;
        if (name == "System.String") return Text;
        if (Unmistakable(name) is { } kind) return kind;

        // Plain arrays and objects say what they are only through what holds them.
        if (name.StartsWith("System.Threading.Channels.", StringComparison.Ordinal) || (parentKind == Channel && !type.IsArray)) return Channel;
        return (parentKind, name) switch
        {
            (Channel, _) => "ring slots",
            ("collection object", "System.Object") => "locks",
            ("table", "System.Int32[]") => "table: copy progress or per-lock counts",
            ("table", "System.Object[]") => "locks",
            ("locks", "System.Object") => "locks",
            _ => "other: " + Short(name) + (type.IsArray ? "[]" : ""),
        };
    }

    /// <summary>Whether a type belongs only to the collections under test or to their items, wherever it is met.</summary>
    public static bool IsUnmistakable(ClrType type) =>
        type.Name is { } name
        && (name.StartsWith("Lacuna.", StringComparison.Ordinal) || name.Contains(nameof(Payload), StringComparison.Ordinal))   // not the runtime's own dictionaries
        && (name == typeof(Payload).FullName || name == typeof(PayloadValue).FullName || Unmistakable(name) is not null);

    private static string? Unmistakable(string name)
    {
        bool array = name.EndsWith("[]", StringComparison.Ordinal);
        string own = Short(name);
        bool ours = name.StartsWith("Lacuna.Collections.LockFree", StringComparison.Ordinal)
            || name.StartsWith("Lacuna.Collections.Internal.", StringComparison.Ordinal);
        if (ours)
        {
            return own switch
            {
                "Entry" => array ? "slot array" : "entry",
                "Table" => "table",
                "StripedCounter" => "counter",
                "PaddedInt64" => "counter cells",
                "ValueState" => "state object",
                "Segment" => "segment",
                "Cell" => "segment cells",
                "Slot" => "ring slots",
                "Exchanger" => "elimination array",
                "Node" => array ? "elimination array" : "node",
                _ => own.StartsWith("LockFree", StringComparison.Ordinal) ? "collection object" : null,
            };
        }

        if (name.StartsWith("System.Collections.Concurrent.", StringComparison.Ordinal))
        {
            return own switch
            {
                "VolatileNode" => "slot array",
                "Tables" => "table",
                "Slot" => "segment cells",
                "ConcurrentQueueSegment" => "segment",
                "Node" => "node",
                "ConcurrentQueue" or "ConcurrentStack" or "ConcurrentDictionary" => "collection object",
                _ => null,
            };
        }

        return null;
    }

    /// <summary>A type's own name: no namespace, enclosing type, type arguments or array brackets.</summary>
    private static string Short(string name)
    {
        int depth = 0;
        int start = 0;
        int end = -1;
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c == '<' || c == '[')
            {
                if (depth++ == 0 && end < 0) end = i;
            }
            else if (c == '>' || c == ']')
            {
                depth--;
            }
            else if (depth == 0 && (c == '.' || c == '+'))
            {
                start = i + 1;
                end = -1;
            }
        }

        string own = end < 0 ? name[start..] : name[start..end];
        int tick = own.IndexOf('`', StringComparison.Ordinal);
        return tick < 0 ? own : own[..tick];
    }
}
