using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ScopeEditor;

/// <summary>
/// Draws a War Thunder user sight (.blk text file) as a reticle. Coordinates there start at the aiming point,
/// x to the right and y down, in screen heights or in thousandths of the distance.
/// </summary>
public static class WarThunderSight
{
    private const int MaxFileSize = 16 * 1024 * 1024;
    private const int MaxShapes = 100_000;
    /// <summary>
    /// Thousandths per screen height depend on the tank's zoom, which a sight file does not know.
    /// With this, a sight that reaches 100 thousandths fills the screen. It only matters for files that mix both units.
    /// </summary>
    private const float Thousandth = 0.005f;
    /// <summary>Half the height and half the width of a 16:9 screen. What lies outside is not visible in War Thunder.</summary>
    private const float HalfHeight = 0.5f, HalfWidth = 0.889f;
    /// <summary>The drawing is fitted into a circle, as scopes are round: this part of the image is its radius.</summary>
    private const float FitRadius = 0.46f;
    /// <summary>Smaller sights are not enlarged further, or a single dot would fill the scope.</summary>
    private const float MinRadius = 0.2f;
    private const float LineWidth = 1f / 1080f;
    private const float TextHeight = 0.018f;

    private readonly record struct Vec(float X, float Y);

    // A line with a width, or a filled triangle.
    private readonly record struct Shape(Vec A, Vec B, Vec C, bool Filled, float Width);

    private sealed class Block
    {
        public string Name = "";
        public readonly List<(string Name, string Value)> Values = new();
        public readonly List<Block> Blocks = new();

        public string Text(string name)
        {
            foreach (var (key, value) in Values)
                if (key.Equals(name, StringComparison.OrdinalIgnoreCase)) return value;
            return null;
        }

        public bool Flag(string name, bool fallback) => Text(name)?.Trim().ToLowerInvariant() switch
        {
            "yes" or "true" or "on" or "1" => true,
            "no" or "false" or "off" or "0" => false,
            _ => fallback
        };

        public float[] Numbers(string name, int count) => ParseNumbers(Text(name), count);
        public float Number(string name, float fallback) => Numbers(name, 1)?[0] ?? fallback;

        public IEnumerable<Block> Inside(string group, string kind) => Blocks
            .Where(b => b.Name.Equals(group, StringComparison.OrdinalIgnoreCase))
            .SelectMany(b => b.Blocks).Where(b => b.Name.Equals(kind, StringComparison.OrdinalIgnoreCase));
    }

    public static ReticleImage Read(string path, int size = 2048)
    {
        if (new FileInfo(path).Length > MaxFileSize) throw new InvalidDataException("the file is too large");
        return Draw(File.ReadAllText(path), size);
    }

    public static ReticleImage Draw(string text, int size = 2048)
    {
        if (text.Contains('\0')) throw new InvalidDataException("this is a packed .blk file, only text ones can be read");
        var root = Parse(text);
        var shapes = Collect(root);
        var vertical = root.Flag("drawCentralLineVert", true);
        var horizontal = root.Flag("drawCentralLineHorz", true);
        if (shapes.Count == 0 && root.Values.Count == 0 && root.Blocks.Count == 0)
            throw new InvalidDataException("this is not a War Thunder sight");

        // Pixels per screen height.
        var scale = FitRadius * size / Radius(shapes);
        var minWidth = size / 1024f * 1.2f;
        var line = LineWidth * root.Number("lineSizeMult", 1f);
        if (vertical) shapes.Add(new Shape(new Vec(0, -9), new Vec(0, 9), default, false, line));
        if (horizontal) shapes.Add(new Shape(new Vec(-9, 0), new Vec(9, 0), default, false, line));
        if (shapes.Count == 0) throw new InvalidDataException("this sight draws nothing");

        var coverage = new float[size * size];
        var center = size * 0.5f;
        Vec Place(Vec v) => new(v.X * scale + center, v.Y * scale + center);
        foreach (var s in shapes)
            if (s.Filled) Triangle(coverage, size, Place(s.A), Place(s.B), Place(s.C));
            else Line(coverage, size, Place(s.A), Place(s.B), Math.Max(s.Width * scale, minWidth) * 0.5f);

        var color = root.Numbers("crosshairColor", 4) ?? new[] { 0f, 0f, 0f, 255f };
        // An invisible reticle helps nobody; the alpha of the color is otherwise kept.
        var alpha = color[3] < 1f ? 255f : Math.Min(color[3], 255f);
        byte r = Channel(color[0]), g = Channel(color[1]), b = Channel(color[2]);
        var pixels = new byte[size * size * 4];
        Parallel.For(0, size, y =>
        {
            // The image has its bottom row first.
            var from = (size - 1 - y) * size;
            for (var x = 0; x < size; x++)
            {
                var c = coverage[from + x];
                if (c <= 0f) continue;
                var o = (y * size + x) * 4;
                pixels[o] = r;
                pixels[o + 1] = g;
                pixels[o + 2] = b;
                pixels[o + 3] = (byte)(c * alpha + 0.5f);
            }
        });
        // Only crosshair lines reach the edge, and those may go on when the reticle is made smaller.
        return new ReticleImage(size, size, pixels, true);
    }

