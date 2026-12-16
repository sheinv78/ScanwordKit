using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace ScanwordKit;

public sealed class Typesetter
{
    private readonly StringBuilder tex = new();
    private static string Text(string s) => string.Concat(s.Select(c =>
        @"\{}$&#^%_~".Contains(c) ? "\\char" + (int)c + "{}" : char.IsWhiteSpace(c) ? " " : c.ToString()));

    private void Draw(FormattableString cmd) => tex.AppendLine("\\vectorart{" + FormattableString.Invariant(cmd) + "}%");
    private void Write(FormattableString cmd) => tex.AppendLine(FormattableString.Invariant(cmd) + "%");
    private void Rule(double x, double y, double w, double h, double gray = .05) =>
        Draw($"{gray:F2} g {x:F3} {y:F3} {w:F3} {h:F3} re f");
    private void Label(double x, double y, string face, string text, bool centered = false)
    {
        var cmd = centered ? "centered" : "at";
        Write($"\\{cmd}{{{x:F3}}}{{{y:F3}}}{{\\{face} {Text(text)}}}");
    }

    public string Format(Puzzle[] puzzles, IReadOnlyDictionary<string, string> clues, bool answers)
    {
        if (puzzles.Length == 0) throw new InvalidDataException("Empty issue.");
        tex.Clear();
        using var template = Assembly.GetExecutingAssembly().GetManifestResourceStream("ScanwordKit.Page.tex")!;
        using var reader = new StreamReader(template);
        tex.AppendLine(reader.ReadToEnd());
        for (int page = 0; page < puzzles.Length; page++)
        {
            var item = puzzles[page];
            var board = new Board(item.Grid);
            var letters = item.Check(board, clues);
            var key = item.Keyword ?? "";
            if (!answers || page % 4 == 0) tex.AppendLine(@"\sheet%");
            if (answers && puzzles.Length > 1) KeyPage(page, item, board, letters);
            else PuzzlePage(page, item, board, letters, clues, key, answers);
            if (!answers || page % 4 == 3 || page == puzzles.Length - 1)
                tex.AppendLine(@"\finishsheet");
        }
        tex.AppendLine(@"\end{document}");
        return tex.ToString();
    }

    private void PuzzlePage(int page, Puzzle item, Board board, Dictionary<Cell, char> letters,
        IReadOnlyDictionary<string, string> clues, string key, bool solved)
    {
        double size = Math.Min(538d / board.Width, (key.Length > 0 ? 708d : 740d) / board.Height);
        if (size < 28) throw new InvalidDataException("Grid too large for A4. Use fewer rows or columns.");
        double width = size * board.Width, height = size * board.Height, x = (595.28 - width) / 2;
        double top = 69 + ((key.Length > 0 ? 708 : 740) - height) / 2;
        Rule(28.64, 25, 538, 1.9);
        Rule(28.64, 29, 538, .45);
        Write($"\\headline{{29}}{{54}}{{419}}{{{Text(item.Title)}}}");
        Label(514, 46, "sectionface", solved ? "ОТВЕТЫ" : $"СКАНВОРД  № {page + 1}", true);
        int count = board.Slots.Length;
        string noun = count % 100 is >= 11 and <= 14 ? "слов" : (count % 10) switch
        {
            1 => "слово",
            2 or 3 or 4 => "слова",
            _ => "слов"
        };
        Label(514, 59, "smallnumber", $"{board.Width} × {board.Height}    /    {count} {noun}", true);
        Rule(452, 35, 1, 24);
        DrawGrid(board, x, top, size, .9);
        for (int i = 0; i < board.Slots.Length; i++)
        {
            var slot = board.Slots[i];
            var bounds = board.ClueOwner.Where(kv => kv.Value == i).Select(kv => kv.Key).ToArray();
            double w = (1 + bounds.Max(p => p.X) - bounds.Min(p => p.X)) * size;
            double h = (1 + bounds.Max(p => p.Y) - bounds.Min(p => p.Y)) * size;
            double left = x + bounds.Min(p => p.X) * size;
            double mid = top + bounds.Min(p => p.Y) * size + h / 2;
            var tokens = clues[item.Answers[i]].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var phrase = string.Join(" ", tokens.Select(t => "\\word{" + Text(t) + "}"));
            Write($"\\clue{{{left + 1.25:F3}}}{{{mid:F3}}}{{{w - 2.5:F3}}}{{{h - 2.3:F3}}}{{{page + 1}-{i + 1}}}{{{phrase}}}");
            var first = slot.Path[0];
            double ax = x + (first.X + (slot.Down ? .5 : 0)) * size;
            double ay = top + (first.Y + (slot.Down ? 0 : .5)) * size;
            var turn = slot.Down ? "0 1 -1 0" : "1 0 0 1";
            Draw($"{turn} {ax:F3} {ay:F3} cm 0 g 0 -.85 m 3.5 -.85 l 3.5 -2.85 l 8 0 l 3.5 2.85 l 3.5 .85 l 0 .85 l h f");
        }
        if (solved) PlaceLetters(letters, x, top, size, .48);
        if (key.Length == 0) return;
        List<Cell> used = [];
        for (int i = 0; i < key.Length; i++)
        {
            var pos = letters.Where(kv => kv.Value == key[i] && !used.Contains(kv.Key)).Select(kv => kv.Key)
                .MaxBy(p => used.Count == 0 ? -p.Y * 100 - p.X : used.Min(q => Math.Pow(q.X - p.X, 2) + Math.Pow(q.Y - p.Y, 2)));
            used.Add(pos);
            Label(x + (pos.X + 1) * size - 4.8, top + pos.Y * size + 9.4, "smallnumber", (i + 1).ToString(), true);
        }
        double y = top + height + 8;
        Label(29, y + 10, "keyface", $"Ключевое слово № {page + 1}");
        Label(29, y + 24, "captionface", "Перенесите по порядку буквы из клеток с цифрами.");
        double start = 566.6 - key.Length * 27;
        for (int i = 0; i < key.Length; i++)
        {
            Draw($".75 w {start + 27 * i:F2} {y:F2} 27 29 re S");
            Label(start + 27 * i + 4.6, y + 8.5, "smallnumber", (i + 1).ToString(), true);
            if (solved) Label(start + 27 * i + 13.5, y + 21, "answerface", char.ToUpperInvariant(key[i]).ToString(), true);
        }
    }

