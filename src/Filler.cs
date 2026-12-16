using System.Diagnostics;
using System.Numerics;

namespace ScanwordKit;

public sealed class Filler
{
    private readonly Board board;
    private readonly string[] words;
    private readonly int blocks;
    private readonly Dictionary<(int, char), ulong[]> byLetter = [];
    private readonly Dictionary<int, ulong[]> byLength = [];
    private readonly int[] picked;
    private readonly bool vector;
    private readonly ulong[] support;
    private readonly char[] alphabet;
    private readonly Stopwatch watch = new();
    private TimeSpan limit;
    public int Nodes { get; private set; }
    public int VectorBits => vector ? Vector<ulong>.Count * 64 : 0;

    public Filler(Board board, IEnumerable<string> vocabulary, int seed, bool scalar = false)
    {
        this.board = board;
        vector = !scalar && Vector.IsHardwareAccelerated;
        var lengths = board.Slots.Select(s => s.Path.Length).ToHashSet();
        words = vocabulary.Where(w => lengths.Contains(w.Length)).Distinct().Order(StringComparer.Ordinal).ToArray();
        new Random(seed).Shuffle(words);
        blocks = (words.Length + 63) / 64;
        support = new ulong[blocks];
        alphabet = words.SelectMany(w => w).Distinct().ToArray();
        picked = new int[board.Slots.Length];
        for (int i = 0; i < words.Length; i++)
        {
            string word = words[i];
            if (!byLength.TryGetValue(word.Length, out var group))
                byLength[word.Length] = group = new ulong[blocks];
            group[i / 64] |= 1UL << (i % 64);
            for (int j = 0; j < word.Length; j++)
            {
                var key = (j, word[j]);
                if (!byLetter.TryGetValue(key, out var mask)) byLetter[key] = mask = new ulong[blocks];
                mask[i / 64] |= 1UL << (i % 64);
            }
        }
    }

    public string[]? Fill(TimeSpan timeout)
    {
        Array.Fill(picked, -1);
        Nodes = 0;
        limit = timeout;
        watch.Restart();
        var domains = board.Slots.Select(s =>
            byLength.TryGetValue(s.Path.Length, out var mask) ? mask.ToArray() : new ulong[blocks]).ToArray();
        var queue = new Queue<int>(Enumerable.Range(0, picked.Length));
        return Propagate(domains, queue) && Visit(domains, 0) ? picked.Select(i => words[i]).ToArray() : null;
    }

    private bool AnyCommon(ulong[] a, ulong[] b)
    {
        int i = 0;
        if (vector)
            for (; i <= blocks - Vector<ulong>.Count; i += Vector<ulong>.Count)
                if ((new Vector<ulong>(a, i) & new Vector<ulong>(b, i)) != Vector<ulong>.Zero) return true;
        for (; i < blocks; i++) if ((a[i] & b[i]) != 0) return true;
        return false;
    }

    // Возвращаем признак изменения, чтобы не добавлять в очередь неизменившиеся позиции.
    private bool Intersect(ulong[] target, ulong[] allowed)
    {
        bool changed = false;
        int i = 0;
        if (vector)
            for (; i <= blocks - Vector<ulong>.Count; i += Vector<ulong>.Count)
            {
                var before = new Vector<ulong>(target, i);
                var after = before & new Vector<ulong>(allowed, i);
                changed |= before != after;
                after.CopyTo(target, i);
            }
        for (; i < blocks; i++)
        {
            ulong value = target[i] & allowed[i];
            changed |= value != target[i];
            target[i] = value;
        }
        return changed;
    }

    private void CheckTime()
    {
        if (watch.Elapsed >= limit) throw new TimeoutException("Search time limit exceeded.");
    }

    private bool Propagate(ulong[][] domains, Queue<int> queue)
    {
        var queued = new bool[domains.Length];
        foreach (int id in queue) queued[id] = true;
        while (queue.TryDequeue(out int i))
        {
            CheckTime();
            queued[i] = false;
            if (domains[i].AsSpan().IndexOfAnyExcept(0UL) < 0) return false;
            foreach (var edge in board.Links[i])
            {
                int j = edge.Other;
                if (picked[j] >= 0) continue;
                Array.Clear(support);
                foreach (char c in alphabet)
                {
                    if (!byLetter.TryGetValue((edge.At, c), out var from) ||
                        !byLetter.TryGetValue((edge.Offset, c), out var to) ||
                        !AnyCommon(domains[i], from)) continue;
                    for (int k = 0; k < blocks; k++) support[k] |= to[k];
                }
                if (Intersect(domains[j], support) && !queued[j])
                {
                    queue.Enqueue(j);
                    queued[j] = true;
                }
            }
        }
        return true;
    }

    private bool Visit(ulong[][] domains, int depth)
    {
        if (depth == picked.Length) return true;
        CheckTime();
        Nodes++;
        int best = -1;
        double score = double.MaxValue;
        for (int i = 0; i < domains.Length; i++)
        {
            if (picked[i] >= 0) continue;
            int count = 0;
            foreach (ulong block in domains[i]) count += BitOperations.PopCount(block);
            if (count == 0) return false;
            double weight = count / (1d + board.Links[i].Count(e => picked[e.Other] < 0) * 0.35);
            if (weight < score) (best, score) = (i, weight);
        }
        for (int block = 0; block < blocks; block++)
            for (ulong bits = domains[best][block]; bits != 0; bits &= bits - 1)
            {
                CheckTime();
                int bit = BitOperations.TrailingZeroCount(bits);
                int choice = block * 64 + bit;
                ulong flag = 1UL << bit;
                picked[best] = choice;
                var queue = new Queue<int>();
                var next = new ulong[domains.Length][];
                for (int i = 0; i < next.Length; i++)
                {
                    next[i] = (ulong[])domains[i].Clone();
                    if (i == best)
                    {
                        Array.Clear(next[i]);
                        next[i][block] = flag;
                        queue.Enqueue(i);
                    }
                    else if (picked[i] < 0 && (next[i][block] & flag) != 0)
                    {
                        next[i][block] &= ~flag;
                        queue.Enqueue(i);
                    }
                }
                if (Propagate(next, queue) && Visit(next, depth + 1)) return true;
                picked[best] = -1;
            }
        return false;
    }
}
