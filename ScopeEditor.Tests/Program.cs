using ScopeEditor;
var failed = 0;
void Check(string name, bool ok) { Console.WriteLine((ok ? "ok    " : "FAIL  ") + name); if (!ok) failed++; }
byte[] Blank(int n) => new byte[n * n * 4];
void Dot(byte[] p, int n, int x, int y, byte r, byte g, byte b, byte a) { var i = (y * n + x) * 4; p[i] = r; p[i + 1] = g; p[i + 2] = b; p[i + 3] = a; }
int Alpha(byte[] p, int n, int x, int y) => p[(y * n + x) * 4 + 3];
// Width in pixels of the shape along the middle row.
int Span(byte[] p, int n) { int lo = n, hi = -1; for (var x = 0; x < n; x++) if (Alpha(p, n, x, n / 2) > 127) { lo = Math.Min(lo, x); hi = x; } return hi - lo + 1; }

// a 100 px wide bar in the middle of a 512 image
var bar = Blank(512); for (var y = 250; y < 262; y++) for (var x = 206; x < 306; x++) Dot(bar, 512, x, y, 10, 20, 30, 255);
var img = new ReticleImage(512, 512, bar, true);
Check("size 100% leaves the image as it is", img.Render(512, 1f, null).AsSpan().SequenceEqual(bar));
Check("size 150% makes 100 px into 150 px", Math.Abs(Span(img.Render(512, 1.5f, null), 512) - 150) <= 1);
Check("size 50% makes 100 px into 50 px", Math.Abs(Span(img.Render(512, 0.5f, null), 512) - 50) <= 1);
Check("a 1024 output keeps the proportions", Math.Abs(Span(img.Render(1024, 1f, null), 1024) - 200) <= 1);
var big = img.Render(512, 1.5f, null);
var sum = 0; for (var x = 0; x < 512; x++) sum += Alpha(big, 512, x, 256) - Alpha(big, 512, 511 - x, 256);
Check("scaling stays centred", sum == 0);
var red = img.Render(512, 1f, (255, 0, 0));
Check("tint replaces colour, keeps shape", red[(256 * 512 + 256) * 4] == 255 && red[(256 * 512 + 256) * 4 + 1] == 0 && Span(red, 512) == 100);
Check("own colours survive scaling", big[(256 * 512 + 256) * 4 + 2] == 30);

// thin line that reaches the border
var line = Blank(256); for (var x = 0; x < 256; x++) Dot(line, 256, x, 128, 0, 0, 0, 255);
Check("game reticle lines still reach the edge at 50%", Span(new ReticleImage(256, 256, line, true).Render(256, 0.5f, null), 256) >= 0 && Alpha(new ReticleImage(256, 256, line, true).Render(256, 0.5f, null), 256, 0, 128) > 60);
Check("PNG lines stop at the image border at 50%", Alpha(new ReticleImage(256, 256, line, false).Render(256, 0.5f, null), 256, 5, 128) == 0);

// user PNG handling
var white = new byte[64 * 32 * 4]; Array.Fill(white, (byte)255); for (var x = 20; x < 44; x++) { var i = (16 * 64 + x) * 4; white[i] = white[i + 1] = white[i + 2] = 0; }
var png = ReticleImage.FromUserPng(64, 32, white);
Check("wide PNG is padded to a square", png.Width == 64 && png.Height == 64);
Check("white background becomes transparent", Alpha(png.Pixels, 64, 2, 32) == 0 && Alpha(png.Pixels, 64, 32, 32) == 255);
Check("black lines stay black", png.Pixels[(32 * 64 + 32) * 4] == 0);
var clear = Blank(16); Dot(clear, 16, 8, 8, 0, 255, 0, 128);
Check("transparent PNG is not changed", ReticleImage.FromUserPng(16, 16, clear).Pixels.AsSpan().SequenceEqual(clear));
bool threw = false; try { _ = new ReticleImage(4, 4, new byte[3], false); } catch (ArgumentException) { threw = true; } Check("wrong pixel count is refused", threw);

