using System.Diagnostics;
using ScanwordKit;

int passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception("Failed: " + name);
    Console.WriteLine("PASS " + name);
    passed++;
}

void Reject<T>(Action run, string name) where T : Exception
{
    try { run(); }
    catch (T) { Check(true, name); return; }
    throw new Exception("Expected rejection: " + name);
}

string Example(string name) => Path.Combine(AppContext.BaseDirectory, "examples", name);
var clues = Puzzle.ReadClues(Example("ru.tsv"));
var sample = Puzzle.Read(Example("example.json"));
var board = new Board(sample.Grid);
var cells = sample.Check(board, clues);
Check(cells.Count == 232 && board.Crossings == 123 && sample.Answers.Length == 73, "newspaper geometry");
Check(cells.ContainsValue('ё'), "preserve distinct Cyrillic vowels");
Reject<InvalidDataException>(() => new Board(["....", "....", "....", "...."]), "uncovered cells");
Reject<InvalidDataException>(() => new Board(["....", "...", "....", "...."]), "jagged grid");
var duplicate = sample.Answers.ToArray();
duplicate[1] = duplicate[0];
Reject<InvalidDataException>(() => (sample with { Answers = duplicate }).Check(board, clues), "duplicates");
var modified = sample.Answers.ToArray();
modified[0] = "яяя";
var badClues = new Dictionary<string, string>(clues) { ["яяя"] = "test" };
Reject<InvalidDataException>(() => (sample with { Answers = modified }).Check(board, badClues), "conflicting letter");
Reject<InvalidDataException>(() => (sample with { Keyword = "щщщщщщщщщщщщ" }).Check(board, clues), "impossible keyword");
var timeout = TimeSpan.FromSeconds(10);
Check(new Filler(board, ["акт"], 1).Fill(timeout) == null, "insufficient vocabulary");
Reject<TimeoutException>(() => new Filler(board, clues.Keys, 1).Fill(TimeSpan.Zero), "empty time budget");
foreach (var shape in new[] { "quick.grid", "newspaper.grid" })
{
    string[] grid = File.ReadAllLines(Example(shape));
    var b = new Board(grid);
    foreach (int seed in new[] { 1, 23, 97 })
    {
        var a = new Filler(b, clues.Keys, seed);
        var z = new Filler(b, clues.Keys, seed, true);
        var words = a.Fill(timeout) ?? throw new Exception("No fill");
        var fallback = z.Fill(timeout)!;
        new Puzzle("", grid, words).Check(b, clues);
        Check(words.SequenceEqual(fallback) && a.Nodes == z.Nodes, $"SIMD vs scalar: {shape}, seed {seed}");
    }
}
var generated = Layout.Generate(9, 12, 2, 4);
Check(generated.SequenceEqual(Layout.Generate(9, 12, 2, 4)), "reproducible parallel search");
var created = new Board(generated);
var filled = new Filler(created, clues.Keys, 1).Fill(timeout);
Check(filled != null, "generate and fill from scratch");
var printer = new Typesetter();
var src = printer.Format([sample with { Title = @"50% & \input{x} #^" }], clues, false);
Check(!src.Contains(@"\input{x}") && src.Contains(@"\char37{}") && !src.Contains(@"\letter{"), "literal TeX text");
string keys = printer.Format([sample, sample, sample, sample, sample], clues, true);
Check(keys.Split(@"\sheet%").Length == 3 && keys.Contains(@"\letter{"), "answer pagination");
Check(printer.Format([sample with { Keyword = "арка" }], clues, false).Contains("Ключевое слово"), "keyword support");
Console.WriteLine($"Passed: {passed}");
if (args.Contains("--benchmark"))
{
    foreach (var scalar in new[] { false, true, false, true })
    {
        var solver = new Filler(board, clues.Keys, 1, scalar);
        for (int i = 0; i < 8; i++) solver.Fill(timeout);
        List<double> times = [];
        for (int i = 0; i < 41; i++)
        {
            var sw = Stopwatch.StartNew();
            var result = solver.Fill(timeout);
            times.Add(sw.Elapsed.TotalMilliseconds);
            if (result == null) throw new Exception("Missing solution");
        }
        times.Sort();
        Console.WriteLine($"SIMD bits {solver.VectorBits}, nodes {solver.Nodes}, median {times[20]:F3} ms");
    }
}
