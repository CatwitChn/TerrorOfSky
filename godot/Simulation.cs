using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Godot;
using Microsoft.ClearScript;
using Microsoft.ClearScript.JavaScript;
using Microsoft.ClearScript.V8;

namespace TerrorOfSky;

internal static class SourceAssets
{
    public static Stream Read(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
        ?? throw new FileNotFoundException(name);

    public static string Text(string name)
    {
        using var reader = new StreamReader(Read(name));
        return reader.ReadToEnd();
    }

    public static byte[] Bytes(string name, bool gzip = false)
    {
        using var stream = Read(name);
        using var data = new MemoryStream();
        using var decoder = gzip ? new GZipStream(stream, CompressionMode.Decompress) : null;
        (decoder ?? stream).CopyTo(data);
        return data.ToArray();
    }

    public static string TextGzip(string name)
    {
        using var stream = Read(name);
        using var decoded = new GZipStream(stream, CompressionMode.Decompress);
        using var reader = new StreamReader(decoded);
        return reader.ReadToEnd();
    }

    public static string Page { get; } = Text("index.html");

    public static string ScriptBlock(string id) => Regex.Match(Page,
        $"<script id=\"{Regex.Escape(id)}\"[^>]*>([\\s\\S]*?)</script>").Groups[1].Value;

    public static string PageSection(string first, string after)
    {
        return Section(Page, first, after);
    }

    public static string Section(string source, string first, string after)
    {
        int start = source.IndexOf(first, StringComparison.Ordinal);
        int end = start < 0 ? -1 : source.IndexOf(after, start, StringComparison.Ordinal);
        if (end < 0) throw new InvalidDataException($"Missing asset source between {first} and {after}.");
        return source[start..end];
    }
}

internal static class State
{
    public static JsonElement Field(this JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var item) ? item : default;
    public static bool Exists(this JsonElement value) => value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
    public static string Text(this JsonElement value, string key, string fallback = "") =>
        value.Field(key).Text(fallback);
    public static string Text(this JsonElement value) => value.Text("");
    private static string Text(this JsonElement value, string fallback) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : fallback;
    public static float Num(this JsonElement value, float fallback = 0) =>
        value.ValueKind == JsonValueKind.Number ? value.GetSingle() : fallback;
    public static float Num(this JsonElement value, string key, float fallback = 0) => value.Field(key).Num(fallback);
    public static int Id(this JsonElement value, string key = "id", int fallback = -1) => (int)value.Num(key, fallback);
    public static bool On(this JsonElement value, string key) => value.Field(key).ValueKind == JsonValueKind.True;
    public static Vector2 Point(this JsonElement value) => new(value.Num("x"), value.Num("z"));
    public static IEnumerable<JsonElement> Items(this JsonElement value) => value.ValueKind == JsonValueKind.Array
        ? value.EnumerateArray() : Enumerable.Empty<JsonElement>();
    public static IEnumerable<JsonElement> Items(this JsonElement value, string key) => value.Field(key).Items();
    public static IEnumerable<JsonProperty> Fields(this JsonElement value) => value.ValueKind == JsonValueKind.Object
        ? value.EnumerateObject() : Enumerable.Empty<JsonProperty>();
    public static JsonElement Parse(string text) => JsonSerializer.Deserialize<JsonElement>(text);
}

internal sealed class Simulation : IDisposable
{
    private readonly V8ScriptEngine _engine = new();
    private readonly dynamic _game;
    private readonly dynamic _art;
    private readonly Dictionary<string, WeaponOutline> _outlines = [];
    public JsonElement Catalog { get; }
    public JsonElement Planforms { get; }
    public JsonElement Display => Catalog.Field("display");
    public JsonElement Mission { get; private set; }
    public int PlayerId { get; private set; }
    public bool SceneryLoaded { get; private set; }

