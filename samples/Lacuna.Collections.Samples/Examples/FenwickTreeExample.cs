namespace Lacuna.Collections.Samples;

/// <summary>Order counts per day of the month, with month-to-date totals and late corrections.</summary>
/// <remarks>
/// The dashboard asks for running totals all day while orders, cancellations and corrections keep changing
/// the counts of past days. A plain array makes each total O(n); an array of running totals makes each
/// correction O(n). A Fenwick tree does both in O(log n), in one array the size of the month.
/// </remarks>
public static class FenwickTreeExample
{
    public static void Run(TextWriter output)
    {
        // Orders on days 1 to 14 of a 30-day month; index 0 is day 1.
        int[] firstTwoWeeks = [12, 9, 15, 7, 11, 4, 3, 14, 10, 13, 8, 12, 5, 2];
        var orders = new FenwickTree<int>(30);
        for (int day = 1; day <= firstTwoWeeks.Length; day++)
        {
            orders.Add(day - 1, firstTwoWeeks[day - 1]);
        }

        output.WriteLine($"Month to date (days 1-14): {orders.PrefixSum(14)} orders");
        output.WriteLine($"Week 2 (days 8-14):        {orders.RangeSum(7, 7)} orders");

        // Late corrections touch past days: three orders on day 4 were cancelled, and day 9's count was
        // re-imported. Each is one O(log n) update; every running total stays correct.
        orders.Add(3, -3);
        orders[8] = 16;   // sets day 9 by adding the difference
        output.WriteLine($"After corrections, days 1-14: {orders.PrefixSum(14)} orders; day 4 now {orders[3]}, day 9 now {orders[8]}");

        // A binary search over the running totals: the first day on which the month passed 100 orders.
        int index = orders.LowerBound(100);
        output.WriteLine($"The month reached 100 orders on day {index + 1} (running total {orders.PrefixSum(index + 1)}).");

        // Today's orders arrive one at a time; the totals are always current.
        orders.Add(14, 6);
        output.WriteLine($"Day 15 so far: {orders[14]}; month to date: {orders.PrefixSum(15)}");
    }
}