// settings
var dir = Directory.CreateTempSubdirectory("scopeeditor").FullName; var path = Path.Combine(dir, "settings.json"); var warnings = 0;
var data = new EditorData(path, _ => warnings++);
var s = data.GetOrAdd(EditorData.SightKey("vudu", 0)); s.Reticle = "item:razor:0"; s.Size = 1.5f; s.Tint = (255, 128, 0);
data.GetOrAdd("untouched#0"); data.SetOffset("gun/mount/slot/scope", 0.02f); data.SetOffset("far", 9f); data.Save();
var back = new EditorData(path, _ => warnings++); var t = back.Find("vudu#0");
Check("settings survive a restart", t is { Reticle: "item:razor:0", Size: 1.5f } && t.Tint == (255, 128, 0) && back.GetOffset("gun/mount/slot/scope") == 0.02f);
Check("offset is limited", back.GetOffset("far") == EditorData.MaxOffset);
Check("untouched sights are not written", back.Find("untouched#0") == null);
File.WriteAllText(path, "{\"sights\":{\"a#0\":{\"size\":-3,\"color\":\"red\",\"reticle\":null},\"b#0\":null},\"positions\":null}");
var odd = new EditorData(path, _ => warnings++);
Check("bad values fall back to defaults", odd.Find("a#0").IsDefault && odd.Find("b#0") == null && warnings == 0);
File.WriteAllText(path, "{ broken"); _ = new EditorData(path, _ => warnings++);
Check("broken file is kept and reported", warnings == 1 && File.ReadAllText(path + ".broken") == "{ broken");
Directory.Delete(dir, true);

// rail
Check("mouse ray maps to rail position", RailMath.ClosestOnAxis(0, 0, 0, 0, 0, 1, 5, 0, 0.03f, -1, 0, 0, out var pos) && Math.Abs(pos - 0.03f) < 1e-6f);
var q = 1 / MathF.Sqrt(2); Check("angled ray too", RailMath.ClosestOnAxis(0, 0, 0, 0, 0, 1, 1, 0, 1.05f, -q, 0, -q, out pos) && Math.Abs(pos - 0.05f) < 1e-5f);
Check("looking down the rail is refused", !RailMath.ClosestOnAxis(0, 0, 0, 0, 0, 1, 0, 0, -5, 0, 0, 1, out _));
Check("snap goes to whole slots", Math.Abs(RailMath.Snap(0.0262f) - 3 * RailMath.SlotSpacing) < 1e-6f && RailMath.Snap(0.004f) == 0f);
Check("reticle has its full size at full zoom", RailMath.ZoomSize(3.2f, 3.2f) == 1f);
Check("Vudu zoomed out: about 1/7.6", Math.Abs(1f / RailMath.ZoomSize(24f, 3.2f) - 7.61f) < 0.02f);
Check("odd angles leave the size alone", RailMath.ZoomSize(0f, 3f) == 1f && RailMath.ZoomSize(float.NaN, 3f) == 1f && RailMath.ZoomSize(180f, 3f) == 1f);
var fill = Blank(4); Dot(fill, 4, 1, 1, 200, 100, 0, 255); ReticleImage.FillTransparent(fill);
Check("empty pixels take the reticle's color and stay empty", fill[0] == 200 && fill[1] == 100 && fill[3] == 0 && fill[23] == 255);
var gdir = Directory.CreateTempSubdirectory("scopeeditor").FullName; var gpath = Path.Combine(gdir, "s.json");
var gd = new EditorData(gpath, _ => { }); gd.SetOffset("ak/x/y/z", 0.01f); gd.Save(); gd = new EditorData(gpath, _ => { });
var two = new[] { 0, 1 }; gd.GetOrAdd("ps#0").Size = 0.5f;
gd.SetSeparate("ps", true, 0, 1, two);
Check("splitting keeps the look of both", gd.Find("ps#0").Size == 0.5f && gd.Find("ps#1").Size == 0.5f && !ReferenceEquals(gd.Find("ps#0"), gd.Find("ps#1")));
gd.Find("ps#1").Size = 2f; gd.Save(); gd = new EditorData(gpath, _ => { });
Check("split sights survive a restart", gd.IsSeparate("ps") && gd.Find("ps#0").Size == 0.5f && gd.Find("ps#1").Size == 2f);
gd.SetSeparate("ps", false, 0, 1, two);
Check("joining keeps the current look", !gd.IsSeparate("ps") && gd.Find("ps#0").Size == 2f);
Check("moved weapons are found by type", gd.HasPositionsOn("ak") && !gd.HasPositionsOn("m4"));
if (File.Exists("C:/SPT/BepInEx/plugins/ScopeEditor/settings.json"))
{
File.Copy("C:/SPT/BepInEx/plugins/ScopeEditor/settings.json", gpath, true); var gw = 0; gd = new EditorData(gpath, _ => gw++);
Check("your current settings still load", gw == 0);
}
Directory.Delete(gdir, true);