    private void DrawGrid(Board board, double x, double y, double size, double shade)
    {
        var owners = board.ClueOwner;
        double width = size * board.Width, height = size * board.Height;
        foreach (var p in owners.Keys) Rule(x + p.X * size, y + p.Y * size, size, size, shade);
        for (int i = 0; i < board.Width; i++)
            for (int j = 0; j < board.Height; j++)
            {
                var cell = new Cell(i, j);
                double xx = x + i * size, yy = y + j * size;
                bool clue = owners.TryGetValue(cell, out var id);
                foreach (bool down in new[] { false, true })
                {
                    var next = cell.Next(down);
                    if (next.X == board.Width || next.Y == board.Height) continue;
                    bool adjacent = owners.TryGetValue(next, out var other);
                    if (clue && adjacent && other == id) continue;
                    double weight = size < 20 ? .4 : clue || adjacent ? .76 : .52;
                    double u = xx + (down ? 0 : size), v = yy + (down ? size : 0);
                    Draw($"{weight:F2} w .10 G {u:F3} {v:F3} m {u + (down ? size : 0):F3} {v + (down ? 0 : size):F3} l S");
                }
            }
        Draw($"1.12 w 0 G {x:F3} {y:F3} {width:F3} {height:F3} re S");
    }

    private void KeyPage(int page, Puzzle puzzle, Board board, Dictionary<Cell, char> letters)
    {
        int n = page % 4;
        double size = Math.Min(253d / board.Width, 332d / board.Height);
        if (size < 12) throw new InvalidDataException("Grid too large for four answer keys per A4 page.");
        double left = 30 + (n % 2) * 281, top = 63 + (n / 2) * 395;
        Write($"\\subtitle{{{left:F3}}}{{{top - 13:F3}}}{{253}}{{№ {page + 1}   {Text(puzzle.Title)}}}");
        DrawGrid(board, left, top, size, .72);
        PlaceLetters(letters, left, top, size, .68);
        if (puzzle.Keyword is { Length: > 0 } key)
            Label(left, top + board.Height * size + 15, "captionface", "Ключевое слово   " + key.ToUpperInvariant());
    }

    private void PlaceLetters(Dictionary<Cell, char> letters, double left, double top, double size, double ratio)
    {
        Write($"\\font\\solutionface=\"[grid.ttf]\" at {size * ratio:F3}bp\\relax");
        foreach (var (cell, ch) in letters)
            Write($"\\letter{{{left + (cell.X + .5) * size:F3}}}{{{top + (cell.Y + .5) * size:F3}}}{{{(int)char.ToUpperInvariant(ch)}}}");
    }

    public static void Compile(string source, string output, string engine, string gridFont, string titleFont, bool cached)
    {
        if (engine is not ("xelatex" or "tectonic")) throw new ArgumentException("Engine must be tectonic or xelatex.");
        var folder = Directory.CreateTempSubdirectory("scanword-");
        try
        {
            string PathInFolder(string file) => Path.Combine(folder.FullName, file);
            File.Copy(gridFont, PathInFolder("grid.ttf"));
            File.Copy(titleFont, PathInFolder("title.ttf"));
            File.WriteAllText(PathInFolder("issue.tex"), source);
            var start = new ProcessStartInfo(engine) { WorkingDirectory = folder.FullName, UseShellExecute = false };
            if (engine == "xelatex")
            {
                start.ArgumentList.Add("-no-shell-escape");
                start.ArgumentList.Add("-interaction=nonstopmode");
                start.ArgumentList.Add("-halt-on-error");
            }
            else if (cached) start.ArgumentList.Add("--only-cached");
            start.ArgumentList.Add("issue.tex");
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start TeX.");
            if (!process.WaitForExit(180000))
            {
                process.Kill(true);
                process.WaitForExit();
                throw new TimeoutException("TeX timed out.");
            }
            if (process.ExitCode != 0) throw new InvalidOperationException($"TeX failed with exit code {process.ExitCode}.");
            File.Copy(PathInFolder("issue.pdf"), output, true);
        }
        finally { folder.Delete(true); }
    }
}
