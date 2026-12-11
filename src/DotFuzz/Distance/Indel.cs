using System.Buffers;
using DotFuzz.Internal;

namespace DotFuzz.Distance;

/// <summary>
/// Computes insertion/deletion edit distance over UTF-16 code units.
/// A replacement therefore costs two operations.
/// </summary>
public static class Indel
{
    /// <summary>
    /// Returns the Indel distance, or <paramref name="scoreCutoff"/> + 1 when the
    /// exact distance is known to exceed the cutoff.
    /// </summary>
    /// <exception cref="OverflowException">The combined input length exceeds <see cref="int.MaxValue"/>.</exception>
    public static int Distance(
        ReadOnlySpan<char> left,
        ReadOnlySpan<char> right,
        int scoreCutoff = int.MaxValue
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(scoreCutoff);
        _ = ScoreMath.TotalLength(left.Length, right.Length);

        if (left.SequenceEqual(right))
        {
            return 0;
        }

        if (Math.Abs(left.Length - right.Length) > scoreCutoff)
        {
            return Exceeded(scoreCutoff);
        }

        TrimCommonAffixes(ref left, ref right);

        if (left.IsEmpty || right.IsEmpty)
        {
            var distance = left.Length + right.Length;
            return distance <= scoreCutoff ? distance : Exceeded(scoreCutoff);
        }

        // Building the match vector for the shorter input minimizes bitset width.
        if (left.Length > right.Length)
        {
            var temporary = left;
            left = right;
            right = temporary;
        }

        var result = BitParallelLcs.Distance(left, right, scoreCutoff);
        System.Diagnostics.Debug.Assert(
            result <= left.Length + right.Length || result == Exceeded(scoreCutoff)
        );
        return result;
    }

    /// <inheritdoc cref="Distance(ReadOnlySpan{char}, ReadOnlySpan{char}, int)"/>
    public static int Distance(string left, string right, int scoreCutoff = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return Distance(left.AsSpan(), right.AsSpan(), scoreCutoff);
    }

    internal static int Exceeded(int scoreCutoff) =>
        scoreCutoff == int.MaxValue ? int.MaxValue : scoreCutoff + 1;

    internal static int DynamicProgrammingDistance(
        ReadOnlySpan<char> pattern,
        ReadOnlySpan<char> text,
        int maximumDistance
    )
    {
        // The caller has already checked the combined length and ordered the inputs.
        var difference = text.Length - pattern.Length;
        if (difference > maximumDistance)
        {
            return Exceeded(maximumDistance);
        }

        // Every path needs at least 'difference' insertions. Each extra deletion
        // needs a compensating insertion, so only this diagonal band can qualify.
        var slack = Math.Min(pattern.Length, (maximumDistance - difference) / 2);
        int[]? rentedRow = null;
        try
        {
            Span<int> row =
                pattern.Length <= 1_024
                    ? stackalloc int[pattern.Length + 1]
                    : (rentedRow = ArrayPool<int>.Shared.Rent(pattern.Length + 1)).AsSpan(
                        0,
                        pattern.Length + 1
                    );

            for (var column = 0; column <= slack; column++)
            {
                row[column] = column;
            }

            for (var textIndex = 1; textIndex <= text.Length; textIndex++)
            {
                var first = Math.Max(1, textIndex - difference - slack);
                var last = Math.Min(pattern.Length, textIndex + slack);
                var diagonal = row[first - 1];

                // Outside the band, use the cost of deleting and reinserting
                // everything. This also prevents reads of stale pooled cells.
                row[first - 1] = textIndex + first - 1;
                if (textIndex + slack <= pattern.Length)
                {
                    row[last] = textIndex - 1 + last;
                }

                var lowerBound = textIndex + Math.Abs(textIndex - difference);
                for (var column = first; column <= last; column++)
                {
                    var above = row[column];
                    var value =
                        pattern[column - 1] == text[textIndex - 1]
                            ? diagonal
                            : Math.Min(above + 1, row[column - 1] + 1);
                    diagonal = above;
                    row[column] = value;

                    var remainingDifference = Math.Abs(
                        (pattern.Length - column) - (text.Length - textIndex)
                    );
                    lowerBound = Math.Min(lowerBound, value + remainingDifference);
                }

                if (lowerBound > maximumDistance)
                {
                    return Exceeded(maximumDistance);
                }
            }

            var distance = row[pattern.Length];
            return distance <= maximumDistance ? distance : Exceeded(maximumDistance);
        }
        finally
        {
            if (rentedRow is not null)
            {
                ArrayPool<int>.Shared.Return(rentedRow);
            }
        }
    }

    private static void TrimCommonAffixes(ref ReadOnlySpan<char> left, ref ReadOnlySpan<char> right)
    {
        var prefixLength = left.CommonPrefixLength(right);
        left = left[prefixLength..];
        right = right[prefixLength..];

        var suffixLength = 0;
        var maximumSuffixLength = Math.Min(left.Length, right.Length);
        while (
            suffixLength < maximumSuffixLength
            && left[^(suffixLength + 1)] == right[^(suffixLength + 1)]
        )
        {
            suffixLength++;
        }
        if (suffixLength != 0)
        {
            left = left[..^suffixLength];
            right = right[..^suffixLength];
        }
    }
}
