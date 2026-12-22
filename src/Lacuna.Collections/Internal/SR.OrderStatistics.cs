namespace Lacuna.Collections.Internal;

internal static partial class SR
{
    internal const string RankOutOfRange = "The rank must be greater than zero and less than or equal to the dictionary's total weight.";
    internal const string QuantileOutOfRange = "The quantile must be greater than zero and less than or equal to one.";
    internal const string WeightNotPositive = "The weight must be greater than zero and finite.";

    /// <summary>Format item {0} is the key's current weight.</summary>
    internal const string WeightExceedsStored = "The weight must be less than or equal to the key's weight, {0}.";
    internal const string TotalWeightZero = "The dictionary's total weight is zero.";
    internal const string ThresholdIsNaN = "The threshold must not be NaN.";
    internal const string WeightOverflow = "Adding the weight would overflow the key's weight or the dictionary's total weight.";
    internal const string BagEmpty = "The bag is empty.";
    internal const string BagOverflow = "The bag would hold more than Int64.MaxValue copies.";
    internal const string BagIndexOutOfRange = "The index must be non-negative and less than the bag's total count.";
}