    private static byte Channel(float value) => (byte)Math.Clamp(value, 0f, 255f);

    private static float Radius(List<Shape> shapes)
    {
        var radius = 0f;
        foreach (var s in shapes)
        {
            // Lines that leave the screen are crosshair arms. They would shrink everything else.
            if (!OnScreen(s.A) || !OnScreen(s.B) || (s.Filled && !OnScreen(s.C))) continue;
            radius = Math.Max(radius, Math.Max(Length(s.A), Length(s.B)));
            if (s.Filled) radius = Math.Max(radius, Length(s.C));
        }
        return radius <= 0f ? HalfHeight : Math.Max(radius, MinRadius);
    }

    private static bool OnScreen(Vec v) => Math.Abs(v.X) <= HalfWidth && Math.Abs(v.Y) <= HalfHeight;
    private static float Length(Vec v) => MathF.Sqrt(v.X * v.X + v.Y * v.Y);

    // ---- What the file draws ----

    private static List<Shape> Collect(Block root)
    {
        var shapes = new List<Shape>();
        var width = LineWidth * root.Number("lineSizeMult", 1f);
        void Add(Vec a, Vec b, float w)
        {
            if (shapes.Count >= MaxShapes) throw new InvalidDataException("this sight has too many parts");
            shapes.Add(new Shape(a, b, default, false, w));
        }
        void Fill(Vec a, Vec b, Vec c)
        {
            if (shapes.Count >= MaxShapes) throw new InvalidDataException("this sight has too many parts");
            var area = Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X));
            // Two corners in one place make a line, as in War Thunder.
            if (area > 1e-10f) shapes.Add(new Shape(a, b, c, true, 0f));
            else
            {
                Add(a, b, 0f);
                Add(b, c, 0f);
            }
        }

        foreach (var line in root.Inside("drawLines", "line"))
        {
            if (line.Numbers("line", 4) is not { } p) continue;
            var unit = Unit(line);
            Add(new Vec(p[0] * unit, p[1] * unit), new Vec(p[2] * unit, p[3] * unit), width);
        }

        foreach (var quad in root.Inside("drawQuads", "quad"))
        {
            var unit = Unit(quad);
            Vec Corner(string name) => quad.Numbers(name, 2) is { } c ? new Vec(c[0] * unit, c[1] * unit) : default;
            Vec tl = Corner("tl"), tr = Corner("tr"), br = Corner("br"), bl = Corner("bl");
            Fill(tl, tr, br);
            if (bl != br && bl != tl) Fill(tl, br, bl);
        }

        foreach (var circle in root.Inside("drawCircles", "circle"))
        {
            var unit = Unit(circle);
            var pos = circle.Numbers("pos", 2) ?? new float[2];
            var radius = circle.Number("diameter", 0f) * unit * 0.5f;
            var segment = circle.Numbers("segment", 2) ?? new[] { 0f, 360f };
            if (radius <= 0f) continue;
            var sweep = Math.Clamp(segment[1] - segment[0], -360f, 360f);
            var steps = Math.Max(2, (int)(Math.Abs(sweep) / 3f));
            var previous = At(0);
            for (var i = 1; i <= steps; i++)
            {
                var next = At(i);
                Add(previous, next, LineWidth * circle.Number("size", 2f));
                previous = next;
            }
            // Angles start at 6 o'clock.
            Vec At(int step)
            {
                var angle = (segment[0] + sweep * step / steps) * MathF.PI / 180f;
                return new Vec(pos[0] * unit + MathF.Sin(angle) * radius, pos[1] * unit + MathF.Cos(angle) * radius);
            }
        }

        var fontSize = TextHeight * root.Number("fontSizeMult", 1f);
        foreach (var label in root.Inside("drawTexts", "text"))
        {
            var unit = Unit(label);
            if (label.Numbers("pos", 2) is not { } pos || label.Text("text") is not { } content) continue;
            Write(content, new Vec(pos[0] * unit, pos[1] * unit), fontSize * label.Number("size", 1f), (int)label.Number("align", 0f));
        }

        // Marks along the horizontal line, in thousandths.
        var marks = root.Numbers("crosshairHorVertSize", 2) ?? new[] { 3f, 2f };
        foreach (var group in root.Blocks.Where(b => b.Name.Equals("crosshair_hor_ranges", StringComparison.OrdinalIgnoreCase)))
            foreach (var (key, value) in group.Values)
            {
                if (!key.Equals("range", StringComparison.OrdinalIgnoreCase) || ParseNumbers(value, 2) is not { } range) continue;
                var x = range[0] * Thousandth;
                var height = (range[1] != 0f ? marks[0] : marks[1]) * Thousandth;
                Add(new Vec(x, -height * 0.5f), new Vec(x, height * 0.5f), width);
                if (range[1] != 0f)
                    Write(range[1].ToString("0.#", CultureInfo.InvariantCulture), new Vec(x, height * 0.5f + fontSize), fontSize, 0);
            }
        return shapes;

        void Write(string content, Vec at, float height, int align)
        {
            if (!(height > 0f)) return;
            const float advance = 5.5f;
            var pixel = height / 6f;
            var start = at.X - content.Length * advance * pixel * (align < 0 ? 1f : align > 0 ? 0f : 0.5f);
            for (var i = 0; i < content.Length; i++)
            {
                if (!Glyphs.TryGetValue(char.ToUpperInvariant(content[i]), out var strokes)) continue;
                var left = start + i * advance * pixel;
                Vec Point(string stroke, int p) =>
                    new(left + (stroke[p] - '0') * pixel, at.Y + (stroke[p + 1] - '3') * pixel);
                foreach (var stroke in strokes.Split(' '))
                    for (var p = 0; p + 3 < stroke.Length; p += 2)
                        Add(Point(stroke, p), Point(stroke, p + 2), width);
            }
        }
    }

    private static float Unit(Block shape) => shape.Flag("thousandth", false) ? Thousandth : 1f;

    // Letters as strokes on a grid 4 wide and 6 high: pairs of x and y, y down.
    private static readonly Dictionary<char, string> Glyphs = new()
    {
        ['0'] = "0040460600", ['1'] = "112026 1636", ['2'] = "004043030646", ['3'] = "00404606 1343", ['4'] = "000343 4046",
        ['5'] = "400003434606", ['6'] = "400006464303", ['7'] = "004016", ['8'] = "0040460600 0343", ['9'] = "430300404606",
        ['A'] = "0602204246 0444", ['B'] = "06003041423303 3344453606", ['C'] = "40000646", ['D'] = "00304145360600",
        ['E'] = "40000646 0333", ['F'] = "400006 0333", ['G'] = "400006464323", ['H'] = "0006 4046 0343", ['I'] = "1030 2026 1636",
        ['J'] = "40460604", ['K'] = "0006 400346", ['L'] = "000646", ['M'] = "0600234046", ['N'] = "06004640", ['O'] = "0040460600",
        ['P'] = "0600404303", ['Q'] = "0040460600 2446", ['R'] = "0600404303 2346", ['S'] = "400003434606", ['T'] = "0040 2026",
        ['U'] = "00064640", ['V'] = "002640", ['W'] = "0016233640", ['X'] = "0046 4006", ['Y'] = "002340 2326", ['Z'] = "00400646",
        ['-'] = "0343", ['+'] = "0343 2125", ['.'] = "2526", [','] = "2516", [':'] = "2122 2425", ['/'] = "4006", ['|'] = "2026",
        ['='] = "0242 0444", ['<'] = "400346", ['>'] = "004306", ['^'] = "022042", ['_'] = "0646", ['('] = "30121436", [')'] = "10323416",
        ['*'] = "0145 4105 2026", ['%'] = "4006 0111 3545", ['!'] = "2024 2526", ['?'] = "0040432324 2526", ['\''] = "2022"
    };

    // ---- Reading ----

    private static float[] ParseNumbers(string text, int count)
    {
        if (text == null) return null;
        var parts = text.Split(',');
        if (parts.Length < count) return null;
        var result = new float[count];
        for (var i = 0; i < count; i++)
            if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out result[i])
                || !float.IsFinite(result[i])) return null;
        return result;
    }

    // name:type = value, and name { ... }. Values end at a line end, a semicolon or a closing brace.
    private static Block Parse(string text)
    {
        var i = 0;
        var root = new Block();
        ReadBlock(root, 0);
        return root;

        void ReadBlock(Block block, int depth)
        {
            if (depth > 32) throw new InvalidDataException("the file is damaged");
            while (true)
            {
                SkipBlank();
                if (i >= text.Length) return;
                if (text[i] == '}') { i++; return; }
                if (text[i] == '{')
                {
                    i++;
                    ReadBlock(new Block(), depth + 1);
                    continue;
                }
                var name = ReadWord();
                SkipBlank();
                if (i < text.Length && text[i] == '{')
                {
                    i++;
                    var child = new Block { Name = name };
                    block.Blocks.Add(child);
                    ReadBlock(child, depth + 1);
                }
                else if (i < text.Length && text[i] == ':')
                {
                    i++;
                    ReadWord();
                    SkipBlank();
                    if (i >= text.Length || text[i] != '=') continue;
                    i++;
                    block.Values.Add((name, ReadValue()));
                }
                else if (name.Length == 0) i++;
            }
        }

        string ReadWord()
        {
            if (i < text.Length && text[i] == '"') return ReadQuoted();
            var start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]) && "{}:=;\"".IndexOf(text[i]) < 0) i++;
            return text[start..i];
        }

        string ReadQuoted()
        {
            var end = text.IndexOf(text[i], i + 1);
            if (end < 0) end = text.Length;
            var result = text[(i + 1)..end];
            i = Math.Min(end + 1, text.Length);
            return result;
        }

        string ReadValue()
        {
            while (i < text.Length && text[i] is ' ' or '\t') i++;
            if (i < text.Length && text[i] is '"' or '\'') return ReadQuoted();
            var start = i;
            while (i < text.Length && text[i] is not ('\n' or '\r' or ';' or '}') && !IsComment()) i++;
            return text[start..i].Trim();
        }

        bool IsComment() => text[i] == '/' && i + 1 < text.Length && text[i + 1] is '/' or '*';

        void SkipBlank()
        {
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i]) || text[i] == ';' || text[i] == '\uFEFF') i++;
                else if (IsComment())
                {
                    var end = text[i + 1] == '/' ? text.IndexOf('\n', i) : text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = end < 0 ? text.Length : end + (text[i + 1] == '/' ? 1 : 2);
                }
                else return;
            }
        }
    }

    // ---- Drawing ----

    private static void Line(float[] target, int size, Vec a, Vec b, float half)
    {
        if (!Bounds(size, a, b, a, half + 1f, out var x0, out var y0, out var x1, out var y1)) return;
        float dx = b.X - a.X, dy = b.Y - a.Y;
        var length = dx * dx + dy * dy;
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            float px = x + 0.5f - a.X, py = y + 0.5f - a.Y;
            var t = length > 0f ? Math.Clamp((px * dx + py * dy) / length, 0f, 1f) : 0f;
            float ex = px - dx * t, ey = py - dy * t;
            Cover(target, y * size + x, half + 0.5f - MathF.Sqrt(ex * ex + ey * ey));
        }
    }

    private static void Triangle(float[] target, int size, Vec a, Vec b, Vec c)
    {
        if ((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X) < 0f) (b, c) = (c, b);
        if (!Bounds(size, a, b, c, 1f, out var x0, out var y0, out var x1, out var y1)) return;
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            var p = new Vec(x + 0.5f, y + 0.5f);
            // Half a pixel larger, so that neighbours leave no gap between them.
            Cover(target, y * size + x, 1f + Math.Min(Side(a, b, p), Math.Min(Side(b, c, p), Side(c, a, p))));
        }
    }

    // Distance from a line, positive inside the triangle.
    private static float Side(Vec from, Vec to, Vec p)
    {
        float dx = to.X - from.X, dy = to.Y - from.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        return length > 0f ? (dx * (p.Y - from.Y) - dy * (p.X - from.X)) / length : 0f;
    }

    private static void Cover(float[] target, int index, float value)
    {
        if (value > target[index]) target[index] = Math.Min(value, 1f);
    }

    private static bool Bounds(int size, Vec a, Vec b, Vec c, float margin, out int x0, out int y0, out int x1, out int y1)
    {
        x0 = (int)Math.Clamp(Math.Min(a.X, Math.Min(b.X, c.X)) - margin, 0f, size);
        y0 = (int)Math.Clamp(Math.Min(a.Y, Math.Min(b.Y, c.Y)) - margin, 0f, size);
        x1 = (int)Math.Clamp(Math.Max(a.X, Math.Max(b.X, c.X)) + margin, -1f, size - 1);
        y1 = (int)Math.Clamp(Math.Max(a.Y, Math.Max(b.Y, c.Y)) + margin, -1f, size - 1);
        return x0 <= x1 && y0 <= y1;
    }
}
