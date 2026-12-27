using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
#if SPT4
using Newtonsoft.Json;
using JsonPropertyNameAttribute = Newtonsoft.Json.JsonPropertyAttribute;
#else
using System.Text.Json;
using System.Text.Json.Serialization;
#endif

namespace ScopeEditor;

/// <summary>What the user changed on one sight. Defaults mean "leave it as the game has it".</summary>
public sealed class SightSettings
{
    public const float MinSize = 0.1f;
    public const float MaxSize = 4f;

    /// <summary>Empty = the scope's own reticle, "png:name.png" or "item:templateId:sightNumber".</summary>
    [JsonPropertyName("reticle")] public string Reticle { get; set; } = "";
    [JsonPropertyName("size")] public float Size { get; set; } = 1f;
    /// <summary>"#RRGGBB", or empty for the reticle's own colours.</summary>
    [JsonPropertyName("color")] public string Color { get; set; } = "";

    /// <summary>For scopes whose reticle grows with the zoom: keep it at the size it has at full zoom.</summary>
    [JsonPropertyName("fixedSize")] public bool FixedSize { get; set; }

    /// <summary>No halo around the reticle, and red dots no brighter than white, which would glow.</summary>
    [JsonPropertyName("noGlow")] public bool NoGlow { get; set; }

    [JsonIgnore] public bool HasReticle => !string.IsNullOrEmpty(Reticle);
    [JsonIgnore] public bool IsDefault => !HasReticle && Math.Abs(Size - 1f) < 0.0005f && Tint == null && !FixedSize && !NoGlow;

    [JsonIgnore]
    public (byte R, byte G, byte B)? Tint
    {
        get
        {
            var c = Color;
            if (c == null || c.Length != 7 || c[0] != '#') return null;
            return int.TryParse(c.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v)
                ? ((byte)(v >> 16), (byte)(v >> 8), (byte)v)
                : null;
        }
        set => Color = value is { } t ? $"#{t.R:X2}{t.G:X2}{t.B:X2}" : "";
    }

    public SightSettings Copy() => new() { Reticle = Reticle, Size = Size, Color = Color, FixedSize = FixedSize, NoGlow = NoGlow };

    public void Clean()
    {
        Reticle ??= "";
        Color = Tint == null ? "" : Color;
        Size = float.IsFinite(Size) && Size > 0f ? Math.Clamp(Size, MinSize, MaxSize) : 1f;
    }
}

public sealed class SaveFile
{
    /// <summary>Key: "scopeTemplateId#sightNumber".</summary>
    [JsonPropertyName("sights")] public Dictionary<string, SightSettings> Sights { get; set; } = new();
    /// <summary>Scopes whose sights (magnifications) are edited one by one. All others share the settings of the first.</summary>
    [JsonPropertyName("separate")] public HashSet<string> Separate { get; set; } = new();
    /// <summary>Key: "weapon/parent/slot/item", value: metres forward along the rail.</summary>
    [JsonPropertyName("positions")] public Dictionary<string, float> Positions { get; set; } = new();
}

/// <summary>Loads and saves settings.json.</summary>
public sealed class EditorData
{
    /// <summary>Furthest a sight can be moved, in metres.</summary>
    public const float MaxOffset = 0.2f;

#if SPT4
    private static SaveFile FromJson(string text) => JsonConvert.DeserializeObject<SaveFile>(text);
    private static string ToJson(SaveFile file) => JsonConvert.SerializeObject(file, Formatting.Indented);

    private static void Replace(string from, string to)
    {
        if (File.Exists(to)) File.Replace(from, to, null);
        else File.Move(from, to);
    }
#else
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static SaveFile FromJson(string text) => JsonSerializer.Deserialize<SaveFile>(text);
    private static string ToJson(SaveFile file) => JsonSerializer.Serialize(file, Json);
    private static void Replace(string from, string to) => File.Move(from, to, true);
#endif
    private readonly string _path;
    private readonly Action<string> _warn;
    private SaveFile _file = new();

