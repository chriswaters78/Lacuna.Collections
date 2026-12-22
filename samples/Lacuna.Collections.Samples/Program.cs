// Usage:
//   dotnet run --project samples/Lacuna.Collections.Samples              lists the examples
//   dotnet run --project samples/Lacuna.Collections.Samples -- RadixHeap runs one example
//   dotnet run --project samples/Lacuna.Collections.Samples -- all       runs every example

using System.Globalization;
using Lacuna.Collections.Samples;

// The output is the same on every machine: numbers and times use the invariant culture.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length == 0)
{
    ListExamples(Console.Out);
    return 0;
}

if (string.Equals(args[0], "all", StringComparison.OrdinalIgnoreCase))
{
    foreach (Example example in Examples.All)
    {
        Console.WriteLine($"=== {example.Name}: {example.Scenario}");
        example.Run(Console.Out);
        Console.WriteLine();
    }

    return 0;
}

if (Examples.Find(args[0]) is not { } chosen)
{
    Console.Error.WriteLine($"There is no example called '{args[0]}'.");
    ListExamples(Console.Error);
    return 1;
}

Console.WriteLine($"=== {chosen.Name}: {chosen.Scenario}");
chosen.Run(Console.Out);
return 0;

static void ListExamples(TextWriter writer)
{
    writer.WriteLine("Examples (pass a name to run one, or 'all'):");
    int width = Examples.All.Max(e => e.Name.Length);
    foreach (Example example in Examples.All)
    {
        writer.WriteLine($"  {example.Name.PadRight(width)}  {example.Scenario}");
    }
}
