using System.Text.Json;
using Godot;

namespace TerrorOfSky;

internal partial class HudMap(Simulation simulation) : Control
{
    private ShaderMaterial _material = null!;
    private JsonElement _frame, _subject;
    private bool _ground;
    private static readonly Color Grid = new("9dc9b15c");
    private JsonElement Bounds => simulation.Display.Field("map").Field("bounds");
    private float Kilometers => simulation.Display.Num("worldUnitsPerKilometer");

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _material = DoverWorld.WeatherMaterial(simulation.Display, "DRAW_MINIMAP");
        var landscape = new ColorRect { Material = _material, ShowBehindParent = true, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(landscape);
        landscape.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public void ShowFrame(JsonElement frame, JsonElement subject, bool ground)
    {
        _frame = frame;
        _subject = subject;
        _ground = ground;
        var flight = subject.Field("flight");
        Vector2 corner = new(Bounds.Num("minX"), Bounds.Num("minZ"));
        Vector2 span = new Vector2(Bounds.Num("maxX"), Bounds.Num("maxZ")) - corner;
        Vector2 center = ground ? flight.Point() : corner + span / 2;
        _material.SetShaderParameter("forward_scope", ground);
        _material.SetShaderParameter("scope_heading", flight.Num("heading"));
        _material.SetShaderParameter("uResolution", Size);
        _material.SetShaderParameter("uView", new Vector4(center.X, center.Y, ground ? 10 * Kilometers : span.X, span.Y));
        QueueRedraw();
    }

    public IEnumerable<(JsonElement Site, Vector2 Local)> GroundContacts()
    {
        var flight = _subject.Field("flight");
        return _frame.Items("groundTargets").Where(site => site.Num("health") > 0 && site.Id("team") != _subject.Id("team"))
            .Select(site => (Site: site, Local: (site.Point() - flight.Point()).Rotated(-flight.Num("heading")) / Kilometers))
            .Where(contact => contact.Local.Y <= 0 && contact.Local.LengthSquared() <= 100)
            .OrderBy(contact => contact.Local.LengthSquared());
    }

    public override void _Draw()
    {
        if (!_frame.Exists() || Size.X <= 0) return;
        if (_ground) DrawGround(); else DrawAir();
    }

    private void DrawGround()
    {
        Vector2 center = new(Size.X / 2, Size.Y);
        float scale = Size.X / 20;
        var font = GetThemeDefaultFont();
        for (int km = 2; km <= 10; km += 2)
        {
            DrawArc(center, scale * km, Mathf.Pi, Mathf.Tau, 42, Grid, 1, true);
            DrawString(font, center + new Vector2(3, -scale * km + 10), km.ToString(), HorizontalAlignment.Left, -1, 9, Interface.Text);
        }
        foreach (int a in new[] { -60, -30, 0, 30, 60 })
            DrawLine(center, center + DoverWorld.Direction(Mathf.DegToRad(a)) * scale * 10, Grid, 1, true);
        DrawLine(new Vector2(0, Size.Y), new Vector2(Size.X, Size.Y), Grid);
        DrawColoredPolygon([center + new Vector2(0, -7), center + new Vector2(-3, 0), center + new Vector2(3, 0)], Interface.Accent);
        var ground = _subject.Field("ground");
        string selected = ground.Text("selected");
        string designated = ground.Text("designated");
        float reach = simulation.Display.Field("groundWeapons").Field(ground.Text("type")).Num("launchRangeKm");
        foreach (var (site, local) in GroundContacts())
        {
            string id = site.Text("id");
            var world = center + local * scale;
            var outline = id == designated ? Interface.Text : Interface.Amber;
            float radius = id == selected ? 5 : 2.5f;
            DrawRect(new Rect2(world - Vector2.One * radius, Vector2.One * radius * 2), outline, id != selected, 1.2f);
            if (id == designated && reach > 0) DrawArc(center, reach * scale, Mathf.Pi, Mathf.Tau, 42, new Color(Interface.Amber, .72f), 1.4f, true);
        }
    }

    private void DrawAir()
    {
        Vector2 start = new(Bounds.Num("minX"), Bounds.Num("minZ"));
        Vector2 end = new(Bounds.Num("maxX"), Bounds.Num("maxZ"));
        Vector2 Pixel(Vector2 point) => (point - start) / (end - start) * Size;
        DrawRect(new Rect2(Vector2.Zero, Size), Grid, false, 1);
        for (int i = 1; i < 6; i++)
        {
            float x = Size.X * i / 6, y = Size.Y * i / 6;
            DrawLine(new Vector2(x, 0), new Vector2(x, Size.Y), Grid);
            DrawLine(new Vector2(0, y), new Vector2(Size.X, y), Grid);
        }
        foreach (var airport in simulation.Display.Items("airfields"))
        {
            var point = Pixel(airport.Point());
            var direction = DoverWorld.Direction(airport.Num("heading")) * 5;
            DrawLine(point - direction, point + direction, airport.Id("team") == _subject.Id("team") ? Interface.Accent : Interface.Amber, 2, true);
        }
        foreach (var site in _frame.Items("groundTargets"))
        {
            if (site.Num("health") == 0) continue;
            var point = Pixel(site.Point());
            var side = site.Id("team") == _subject.Id("team") ? Interface.Accent : Interface.Amber;
            DrawRect(new Rect2(point - Vector2.One * 2, Vector2.One * 4), side);
            string defense = site.Text("defense");
            if (defense.Length == 0) continue;
            float km = simulation.Display.Field("airDefense").Field(defense).Num("rangeKm");
            float radius = km * Kilometers * Size.X / (end.X - start.X);
            if (defense == "missile")
            {
                for (int segment = 0; segment < 12; segment++) DrawArc(point, radius, segment * Mathf.Tau / 12,
                    (segment + .65f) * Mathf.Tau / 12, 6, new Color(side, .58f), 1, true);
            }
            else DrawArc(point, radius, 0, Mathf.Tau, 30, new Color(side, .68f), 1, true);
        }
        var factory = simulation.Mission.Field("factory");
        if (factory.Exists()) DrawRect(new Rect2(Pixel(factory.Point()) - Vector2.One * 3, Vector2.One * 6), Interface.Amber, false, 1.4f);
        var radar = _subject.Field("radar");
        var echoes = radar.Items("echoes").ToDictionary(echo => (int)echo[0].Num(), echo => echo[1]);
        var radarProfile = simulation.Display.Items("aircraft").ElementAt(_subject.Field("flight").Id("airframe", 0)).Field("radar");
        foreach (var plane in _frame.Items("aircraft"))
        {
            if (plane.Field("destroyedAt").Exists()) continue;
            var flight = plane.Field("flight");
            bool local = plane.Id() == _subject.Id();
            bool friendly = plane.Id("team") == _subject.Id("team");
            Vector2 world = flight.Point();
            if (!friendly && !local && plane.Id() != radar.Id("target"))
            {
                if (!echoes.TryGetValue(plane.Id(), out var contact)) continue;
                world = FlightHud.EchoPoint(contact, radar, _frame.Num("time"), radarProfile);
            }
            var point = Pixel(world);
            if (!new Rect2(Vector2.Zero, Size).HasPoint(point)) continue;
            Vector2 nose = DoverWorld.Direction(flight.Num("heading"));
            Color team = friendly ? new Color("8ed2d9") : Interface.Amber;
            if (!local && plane.Text("role") == "bomber") DrawRect(new Rect2(point - Vector2.One * 2.5f, Vector2.One * 5), team, false, 1.2f);
            else if (!local) DrawCircle(point, 2, team);
            else DrawColoredPolygon([point + nose * 5, point - nose * 3 + nose.Orthogonal() * 3, point - nose * 3 - nose.Orthogonal() * 3], Interface.Amber);
        }
    }
}