// War Thunder sights
const string none = "drawCentralLineVert:b=no\ndrawCentralLineHorz:b=no\ncrosshairColor:c = 10, 20, 30, 255\n";
ReticleImage Wt(string body) => WarThunderSight.Draw(none + body, 512);
// The image has its bottom row first; this reads it from the top like the sight file.
int Ink(ReticleImage im, float x, float y) => Alpha(im.Pixels, 512, (int)(256 + x * 512), 511 - (int)(256 + y * 512));
bool Refused(string body) { try { WarThunderSight.Draw(body, 64); return false; } catch (InvalidDataException) { return true; } }
var up = Wt("drawQuads{ quad{ tl:p2=-0.02,-0.4; tr:p2=0.02,-0.4; br:p2=0.02,-0.3; bl:p2=-0.02,-0.3; } }");
Check("WT: negative y is up", Ink(up, 0, -0.4f) == 255 && Ink(up, 0, 0.4f) == 0);
Check("WT: color comes from the file", up.Pixels.Chunk(4).First(c => c[3] == 255) is [10, 20, 30, 255]);
var arms = Wt("drawLines{ line{ line:p4=-1,0,1,0; move:b=no; } line { line:p4=0,0.1,0,0.3 } }");
Check("WT: sight is fitted to the scope, long arms do not count", Ink(arms, 0, 0.44f) > 60 && Ink(arms, 0, 0.49f) == 0 && Ink(arms, 0.49f, 0) > 60);
int Reach(ReticleImage im) { var x = 511; while (x > 0 && Alpha(im.Pixels, 512, x, 256) < 60) x--; return x; }
var twice = Wt("drawLines{ line{ line:p4=-0.2,0,0.2,0 } line{ line:p4=0,-0.2,0,0.2 } }"); var once = Wt("drawLines{ line{ line:p4=-0.4,0,0.4,0 } line{ line:p4=0,-0.4,0,0.4 } }");
Check("WT: small and large sights end up equally large", Math.Abs(Reach(twice) - Reach(once)) <= 1 && Math.Abs(Reach(once) - 491) <= 2);
var mil = Wt("drawLines{ line{ line:p4 = 20, 0, 20, 3,5; thousandth:b = true; } line{ line:p4=-40,0,40,0; thousandth:b=yes } }");
Check("WT: thousandths, and a comma typo from the official example", Ink(mil, 0.23f, 0.01f) > 100 && Ink(mil, -0.23f, 0.01f) == 0);
var ring = Wt("drawCircles{ circle{ segment:p2=0,360; pos:p2=0,0; diameter:r=0.6; size:r=4 } }");
Check("WT: circle is a ring", Ink(ring, 0.459f, 0) > 100 && Ink(ring, 0, -0.459f) > 100 && Ink(ring, 0, 0) == 0);
Check("WT: central lines are drawn unless switched off", Ink(WarThunderSight.Draw("lineSizeMult:r=2", 512), 0.45f, 0) > 60);
Check("WT: comments, quotes and labels", Wt("// a { b\n/* } */ drawTexts{ text{ text:t=\"10}\"; pos:p2=0,0.2; size:r=3 } }").Pixels.Where((_, i) => i % 4 == 3).Any(a => a > 200));
Check("WT: packed, foreign and damaged files are refused", Refused("\0\u0001abc") && Refused("") && Refused("hello") && Refused(new string('{', 5000)) && Refused(none));
Check("WT: cut-off file still gives what is there", Ink(Wt("drawLines{ line{ line:p4=-0.3,0,0.3,0"), 0.3f, 0) > 60);

