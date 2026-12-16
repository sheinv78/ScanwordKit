using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;

namespace ScanwordKit;

public readonly record struct Cell(int X, int Y)
{
    public Cell Next(bool down) => down ? this with { Y = Y + 1 } : this with { X = X + 1 };
}

public record Slot(Cell Start, bool Down, Cell[] Path);
public record Cross(int At, int Other, int Offset);
public record Puzzle(string Title, string[] Grid, string[] Answers, string? Keyword = null)
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static Puzzle Read(string path)
    {
        var puzzle = JsonSerializer.Deserialize<Puzzle>(File.ReadAllText(path), Options);
        if (puzzle is not { Grid: not null, Answers: not null, Title: not null } ||
            puzzle.Answers.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Missing puzzle data.");
        return puzzle;
    }

    public Dictionary<Cell, char> Check(Board board, IReadOnlyDictionary<string, string> clues)
    {
        if (Answers.Length != board.Slots.Length || Answers.Distinct().Count() != Answers.Length)
            throw new InvalidDataException("Unexpected answer count or duplicate answer.");
        var cells = new Dictionary<Cell, char>();
        foreach (var (slot, answer) in board.Slots.Zip(Answers))
        {
            if (!clues.ContainsKey(answer) || slot.Path.Length != answer.Length)
                throw new InvalidDataException($"Missing clue or invalid length: {answer}");
            foreach (var (p, letter) in slot.Path.Zip(answer))
            {
                if (cells.TryGetValue(p, out char before) && before != letter)
                    throw new InvalidDataException($"Crossing mismatch at {p}.");
                cells[p] = letter;
            }
        }
        if (Keyword is { Length: > 0 } key)
        {
            if (key.Length > 12 || key.GroupBy(c => c).Any(g => g.Count() > cells.Values.Count(c => c == g.Key)))
                throw new InvalidDataException("Keyword requires more letters than available, or exceeds 12 characters.");
        }
        return cells;
    }

    public static Dictionary<string, string> ReadClues(string path)
    {
        var result = new Dictionary<string, string>();
        int line = 0;
        foreach (var raw in File.ReadLines(path))
        {
            line++;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var parts = raw.Split('\t', StringSplitOptions.TrimEntries);
            var word = parts[0].ToLowerInvariant();
            if (parts.Length != 2 || word.Length < 3 || !word.All(char.IsLetter) ||
                parts[1].Length == 0 || !result.TryAdd(word, parts[1]))
                throw new InvalidDataException($"Invalid or duplicate dictionary entry on line {line}.");
        }
        if (result.Count == 0) throw new InvalidDataException("Empty dictionary.");
        return result;
    }
}

public sealed class Board
{
    public int Width { get; }
    public int Height { get; }
    public Slot[] Slots { get; }
    public List<Cross>[] Links { get; }
    public Dictionary<Cell, int> ClueOwner { get; } = [];
    public int Crossings => Links.Sum(s => s.Count) / 2;

    public Board(string[] grid)
    {
        if (grid.Length is < 4 or > 40 || string.IsNullOrEmpty(grid[0]) ||
            grid[0].Length is < 4 or > 40 || grid.Any(row => row == null || row.Length != grid[0].Length ||
                row.Any(c => c is not ('.' or '>' or 'v' or '+'))))
            throw new InvalidDataException("Expected a rectangular grid (4..40) with . > v + only.");
        Width = grid[0].Length;
        Height = grid.Length;
        List<Slot> slots = [];
        HashSet<Cell> extra = [];
        Dictionary<Cell, List<(int Id, int Offset)>> letters = [];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                Cell p = new(x, y);
                char c = grid[y][x];
                if (c == '.') continue;
                if (c == '+') { extra.Add(p); continue; }
                bool down = c == 'v';
                List<Cell> path = [];
                for (Cell q = p.Next(down); q.X < Width && q.Y < Height && grid[q.Y][q.X] == '.'; q = q.Next(down))
                {
                    if (!letters.TryGetValue(q, out var used)) letters[q] = used = [];
                    used.Add((slots.Count, path.Count));
                    path.Add(q);
                }
                if (path.Count < 3) throw new InvalidDataException($"Short entry at {p}.");
                ClueOwner.Add(p, slots.Count);
                slots.Add(new(p, down, path.ToArray()));
            }
        if (slots.Count == 0 || letters.Count + extra.Count + slots.Count != Width * Height)
            throw new InvalidDataException("Grid contains uncovered cells.");
        Slots = slots.ToArray();
        Links = Slots.Select(_ => new List<Cross>()).ToArray();
        foreach (var used in letters.Values)
        {
            if (used.Count != 2) continue;
            var (a, i) = used[0];
            var (b, j) = used[1];
            Links[a].Add(new(i, b, j));
            Links[b].Add(new(j, a, i));
        }
        var seen = new HashSet<int> { 0 };
        var queue = new Queue<int>();
        queue.Enqueue(0);
        while (queue.TryDequeue(out int id))
            foreach (var link in Links[id])
                if (seen.Add(link.Other)) queue.Enqueue(link.Other);
        if (seen.Count != Slots.Length || Links.Any(l => l.Count < 2))
            throw new InvalidDataException("Expected a connected grid with two or more crossings per word.");
        MergeClues(extra);
    }

    // Пустые части подсказок образуют с основной клеткой отрезок длиной до трёх клеток.
    private void MergeClues(HashSet<Cell> extra)
    {
        var choices = extra.ToDictionary(p => p, _ => new List<(int Owner, Cell[] Cells)>());
        for (int i = 0; i < Slots.Length; i++)
        {
            var p = Slots[i].Start;
            foreach (var down in new[] { false, true })
                foreach (var offsets in new int[][] { [-1], [1], [-1, 1], [-1, -2], [1, 2] })
                {
                    var cells = offsets.Select(d => new Cell(p.X + (down ? 0 : d), p.Y + (down ? d : 0))).ToArray();
                    if (cells.All(extra.Contains))
                        foreach (var q in cells) choices[q].Add((i, cells));
                }
        }
        var taken = new bool[Slots.Length];
        var order = extra.OrderBy(p => choices[p].Count).ThenBy(p => p.Y).ThenBy(p => p.X).ToArray();
        int budget = 50000;
        bool Match(int index)
        {
            if (--budget < 0) return false;
            while (index < order.Length && ClueOwner.ContainsKey(order[index])) index++;
            if (index == order.Length) return true;
            foreach (var (id, cells) in choices[order[index]].OrderBy(v => v.Cells.Length))
            {
                if (taken[id] || cells.Any(ClueOwner.ContainsKey)) continue;
                taken[id] = true;
                foreach (var q in cells) ClueOwner.Add(q, id);
                if (Match(index + 1)) return true;
                foreach (var q in cells) ClueOwner.Remove(q);
                taken[id] = false;
            }
            return false;
        }
        if (!Match(0)) throw new InvalidDataException("Cannot assign clue extensions.");
    }
}
