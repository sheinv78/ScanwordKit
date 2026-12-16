using System.Text.Json;
using ScanwordKit;

if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("""
        ScanwordKit
          layout OUTPUT.grid [--width 16 --height 21 --attempts 24 --seed 1]
          fill GRID WORDS.tsv OUTPUT.json [--seed 1 --seconds 10 --title TEXT --scalar]
          check WORDS.tsv PUZZLE.json ...
          tex WORDS.tsv OUTPUT.tex PUZZLE.json ... [--answers]
          pdf WORDS.tsv OUTPUT.pdf PUZZLE.json ... [--answers --engine xelatex|tectonic --cached]
              [--font PATH --heading PATH]
        """);
    return 0;
}
try
{
    Dictionary<string, string> flags = [];
    List<string> files = [];
    for (int n = 1; n < args.Length; n++)
    {
        var arg = args[n];
        if (!arg.StartsWith("--", StringComparison.Ordinal)) { files.Add(arg); continue; }
        if (arg is "--scalar" or "--cached" or "--answers") flags.Add(arg, "true");
        else if (++n < args.Length) flags.Add(arg, args[n]);
        else throw new ArgumentException("Missing value for " + arg);
    }
    string Option(string name, string fallback) => flags.GetValueOrDefault("--" + name, fallback);
    int Number(string name, int fallback) => int.Parse(Option(name, fallback.ToString()));
    void Allow(params string[] names)
    {
        foreach (string arg in flags.Keys)
            if (!names.Contains(arg[2..])) throw new ArgumentException("Invalid option: " + arg);
    }
    switch (args[0])
    {
        case "layout" when files.Count == 1:
            Allow("width", "height", "seed", "attempts");
            var grid = Layout.Generate(Number("width", 16), Number("height", 21), Number("seed", 1), Number("attempts", 24));
            File.WriteAllLines(files[0], grid);
            Console.WriteLine($"Generated {new Board(grid).Slots.Length} slots.");
            break;
        case "fill" when files.Count == 3:
            Allow("seed", "seconds", "title", "scalar");
            var shape = File.ReadAllLines(files[0]);
            var board = new Board(shape);
            var dictionary = Puzzle.ReadClues(files[1]);
            var solver = new Filler(board, dictionary.Keys, Number("seed", 1), flags.ContainsKey("--scalar"));
            var answers = solver.Fill(TimeSpan.FromSeconds(Number("seconds", 10)));
            if (answers == null) throw new InvalidDataException("No fill for this dictionary and grid.");
            var result = new Puzzle(Option("title", "Сканворд"), shape, answers);
            result.Check(board, dictionary);
            File.WriteAllText(files[2], JsonSerializer.Serialize(result, Puzzle.Options));
            Console.WriteLine($"Filled {answers.Length} slots. Nodes: {solver.Nodes}. SIMD bits: {solver.VectorBits}.");
            break;
        case "check" when files.Count >= 2:
            Allow();
            var clues = Puzzle.ReadClues(files[0]);
            foreach (var path in files.Skip(1))
            {
                var puzzle = Puzzle.Read(path);
                Board layout = new(puzzle.Grid);
                var cells = puzzle.Check(layout, clues);
                Console.WriteLine($"{path}: {puzzle.Answers.Length} answers, {layout.Crossings} crossings, {cells.Count} letters.");
            }
            break;
        case "tex" or "pdf" when files.Count >= 3:
            if (args[0] == "tex") Allow("answers");
            else Allow("answers", "engine", "font", "heading", "cached");
            string source = new Typesetter().Format(files.Skip(2).Select(Puzzle.Read).ToArray(),
                Puzzle.ReadClues(files[0]), flags.ContainsKey("--answers"));
            if (args[0] == "tex") File.WriteAllText(files[1], source);
            else
            {
                string fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                string font = Option("font", Path.Combine(fonts, "arialnb.ttf"));
                string heading = Option("heading", flags.ContainsKey("--font") ? font : Path.Combine(fonts, "georgiab.ttf"));
                Typesetter.Compile(source, files[1], Option("engine", "xelatex"), font, heading, flags.ContainsKey("--cached"));
            }
            break;
        default: throw new ArgumentException("Invalid command or argument count. See --help.");
    }
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or JsonException
    or FormatException or TimeoutException or InvalidOperationException or System.ComponentModel.Win32Exception
    or UnauthorizedAccessException or OverflowException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
