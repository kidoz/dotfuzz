using System.Text;
using DotFuzz.Distance;

namespace DotFuzz.Cached;

internal sealed class CompiledIndelPattern
{
    private const int MaxLinearCountLength = 80;
    private readonly string _pattern;
    private readonly int[] _lookupKeys;
    private readonly int[] _lookupIndices;
    private readonly ulong[] _characterMasks;

    public CompiledIndelPattern(string pattern)
    {
        _pattern = pattern;
        Length = pattern.Length;
        _lookupKeys = [];
        _lookupIndices = [];
        _characterMasks = [];

        if (pattern.Length == 0)
        {
            return;
        }

        var uniqueCount = CountDistinct(pattern);

        var blockCount = (pattern.Length + 63) >>> 6;
        if (!BitParallelLcs.TryGetMaskWordCount(uniqueCount, blockCount, out var maskWordCount))
        {
            return;
        }

        var lookupCapacity = BitParallelLcs.HashCapacity(uniqueCount);
        _lookupKeys = new int[lookupCapacity];
        _lookupIndices = new int[lookupCapacity];
        var lookupMask = lookupCapacity - 1;
        var nextIndex = 0;
        _characterMasks = new ulong[maskWordCount];
        for (var index = 0; index < pattern.Length; index++)
        {
            var key = pattern[index] + 1;
            var slot = BitParallelLcs.FindSlot(_lookupKeys, lookupMask, key);
            if (_lookupKeys[slot] == 0)
            {
                _lookupKeys[slot] = key;
                _lookupIndices[slot] = nextIndex++;
            }

            var characterIndex = _lookupIndices[slot];
            _characterMasks[(characterIndex * blockCount) + (index >>> 6)] |= 1UL << (index & 63);
        }
    }

    public int Length { get; }

    public int Distance(ReadOnlySpan<char> text, int maximumDistance)
    {
        if (_characterMasks.Length == 0)
        {
            // Reuse affix trimming and let a shorter candidate supply the masks.
            return Indel.Distance(_pattern.AsSpan(), text, maximumDistance);
        }

        if (_pattern.AsSpan().SequenceEqual(text))
        {
            return 0;
        }

        return BitParallelLcs.Distance(
            Length,
            text,
            _lookupKeys,
            _lookupIndices,
            _characterMasks,
            maximumDistance
        );
    }

    private static int CountDistinct(ReadOnlySpan<char> pattern)
    {
        var ascii = Ascii.IsValid(pattern);
        if (!ascii && pattern.Length <= MaxLinearCountLength)
        {
            Span<char> distinct = stackalloc char[pattern.Length];
            var count = 0;
            foreach (var character in pattern)
            {
                if (!distinct[..count].Contains(character))
                {
                    distinct[count++] = character;
                }
            }

            return count;
        }

        // One bit per possible code unit. ASCII needs only the first two words.
        Span<ulong> seen = stackalloc ulong[ascii ? 2 : (char.MaxValue / 64) + 1];
        seen.Clear();
        var uniqueCount = 0;
        foreach (var character in pattern)
        {
            ref var word = ref seen[character >> 6];
            var bit = 1UL << (character & 63);
            if ((word & bit) == 0)
            {
                word |= bit;
                uniqueCount++;
            }
        }

        return uniqueCount;
    }
}