// Names of the sights, with the numbers of the real scopes
string Names(int modes, float[][] zooms, params (bool, int[])[] s) =>
    string.Join(", ", SightNames.Get(s.Select(x => (x.Item1, (IReadOnlyList<int>)x.Item2)).ToList(), modes, zooms));
Check("names: PS-320", Names(2, [[6, 1]], (false, [0]), (false, [1])) == "6x, 1x");
Check("names: Specter DR, second scope on the item is ignored", Names(2, [[4, 1], [1]], (false, [0]), (false, [1])) == "4x, 1x");
Check("names: HHS-1 has a magnifier and a red dot", Names(2, [[3, 1]], (false, [0]), (true, [1])) == "3x, Red dot");
Check("names: PSO-1 has the same magnification twice", Names(2, [[4, 4]], (false, [0]), (false, [1])) == "4x no. 1, 4x no. 2");
Check("names: FLIR keeps decimals", Names(2, [[2.25f, 9]], (false, [0]), (false, [1])) == "2.25x, 9x");
Check("names: one sight used by several modes", Names(4, [[1, 2, 1, 2]], (false, [0, 1]), (false, [2, 3])) == "1x/2x no. 1, 1x/2x no. 2");
Check("names: data that does not fit or is missing", Names(2, [[1, 6, 8], null], (false, [0]), (true, [1])) == "Magnified, Red dot" && Names(2, null, (false, [0]), (false, [1])) == "Magnified no. 1, Magnified no. 2");

// WebP and GIF, read by Windows
(int W, int H, byte[] P) Win(byte[] file)
{
    var path = Path.Combine(Path.GetTempPath(), "scope-editor-test.img");
    File.WriteAllBytes(path, file);
    try { return WindowsImage.Read(path, file, 2048); } finally { File.Delete(path); }
}
string WinError(byte[] file) { try { Win(file); return ""; } catch (InvalidDataException e) { return e.Message; } }
var webps = new[] { "UklGRiIAAABXRUJQVlA4IBYAAAAwAQCdASoBAAEADsD+JaQAA3AAAAAA", "UklGRhoAAABXRUJQVlA4TA0AAAAvAAAAEAcQERGIiP4HAA==",
    "UklGRkoAAABXRUJQVlA4WAoAAAAQAAAAAAAAAAAAQUxQSAwAAAARBxAR/Q9ERP8DAABWUDggGAAAABQBAJ0BKgEAAQAAAP4AAA3AAP7mtQAAAA==",
    "UklGRlIAAABXRUJQVlA4WAoAAAASAAAAAAAAAAAAQU5JTQYAAAD/////AABBTk1GJgAAAAAAAAAAAAAAAAAAAGQAAABWUDhMDQAAAC8AAAAQBxAREYiI/gcA" }.Select(Convert.FromBase64String).ToArray();