    public EditorData(string path, Action<string> warn)
    {
        _path = path;
        _warn = warn;
        Load();
    }

    public static string SightKey(string templateId, int sight) => templateId + "#" + sight.ToString(CultureInfo.InvariantCulture);

    public SightSettings Find(string sightKey) => _file.Sights.TryGetValue(sightKey, out var s) ? s : null;

    public SightSettings GetOrAdd(string sightKey)
    {
        if (!_file.Sights.TryGetValue(sightKey, out var s))
            _file.Sights[sightKey] = s = new SightSettings();
        return s;
    }

    public bool IsSeparate(string templateId) => _file.Separate.Contains(templateId);

    /// <summary>
    /// Edits the sights of a scope one by one, or all together. Splitting keeps the look of every sight;
    /// joining gives all of them the look of the current one.
    /// </summary>
    public void SetSeparate(string templateId, bool separate, int first, int current, IEnumerable<int> group)
    {
        var source = Find(SightKey(templateId, separate ? first : current)) ?? new SightSettings();
        if (separate)
        {
            _file.Separate.Add(templateId);
            foreach (var sight in group) _file.Sights[SightKey(templateId, sight)] = source.Copy();
        }
        else
        {
            _file.Separate.Remove(templateId);
            _file.Sights[SightKey(templateId, first)] = source.Copy();
        }
    }

    /// <summary>The sights that show this reticle.</summary>
    public List<string> KeysWith(string reticle) =>
        _file.Sights.Where(s => s.Value.Reticle == reticle).Select(s => s.Key).ToList();

    public float GetOffset(string positionKey) => _file.Positions.TryGetValue(positionKey, out var v) ? v : 0f;

    /// <summary>True if anything on this kind of weapon was moved.</summary>
    public bool HasPositionsOn(string weaponTemplateId)
    {
        foreach (var key in _file.Positions.Keys)
            if (key.StartsWith(weaponTemplateId, StringComparison.Ordinal)) return true;
        return false;
    }

    public void SetOffset(string positionKey, float metres)
    {
        metres = Math.Clamp(metres, -MaxOffset, MaxOffset);
        if (Math.Abs(metres) < 0.00005f) _file.Positions.Remove(positionKey);
        else _file.Positions[positionKey] = metres;
    }

    public void Load()
    {
        if (!File.Exists(_path)) return;
        try
        {
            var file = FromJson(File.ReadAllText(_path)) ?? new SaveFile();
            file.Sights ??= new();
            file.Positions ??= new();
            file.Separate ??= new();
            foreach (var key in new List<string>(file.Sights.Keys))
                if (file.Sights[key] == null) file.Sights.Remove(key);
                else file.Sights[key].Clean();
            foreach (var key in new List<string>(file.Positions.Keys))
                if (!float.IsFinite(file.Positions[key])) file.Positions.Remove(key);
                else file.Positions[key] = Math.Clamp(file.Positions[key], -MaxOffset, MaxOffset);
            _file = file;
        }
        catch (Exception e)
        {
            // Keep the unreadable file, so a typo made by hand does not cost the user their settings.
            var backup = _path + ".broken";
            _warn($"Could not read {_path}: {e.Message} It was kept as {backup}.");
            try { File.Copy(_path, backup, true); }
            catch (Exception copyError) { _warn("Could not keep a copy: " + copyError.Message); }
        }
    }

    public void Save()
    {
        try
        {
            var file = new SaveFile { Positions = _file.Positions, Separate = _file.Separate };
            foreach (var (key, value) in _file.Sights)
                if (!value.IsDefault) file.Sights[key] = value;
            var temp = _path + ".tmp";
            File.WriteAllText(temp, ToJson(file));
            Replace(temp, _path);
        }
        catch (Exception e)
        {
            _warn("Could not save the settings: " + e.Message);
        }
    }
}
