using System.IO.Compression;
using System.Text.Json;
using Godot;

namespace TerrorOfSky;

internal partial class DoverWorld : Control
{
    private readonly Simulation _sim;
    private readonly ColorRect _ground = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly ColorRect _clouds = new() { MouseFilter = MouseFilterEnum.Ignore };
    private readonly DoverScenery _scenery;
    private readonly AircraftLayer _aircraft;
    private readonly BattleEffects _effects;
    private static readonly Lazy<(byte[] Survey, byte[] Classes)> Data = new(ReadDover);
    private static ImageTexture? _survey, _landCover;

    public bool HasRendered { get; private set; }

    public DoverWorld(Simulation sim)
    {
        _sim = sim;
        _scenery = new DoverScenery(sim);
        _aircraft = new AircraftLayer(sim);
        _effects = new BattleEffects(sim);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Ready()
    {
        AddChild(_ground);
        _ground.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_scenery);
        AddChild(_clouds);
        _clouds.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_aircraft);
        _aircraft.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_effects);
        var vignette = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, Material = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type canvas_item;
            render_mode unshaded;
            void fragment() {
                float top = 0.61 * (1.0 - smoothstep(0.0, 0.23, UV.y));
                float bottom = 0.53 * smoothstep(0.76, 1.0, UV.y);
                float corner = 0.23 * smoothstep(0.56, 0.76, length(UV - vec2(0.52, 0.52)));
                COLOR = vec4(vec3(0.02, 0.065, 0.09), 1.0 - (1.0 - top - bottom) * (1.0 - corner));
            }
            """ } } };
        AddChild(vignette);
        vignette.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (!_sim.SceneryLoaded)
        {
            var (survey, classes) = Data.Value;
            _sim.LoadScenery(survey, classes);
        }
        _ground.Material = WeatherMaterial(_sim.Display, "");
        _clouds.Material = WeatherMaterial(_sim.Display, "DRAW_CLOUDS");
    }

    public void ShowFrame(JsonElement frame, JsonElement subject, Vector2 focus, Vector2 normalizedLook, float time, float dt)
    {
        if (Size.X < 1 || Size.Y < 1) return;
        float aspect = Size.X / Size.Y;
        float height = (_sim.Display.Num("worldUnitsPerKilometer") + 38) / Math.Min(1, aspect);
        var span = new Vector2(height * aspect, height);
        Vector2 center = focus + normalizedLook * span;
        foreach (ColorRect layer in new[] { _ground, _clouds })
        {
            var mat = (ShaderMaterial)layer.Material;
            mat.SetShaderParameter("uResolution", Size);
            mat.SetShaderParameter("uView", new Vector4(center.X, center.Y, span.X, span.Y));
            mat.SetShaderParameter("uTime", time);
        }
        var factory = _sim.Mission.Field("factory");
        ((ShaderMaterial)_ground.Material).SetShaderParameter("uFactory", factory.Exists()
            ? new Vector4(factory.Num("x"), factory.Num("z"), 1, frame.Text("resultReason") == "factory-hit" ? 1 : 0) : Vector4.Zero);
        _scenery.ShowFrame(center, span, Size, time);
        _aircraft.ShowFrame(frame, center, span, time, plane => PlanePoint(plane, time));
        _effects.ShowFrame(frame, subject, center, span, Size, time, dt);
        HasRendered = true;
    }

    public static Vector2 PlanePoint(JsonElement plane, float time)
    {
        var flight = plane.Field("flight");
        if (!plane.Field("destroyedAt").Exists()) return flight.Point();
        float age = Math.Max(0, time - plane.Num("destroyedAt"));
        float duration = 2.35f * Mathf.Sqrt(Mathf.Clamp(flight.Num("altitudeM", 3000) / 3000, 0, 1));
        float fall = Math.Min(age, duration);
        return flight.Point() + Direction(flight.Num("course", flight.Num("heading"))) * (flight.Num("speed") * .064f * fall * (1 - .34f * fall / Math.Max(.01f, duration)));
    }

    public static Vector2 Direction(float heading) => new(MathF.Sin(heading), -MathF.Cos(heading));

    public static Vector2 ProjectilePoint(JsonElement weapon, JsonElement display, float time)
    {
        return weapon.Field("impactAt").Exists() ? GroundPosition(weapon, display, time).Point : weapon.Point();
    }

    public static (Vector2 Point, float Progress, bool Boosting) GroundPosition(JsonElement weapon, JsonElement display, float time)
    {
        float start = weapon.Num("bornAt"), end = weapon.Num("impactAt");
        float duration = Math.Max(.001f, end - start), elapsed = Mathf.Clamp(time - start, 0, duration);
        var origin = weapon.Point();
        var path = new Vector2(weapon.Num("toX"), weapon.Num("toZ")) - origin;
        float progress = elapsed / duration;
        float boost = Math.Min(display.Field("groundWeapons").Field(weapon.Text("type")).Num("boostSeconds"), duration);
        bool powered = boost > 0 && weapon.Field("launchSpeed").Exists() && path.LengthSquared() > 0;
        if (powered)
        {
            float rate = Math.Min(weapon.Num("launchSpeed") / path.Length(), 1 / duration);
            float burn = Math.Min(elapsed, boost);
            float gain = (1 - rate * duration) / (duration - boost / 2) * burn / boost;
            progress = Mathf.Clamp(rate * elapsed + gain * (elapsed - burn / 2), 0, 1);
        }
        float drift = weapon.Field("lostAt").Exists() && time >= weapon.Num("lostAt") ? time >= end ? 1
            : Mathf.Clamp((time - weapon.Num("lostAt")) / Math.Max(.001f, end - weapon.Num("lostAt")), 0, 1) : 0;
        return (origin + path * progress + new Vector2(30, 24) * drift, progress, powered && elapsed < boost);
    }

    public static ShaderMaterial WeatherMaterial(JsonElement display, string pass)
    {
        EnsureTextures();
        string code = SourceAssets.ScriptBlock("terrain-fragment").Replace("#version 300 es", "")
            .Replace("precision highp float;", "").Replace("uniform highp sampler2D", "uniform sampler2D")
            .Replace("uTerrainData;", "uTerrainData : filter_linear, repeat_disable;")
            .Replace("uLandCover;", "uLandCover : filter_linear_mipmap, repeat_disable;")
            .Replace("out vec4 pixel;", "").Replace("pixel =", "COLOR =")
            .Replace("void main()", "void fragment()")
            .Replace("gl_FragCoord.xy / uResolution - 0.5", "UV - vec2(0.5)")
            .Replace("vec2(uView.z, -uView.w)", "uView.zw")
            .Replace(" -dFdy(ground)", " dFdy(ground)")
            .Replace("mat2(c, s, -s, c)", "mat2(vec2(c, s), vec2(-s, c))")
            .Replace("mat2(1.64, 1.19, -1.19, 1.64)", "mat2(vec2(1.64, 1.19), vec2(-1.19, 1.64))");
        string blend = pass == "DRAW_CLOUDS" ? ", blend_premul_alpha" : "";
        if (pass == "DRAW_MINIMAP")
        {
            code = "uniform bool forward_scope;\nuniform float scope_heading;\n" + code.Replace("vec2 world = uView.xy + centered * uView.zw;", """
                vec2 local = vec2(centered.x * 2.0, UV.y - 1.0);
                if (forward_scope && length(local) > 1.0) discard;
                vec2 world = forward_scope ? uView.xy + rotation(scope_heading) * local * uView.z
                    : uView.xy + centered * uView.zw;
                """);
        }
        var shader = new Shader { Code = $"shader_type canvas_item;\nrender_mode unshaded{blend};\n" +
            (pass.Length == 0 ? "" : "#define " + pass + "\n") + code };
        var mat = new ShaderMaterial { Shader = shader };
        var bounds = display.Field("map").Field("bounds");
        var runway = display.Field("runway");
        float units = display.Num("worldUnitsPerKilometer") / 1000;
        mat.SetShaderParameter("uTerrainData", _survey!);
        mat.SetShaderParameter("uLandCover", _landCover!);
        mat.SetShaderParameter("uMapBounds", new Vector4(bounds.Num("minX"), bounds.Num("minZ"), bounds.Num("maxX") - bounds.Num("minX"), bounds.Num("maxZ") - bounds.Num("minZ")));
        mat.SetShaderParameter("uUnitsPerMeter", units);
        mat.SetShaderParameter("uRayStart", display.Num("flightAltitudeM") * units);
        mat.SetShaderParameter("uRunwaySize", new Vector2(runway.Num("lengthM"), runway.Num("widthM")));
        var fields = new Godot.Collections.Array<Vector4>();
        foreach (var airfield in display.Items("airfields"))
        {
            Vector2 heading = Direction(airfield.Num("heading"));
            fields.Add(new Vector4(airfield.Num("x"), airfield.Num("z"), heading.X, heading.Y));
        }
        mat.SetShaderParameter("uAirfields", fields);
        return mat;
    }

    private static (byte[], byte[]) ReadDover()
    {
        byte[] compressed = Convert.FromBase64String(SourceAssets.ScriptBlock("dover-grid"));
        using var zlib = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);
        const int stride = 1536 * 2;
        var survey = new byte[stride * 1536];
        zlib.ReadExactly(survey);
        for (int row = 0; row < survey.Length; row += stride)
        {
            byte elevation = 0, shore = 0;
            for (int i = row; i < row + stride; i += 2)
            {
                survey[i] = elevation = unchecked((byte)(elevation + survey[i]));
                survey[i + 1] = shore = unchecked((byte)(shore + survey[i + 1]));
            }
        }
        return (survey, SourceAssets.Bytes("dover-landcover.bin.gz", gzip: true));
    }

    private static void EnsureTextures()
    {
        if (_survey is not null) return;
        var (survey, classes) = Data.Value;
        using var surveyImage = Image.CreateFromData(1536, 1536, false, Image.Format.Rg8, survey);
        _survey = ImageTexture.CreateFromImage(surveyImage);
        var colors = new Dictionary<byte, (byte, byte, byte, byte)>
        {
            [10] = (47, 80, 52, 255), [20] = (103, 127, 79, 128), [30] = (116, 146, 81, 128),
            [40] = (155, 151, 93, 0), [50] = (123, 126, 115, 128), [60] = (181, 166, 133, 128),
            [80] = (63, 104, 112, 128), [90] = (100, 129, 101, 128),
        };
        var palette = Enumerable.Range(0, 256).Select(i => colors.GetValueOrDefault((byte)i, ((byte)110, (byte)132, (byte)84, (byte)128))).ToArray();
        var rgba = new byte[classes.Length * 4];
        for (int i = 0; i < classes.Length; i++)
            (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2], rgba[i * 4 + 3]) = palette[classes[i]];
        using var image = Image.CreateFromData(3072, 3072, false, Image.Format.Rgba8, rgba);
        image.GenerateMipmaps();
        _landCover = ImageTexture.CreateFromImage(image);
    }

    internal static void ReleaseTextures()
    {
        _survey?.Dispose();
        _landCover?.Dispose();
        _survey = _landCover = null;
    }
}

internal partial class DoverScenery(Simulation simulation) : Node2D
{
    private readonly Texture2D _atlas = GD.Load<Texture2D>("res://art/dover-atlas.png");
    private float[] _vertices = [];
    private Transform2D _projection;

    public void ShowFrame(Vector2 focus, Vector2 span, Vector2 size, float time)
    {
        float zoom = size.Y / span.Y;
        _projection = new Transform2D(new Vector2(zoom, 0), new Vector2(0, zoom), size / 2 - focus * zoom);
        _vertices = simulation.Scenery(focus, span, time);
        QueueRedraw();
    }

    public override void _Draw()
    {
        int count = _vertices.Length / 4;
        if (count == 0) return;
        var points = new Vector2[count];
        var uv = new Vector2[count];
        for (int i = 0; i < count; i++)
        {
            points[i] = new Vector2(_vertices[i * 4], _vertices[i * 4 + 1]);
            uv[i] = new Vector2(_vertices[i * 4 + 2], _vertices[i * 4 + 3]);
        }
        DrawSetTransformMatrix(_projection);
        RenderingServer.CanvasItemAddTriangleArray(GetCanvasItem(), Enumerable.Range(0, count).ToArray(), points, [Colors.White],
            uv, [], [], _atlas.GetRid());
    }
}