var webpKinds = new[] { "lossy", "lossless", "transparent", "animated" };
for (var i = 0; i < webps.Length; i++)
{
    var e = WinError(webps[i]);
    Check($"WebP {webpKinds[i]} {e}", WindowsImage.IsWebP(webps[i]) && e == "" && Win(webps[i]) is { W: 1, H: 1, P.Length: 4 });
}
// Lossless 2x1 WebP written bit by bit: left pixel red at alpha 255, right pixel clear.
byte[] TinyWebP()
{
    var bits = new List<int>(); void B(int v, int n) { for (var i = 0; i < n; i++) bits.Add(v >> i & 1); }
    B(0x2F, 8); B(1, 14); B(0, 14); B(1, 1); B(0, 3);            // signature, 2x1, has alpha, version
    B(0, 1); B(0, 1); B(0, 1);                                   // no transform, no color cache, one code group
    void One(int a) { B(1, 1); B(0, 1); B(1, 1); B(a, 8); }      // simple code with one symbol
    void Two(int a, int b) { B(1, 1); B(1, 1); B(1, 1); B(a, 8); B(b, 8); }
    One(0); Two(0, 255); One(0); Two(0, 255); One(0);            // green, red, blue, alpha, distance
    B(1, 1); B(1, 1); B(0, 1); B(0, 1);                          // red+alpha of the left pixel, then of the right
    var data = new byte[(bits.Count + 7) / 8]; for (var i = 0; i < bits.Count; i++) data[i / 8] |= (byte)(bits[i] << i % 8);
    var pad = data.Length % 2;
    return [.. "RIFF"u8, .. BitConverter.GetBytes(12 + data.Length + pad), .. "WEBPVP8L"u8, .. BitConverter.GetBytes(data.Length), .. data, .. new byte[pad]];
}
var tiny = TinyWebP(); var tinyError = WinError(tiny);
Check("WebP: transparency is kept " + tinyError, tinyError == "" && Win(tiny).P is [255, 0, 0, 255, _, _, _, 0]);
// 4x4 picture, colors: 0 = red, 1 = transparent. The frame is 2x1 (red, transparent) at column 1, row 0.
byte[] gif = [.. "GIF89a"u8, 4, 0, 4, 0, 0x80, 0, 0, 255, 0, 0, 0, 0, 255, 0x21, 0xF9, 4, 1, 0, 0, 1, 0, 0x2C, 1, 0, 0, 0, 2, 0, 1, 0, 0, 2, 2, 0x44, 0x0A, 0, 0x3B];
Check("GIF " + WinError(gif), WindowsImage.IsGif(gif) && WinError(gif) == "");
if (WinError(gif) == "")
{
    var g = Win(gif);
    Check("GIF: small frame is put in its place, transparent stays transparent", g.W == 4 && g.H == 4
        && g.P.AsSpan((3 * 4 + 1) * 4, 4).SequenceEqual(new byte[] { 255, 0, 0, 255 }) && Enumerable.Range(0, 16).Count(i => g.P[i * 4 + 3] != 0) == 1);
}
Check("damaged WebP and GIF are refused", WinError([.. webps[0][..24]]) != "" && WinError([.. gif[..16]]) != "");

// Animated GIFs
// Codes are written with clear codes in between, so the code size never grows: simple, and valid.
byte[] Gif(int w, int h, params (int L, int T, int W, int H, int Disposal, int Delay, int[] Px)[] frames)
{
    var o = new List<byte>(); void W2(int v) { o.Add((byte)v); o.Add((byte)(v >> 8)); }
    o.AddRange("GIF89a"u8.ToArray()); W2(w); W2(h); o.AddRange([0x81, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0]);   // red, green, blue, 3 = clear
    o.AddRange([0x21, 0xFF, 11]); o.AddRange("NETSCAPE2.0"u8.ToArray()); o.AddRange([3, 1, 0, 0, 0]);
    foreach (var f in frames)
    {
        o.AddRange([0x21, 0xF9, 4, (byte)(f.Disposal << 2 | 1)]); W2(f.Delay); o.AddRange([3, 0]);
        o.Add(0x2C); W2(f.L); W2(f.T); W2(f.W); W2(f.H); o.AddRange([0, 2]);
        var bits = new List<int>(); void B(int c) { for (var i = 0; i < 3; i++) bits.Add(c >> i & 1); }
        foreach (var p in f.Px) { B(4); B(p); } B(5);
        var data = new byte[(bits.Count + 7) / 8]; for (var i = 0; i < bits.Count; i++) data[i / 8] |= (byte)(bits[i] << i % 8);
        foreach (var part in data.Chunk(255)) { o.Add((byte)part.Length); o.AddRange(part); }
        o.Add(0);
    }
    o.Add(0x3B); return o.ToArray();
}
ReticleAnimation Anim(byte[] file)
{
    var path = Path.Combine(Path.GetTempPath(), "scope-editor-test.gif"); File.WriteAllBytes(path, file);
    try { return WindowsImage.ReadAnimation(path, file, 2048); } finally { File.Delete(path); }
}
// Reads a frame from the top: r, g, b, or . for clear
string Look(ReticleImage im) => string.Concat(Enumerable.Range(0, im.Width * im.Height).Select(i =>
{
    var p = im.Pixels.AsSpan(((im.Height - 1 - i / im.Width) * im.Width + i % im.Width) * 4, 4);
    return p[3] == 0 ? "." : p[0] > 0 ? "r" : p[1] > 0 ? "g" : "b";
}));
var moving = Anim(Gif(2, 2, (0, 0, 2, 2, 1, 5, [0, 0, 0, 3]), (1, 1, 1, 1, 2, 0, [1]), (0, 0, 1, 1, 3, 20, [2]), (1, 0, 1, 1, 1, 10, [1])));
Check("GIF frames: kept, cleared and restored as the file says", moving.Frames.Length == 4 && string.Join(" ", moving.Frames.Select(Look)) == "rrr. rrrg brr. rgr.");
Check("GIF times: 50, 100 (0 in the file), 200, 100 ms", Math.Abs(moving.Duration - 0.45) < 1e-9
    && new[] { 0, 0.049, 0.051, 0.149, 0.151, 0.349, 0.351, 0.449, 0.451, 450.051 }.Select(moving.FrameAt).SequenceEqual([0, 0, 1, 1, 2, 2, 3, 3, 0, 1]));
