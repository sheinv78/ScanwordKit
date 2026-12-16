namespace ScanwordKit;

// 0 — буква, 1 и 2 — подсказки, 3 — продолжение подсказки, 4 — рамка.
public sealed class Layout
{
    private readonly int width, height, stride;
    private readonly int[] grid, coverage, positions, starts, lengths, steps;
    private readonly Random random;
    private readonly double target;
    private int errors;

    private Layout(int width, int height, int seed)
    {
        this.width = width;
        this.height = height;
        stride = width + 2;
        random = new Random(seed);
        target = width * height * (0.31 + 0.07 * random.NextDouble());
        grid = new int[stride * (height + 2)];
        Array.Fill(grid, 4);
        coverage = new int[grid.Length];
        positions = new int[width * height];
        starts = new int[positions.Length];
        lengths = new int[grid.Length];
        int s = stride;
        steps = [1, -1, s, -s, 1, -1, s, -s, 2, -2, 2 * s, -2 * s, s + 1, s - 1, -1 - s, -s + 1];
        int i = 0;
        for (int y = 1; y <= height; y++)
            for (int x = 1; x <= width; x++)
            {
                int p = y * stride + x;
                positions[i++] = p;
                if (y == 1) grid[p] = x == 1 || random.NextDouble() < .25 ? 3 : 2;
                else if (x == 1) grid[p] = random.NextDouble() < .7 ? 1 : 3;
                else grid[p] = random.NextDouble() < .18 ? random.Next(1, 3) : 0;
            }
    }

    private bool IsClue(int pos) => grid[pos] is 1 or 2;

    private double Score()
    {
        int count = 0, extra = 0, crossings = 0, across = 0;
        errors = 0;
        double cost = 0;
        Array.Clear(coverage);
        foreach (int p in positions)
        {
            if (grid[p] == 0) continue;
            if (grid[p] == 3)
            {
                extra++;
                if (!IsClue(p + 1) && !IsClue(p - 1) && !IsClue(p - stride) && !IsClue(p + stride))
                {
                    errors++;
                    cost += 8.5;
                }
                continue;
            }
            int step = grid[p] == 1 ? 1 : stride;
            if (step == 1) across++;
            int length = 0;
            for (int q = p + step; grid[q] == 0; q += step)
            {
                if (++coverage[q] == 2) crossings++;
                length++;
            }
            if (length is < 3 or > 9) errors++;
            cost += length switch
            {
                < 3 => 9 + 2 * (3 - length),
                3 => 1.05,
                4 => .27,
                5 => 0,
                6 => .16,
                7 => .3,
                8 => .6,
                9 => 1.1,
                _ => 6 + 2.5 * (length - 9)
            };
            lengths[p] = length;
            starts[count++] = p;
        }
        // Число непокрытых клеток следует из числа букв и пересечений.
        int missing = positions.Length - count - extra + crossings;
        for (int i = 0; i < count; i++)
        {
            int p = starts[i], step = grid[p] == 1 ? 1 : stride, common = 0, run = 0;
            missing -= lengths[p];
            for (int q = p + step; grid[q] == 0; q += step)
            {
                if (coverage[q] == 2) { common++; run = 0; }
                else if (++run >= 3) cost += .77;
            }
            if (common < 2) { errors++; cost += 6 * (2 - common); }
            cost += Math.Max(common - 4, 0) * 1.15;
            if (common == lengths[p]) cost += .52;
        }
        errors += missing;
        return cost + 11 * missing + extra * 1.1 + Math.Max(0, extra - positions.Length * .08) * 1.3
            + Math.Abs(count - positions.Length * .216) * .68 + Math.Abs(crossings - target) * .32
            + Math.Abs(2 * across - count) * .25;
    }

    private string[] Snapshot() => Enumerable.Range(1, height).Select(y =>
        new string(Enumerable.Range(1, width).Select(x => ".>v+"[grid[y * stride + x]]).ToArray())).ToArray();

    private string[]? Search(int iterations, CancellationToken cancellation)
    {
        double score = Score();
        for (int t = 0; t < iterations; t++)
        {
            if ((t & 1023) == 0) cancellation.ThrowIfCancellationRequested();
            int p = positions[random.Next(positions.Length)], q = p, a = grid[p], b = a;
            int type = random.Next(100);
            if (type < 35)
            {
                int value = random.Next(5) % 4;
                if (value == a) continue;
                grid[p] = value;
            }
            else
            {
                q += steps[random.Next(steps.Length)];
                if ((uint)q >= grid.Length || grid[q] == 4) continue;
                b = grid[q];
                if (type < 74)
                {
                    if (a == b) continue;
                    (grid[q], grid[p]) = (a, b);
                }
                else
                {
                    if (a == 0 && b == 0) continue;
                    grid[q] = type < 89 ? random.Next(1, 4) : 0;
                    grid[p] = type < 89 && random.NextDouble() < .6 ? 0 : random.Next(1, 4);
                }
            }
            double valueAfter = Score();
            if (valueAfter > score)
            {
                double f = (double)t / iterations;
                double temperature = f < .55 ? 3.9 * Math.Pow(.048, f) :
                    (.14 + 1.09 * (.5 + .5 * Math.Cos((f - .55) * Math.PI * 11.11111))) * (1.32 - f * .62);
                if (random.NextDouble() >= Math.Exp((score - valueAfter) / temperature))
                {
                    grid[p] = a;
                    grid[q] = b;
                    continue;
                }
            }
            score = valueAfter;
            if (errors != 0) continue;
            string[] result = Snapshot();
            try { _ = new Board(result); return result; }
            catch (InvalidDataException) { /* Продолжаем поиск связной сетки. */ }
        }
        return null;
    }

    public static string[] Generate(int width, int height, int seed, int attempts, CancellationToken token = default)
    {
        if (width is < 7 or > 24 || height is < 7 or > 30 || attempts is < 1 or > 500)
            throw new ArgumentOutOfRangeException(nameof(width), "Width 7..24, height 7..30, attempts 1..500.");
        // Берём первый успешный номер, независимо от порядка завершения потоков.
        var answers = new string[attempts][];
        Parallel.For(0, attempts, new ParallelOptions
        {
            CancellationToken = token,
            MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount)
        }, (i, state) =>
        {
            var pattern = new Layout(width, height, unchecked(seed + 7919 * i))
                .Search(Math.Max(90000, width * height * 1400), token);
            if (pattern == null) return;
            answers[i] = pattern;
            state.Break();
        });
        return answers.FirstOrDefault(a => a != null)
            ?? throw new InvalidOperationException("No valid layout found. Try another seed or increase attempts.");
    }
}
