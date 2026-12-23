# Summary benchmarks

One small class for each structure: a few everyday operations at one size, each against the .NET type you would most
likely use without this library. They supply the "Performance" table on each structure's page in [docs](../../../docs).
In each class, the category is the table's row and the description is the contender.

The other benchmark classes go deeper, with more sizes and more alternatives.

```powershell
dotnet run -c Release --project benchmarks/Lacuna.Collections.Benchmarks -- --filter "*Summary*"
```

Iterations are kept to 100 ms, so the whole set takes minutes and not hours.