Check("GIF with one frame does not move", Anim(gif) == null && Anim(webps[3]) == null);
var solid = Anim(Gif(3, 3, (0, 0, 3, 3, 1, 5, [0, 0, 0, 0, 1, 0, 0, 0, 0]), (0, 0, 3, 3, 1, 5, [0, 0, 0, 0, 2, 0, 0, 0, 0])));
Check("GIF without transparency: background is removed in every frame", string.Join(" ", solid.Frames.Select(Look)) == "....g.... ....b....");
var stripes = Enumerable.Range(0, 700 * 400).Select(i => i % 700 / 10 % 4).ToArray();
var timer = System.Diagnostics.Stopwatch.StartNew();
var large = Anim(Gif(700, 400, Enumerable.Range(0, 100).Select(i => (0, 0, 700, 400, 1, 4, stripes)).ToArray()));
Console.WriteLine($"GIF 700x400, 100 frames: {timer.ElapsedMilliseconds} ms, kept at {large.Frames[0].Width}");
Check("GIF: size and memory are limited", large.Frames.Length == 100 && large.Frames.Sum(f => (long)f.Pixels.Length) <= 64 * 1024 * 1024 && large.Frames[0].Width > 380);
var lengthy = Anim(Gif(2, 2, Enumerable.Range(0, 1000).Select(i => (0, 0, 2, 2, 1, 3, new[] { i % 3, 3, 3, 3 })).ToArray()));
Check("GIF: very long ones lose frames, not time", lengthy.Frames.Length == 300 && Math.Abs(lengthy.Duration - 30) < 1e-6);
var cut = Gif(2, 2, (0, 0, 2, 2, 1, 5, [0, 0, 0, 3]), (0, 0, 2, 2, 1, 5, [1, 1, 1, 3])); string cutResult;
try { cutResult = Anim(cut[..^12])?.Frames.Length.ToString() ?? "still"; } catch (InvalidDataException e) { cutResult = "refused: " + e.Message; }
Console.WriteLine("cut-off GIF: " + cutResult);
foreach (var real in args.Where(File.Exists))
{
    var bytes = File.ReadAllBytes(real); var watch = System.Diagnostics.Stopwatch.StartNew(); (int W, int H, byte[] P) r = WindowsImage.Read(real, bytes, 2048);
    string At(int x, int y) => string.Join(",", r.P.AsSpan(((r.H - 1 - y) * r.W + x) * 4, 4).ToArray());
    Console.WriteLine($"real {Path.GetFileName(real)} {r.W}x{r.H} {watch.ElapsedMilliseconds} ms; bright lens {At(960, 350)}; dark housing {At(960, 1000)}; yellow target {At(110, 650)}");
}