    public Simulation()
    {
        string[] modules = ["flight-model.mjs", "airfields.mjs", "combat.mjs", "missions.mjs", "simulation.mjs",
            "tutorial.mjs", "match.mjs", "missile-art.js", "dover-scenery.mjs"];
        foreach (string module in modules)
        {
            string code = SourceAssets.Text(module);
            if (module == "dover-scenery.mjs") code += "\nexport { makeScenery, kinds, TILE, COLS };";
            _engine.DocumentSettings.AddSystemDocument("./" + module, ModuleCategory.Standard, code);
        }
        _engine.Execute(new DocumentInfo("offline.js") { Category = ModuleCategory.Standard }, SourceAssets.Text("offline.js"));
        _game = _engine.Script.tosOffline;
        Catalog = State.Parse((string)_game.catalog());

        string scenery = SourceAssets.Text("dover-scenery.mjs");
        string packScenery = SourceAssets.Section(scenery, "  const surfaceRegions = new Map();", "    gl.useProgram(program);")
            .Replace("if (!size) return;", "if (!size) return new Float32Array(0);");
        string meshSource = SourceAssets.PageSection("    const JET_MODELS =", "    const JET_VERTEX_SOURCE =");
        _engine.Execute(new DocumentInfo("visuals.js") { Category = ModuleCategory.Standard },
            SourceAssets.Text("visuals.js") + meshSource + "\nfunction packer(scenery, regions, unitsPerMeter) {\n" +
            packScenery + "\nreturn vertices.subarray(0, cursor); }; }\n");
        _art = _engine.Script.tosArt;
        string shapes = SourceAssets.Section(SourceAssets.Text("lobby.js"), "  const halves = {", "  const canvas =");
        Planforms = State.Parse((string)_engine.Evaluate("(() => {" + shapes + "return JSON.stringify(halves);})()"));
    }

    public JsonElement Presets(string airframe, bool strike) => State.Parse((string)_game.presets(airframe, strike));

    public void Start(string mission, string airframe, string team, Dictionary<string, string> loadout, int flares, int chaff, string callsign = "玩家")
    {
        var customization = new { loadout, callsign, countermeasures = new { flares, chaff } };
        JsonElement game = State.Parse((string)_game.start(mission, airframe, team, JsonSerializer.Serialize(customization)));
        Mission = game.Field("mission");
        PlayerId = game.Id("player");
    }

    public void Tick(int throttle, int turn, bool cannon, string commands) => _game.tick(throttle, turn, cannon, commands);
    public void Lesson(string action) => _game.lesson(action);
    public JsonElement Frame() => State.Parse((string)_game.frame());
    public JsonElement Models() => State.Parse((string)_art.models());
    public float[] Mesh(int index) => ((ITypedArray<float>)_art.jet(index)).ToArray();
    public float[] Store(string type) => ((ITypedArray<float>)_art.store(type)).ToArray();
    public WeaponOutline StoreOutline(string type)
    {
        if (!_outlines.TryGetValue(type, out var outline))
            _outlines.Add(type, outline = WeaponOutline.Create(State.Parse((string)_art.contour(type))));
        return outline;
    }
    public void LoadScenery(byte[] terrain, byte[] landCover)
    {
        _art.loadDover(SourceAssets.TextGzip("dover-map.json.gz"), Convert.ToBase64String(terrain), Convert.ToBase64String(landCover));
        SceneryLoaded = true;
    }
    public float[] Scenery(Vector2 focus, Vector2 span, float time) =>
        ((ITypedArray<float>)_art.scenery(focus.X, focus.Y, span.X, span.Y, time)).ToArray();

    public JsonElement RunTestFixtures()
    {
        _engine.Execute(new DocumentInfo("smoke.js") { Category = ModuleCategory.Standard }, SourceAssets.Text("smoke.js"));
        return State.Parse((string)_engine.Script.tosSmoke());
    }
    public void Dispose() => _engine.Dispose();
}

internal sealed record WeaponOutline(float Length, Vector2[] Body, Vector2[] Nose, Vector2[][] Fins, Color Hull, Color Cap, Color Wing)
{
    private static Vector2[] Points(JsonElement coords) => coords.Items().Select(pair => new Vector2(pair[0].Num(), pair[1].Num())).ToArray();
    private static Vector2[] Mirror(Vector2[] points) => points.Concat(points.Reverse().Select(point => new Vector2(-point.X, point.Y)))
        .Distinct().ToArray();

    public static WeaponOutline Create(JsonElement art)
    {
        var nose = Points(art.Field("nosePoints"));
        return new WeaponOutline(art.Num("length"), Mirror(nose[..^1].Concat(Points(art.Field("bodyPoints"))).ToArray()), Mirror(nose),
            art.Items("finPoints").Select(points => Mirror(Points(points))).ToArray(), new Color(art.Text("meshBodyColor")),
            new Color(art.Text("noseColor")), new Color(art.Text("finColor")));
    }
}