// Large red dots. This is the game's own shader (CW FX/Collimator), as read from its compiled code.
(double U, double V) Uv(double shift, double markScale, double eyeX, double eyeDistance, double eyeUp, double x, double up)
{
    double px = eyeX - x / markScale, py = eyeDistance - shift, pz = eyeUp - up / markScale;
    var f = shift * shift / py;
    return (f * px * 0.5 + 0.5, f * pz * 0.5 + 0.5);
}
var worst = 0d;
foreach (var shift in new[] { -150f, -200f }) foreach (var size in new[] { 1.01f, 1.5f, 2.43f, 4f }) foreach (var eye in new[] { 0, 0.004, -0.01 }) foreach (var x in new[] { -0.01, 0, 0.006 })
{
    Check2(RailMath.TryEnlargeRedDot(shift, size, out var moved));
    var (u, v) = Uv(shift, 0.6, eye, 0.2, eye / 2, x, x / 3); var (lu, lv) = Uv(moved, 0.6, eye, 0.2, eye / 2, x, x / 3);
    worst = Math.Max(worst, Math.Max(Math.Abs((u - 0.5) / size - (lu - 0.5)), Math.Abs((v - 0.5) / size - (lv - 0.5))));
}
void Check2(bool ok) { if (!ok) worst = 99; }
Check($"red dot: enlarged around the aiming point, also off-centre (off by {worst:F4} of the picture)", worst < 0.02);
Check("red dot: small sizes and sights without shift are left alone", !RailMath.TryEnlargeRedDot(-150, 1, out _) && !RailMath.TryEnlargeRedDot(-150, 0.5f, out _) && !RailMath.TryEnlargeRedDot(0, 3, out _));
var full = Enumerable.Repeat((byte)255, 8 * 8 * 4).ToArray(); ReticleImage.ClearBorder(full, 8);
Check("border is emptied, the rest stays", Enumerable.Range(0, 64).All(i => (full[i * 4 + 3] == 0) == (i % 8 is 0 or 7 || i / 8 is 0 or 7)) && full[0] == 255);
var fixedSize = new SightSettings { FixedSize = true };
Check("growth switch: counts as a change, is copied and saved", !fixedSize.IsDefault && fixedSize.Copy().FixedSize
    && System.Text.Json.JsonSerializer.Deserialize<SightSettings>(System.Text.Json.JsonSerializer.Serialize(fixedSize)).FixedSize && new SightSettings().IsDefault);
var noGlow = new SightSettings { NoGlow = true };
Check("glow switch: counts as a change, is copied and saved", !noGlow.IsDefault && noGlow.Copy().NoGlow
    && System.Text.Json.JsonSerializer.Deserialize<SightSettings>(System.Text.Json.JsonSerializer.Serialize(noGlow)).NoGlow
    && !System.Text.Json.JsonSerializer.Deserialize<SightSettings>("{\"size\":1.5}").NoGlow);
// Brightness and strongest colour of the RMR, DeltaPoint, PK-1 and Boss Xe. The shader multiplies by 0.77.
Check("glow switch: never brighter than white, never brighter than before", new[] { (3f, 1f), (1f, 1f), (3f, 0.788f), (28.84f, 2f), (3f, 0f) }.All(d =>
    RailMath.BrightnessWithoutGlow(d.Item1, d.Item2) is var b && b <= d.Item1 && b > 0 && b * d.Item2 <= 1.0001f));
// A solid dot with a soft halo in the middle, and a faint line far away from it.
var halo = new byte[128 * 128 * 4];
for (var i = 0; i < 128 * 128; i++)
{
    var d = Math.Sqrt(Math.Pow(i % 128 - 64, 2) + Math.Pow(i / 128 - 64, 2));
    halo[i * 4 + 3] = i / 128 == 4 ? (byte)60 : d <= 5 ? (byte)255 : (byte)(d < 20 ? 40 * (20 - d) / 15 : 0);
}
var clean = new ReticleImage(128, 128, halo, true).WithoutGlow.Pixels;
Check("glow switch: halo is removed, the dot and faint lines stay", Enumerable.Range(0, 128 * 128).All(i => clean[i * 4 + 3] == (halo[i * 4 + 3] is 255 or 60 ? halo[i * 4 + 3] : 0)));
// The Vudu's view goes from 24 to 3.2 degrees. The mesh scale is divided by the zoom size, the view shrinks it by the same.
Check("growth switch: same size at every zoom", new[] { 24f, 15f, 7f, 3.2f }.All(fov =>
    Math.Abs(1 / RailMath.ZoomSize(fov, 3.2f) * Math.Tan(3.2 * Math.PI / 360) / Math.Tan(fov * Math.PI / 360) - 1) < 1e-4));
var sw = System.Diagnostics.Stopwatch.StartNew(); for (var i = 0; i < 5; i++) new ReticleImage(1024, 1024, new byte[4194304], true).Render(1024, 0.7f, null); Console.WriteLine($"render 1024: {sw.ElapsedMilliseconds / 5} ms");
Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED"); return failed;
