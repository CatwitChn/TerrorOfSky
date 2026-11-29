using System.Text.Json;
using Godot;

namespace TerrorOfSky;

internal partial class BattleEffects : Node2D
{
    private readonly record struct Vapor(Vector2 Left, Vector2 Right, float Time, float Strength);
    private readonly Simulation _sim;
    private readonly Dictionary<string, WeaponOutline> _stores = [];
    private readonly Dictionary<int, List<Vapor>> _wake = [];
    private readonly Dictionary<int, float> _burners = [];
    private readonly HashSet<int> _supersonic = [];
    private readonly List<(Vector2 Point, float Heading, float Time)> _booms = [];
    private readonly Texture2D _sites = GD.Load<Texture2D>("res://art/ground-sites.png");
    private readonly float[] _spans;
    private JsonElement _frame, _subject;
    private Vector2 _focus, _size, _span;
    private float _zoom, _time;

    public BattleEffects(Simulation sim)
    {
        _sim = sim;
        _spans = sim.Models().Items().Select(model => model.Num("span")).ToArray();
        foreach (string type in sim.Display.Field("missiles").Fields().Select(item => item.Name)
                     .Concat(sim.Display.Field("groundWeapons").Fields().Select(item => item.Name)).Append("SAM"))
            _stores.Add(type, sim.StoreOutline(type));
    }

    public void ShowFrame(JsonElement frame, JsonElement subject, Vector2 focus, Vector2 span, Vector2 size, float time, float dt)
    {
        _frame = frame;
        _subject = subject;
        _focus = focus;
        _size = size;
        _span = span;
        _zoom = size.Y / span.Y;
        _time = time;
        float machOne = _sim.Display.Num("machOneKph");
        _booms.RemoveAll(boom => time - boom.Time > .52f);
        foreach (var plane in frame.Items("aircraft"))
        {
            int id = plane.Id();
            var flight = plane.Field("flight");
            bool alive = !plane.Field("destroyedAt").Exists();
            float ramp = dt / (flight.On("afterburner") ? .46f : .19f);
            _burners[id] = Mathf.MoveToward(_burners.GetValueOrDefault(id), alive && flight.On("afterburner") ? 1f : 0f, ramp);
            if (alive && flight.Num("speed") >= machOne && _supersonic.Add(id)) _booms.Add((flight.Point(), flight.Num("heading"), time));
            if (flight.Num("speed") <= machOne * .98f) _supersonic.Remove(id);
            if (!_wake.TryGetValue(id, out var wake)) _wake.Add(id, wake = []);
            wake.RemoveAll(sample => time - sample.Time > .65f);
            float vapor = Mathf.SmoothStep(.76f, .98f, flight.Num("liftUse")) * Mathf.Clamp((flight.Num("loadFactor") - 1.18f) / .5f, 0, 1);
            if (!alive || vapor < .03f || (wake.Count > 0 && time - wake[^1].Time < .04f)) continue;
            var tail = -DoverWorld.Direction(flight.Num("heading"));
            var lateral = new Vector2(tail.Y, -tail.X);
            float wing = _spans[flight.Id("airframe", 0)] * MathF.Cos(flight.Num("bank"));
            var basePoint = flight.Point() + tail * 3;
            wake.Add(new Vapor(basePoint - lateral * wing, basePoint + lateral * wing, time, vapor));
        }
        QueueRedraw();
    }

    private Vector2 Screen(Vector2 position) => _size / 2 + (position - _focus) * _zoom;
    private bool InView(Vector2 position, float margin = 46) => MathF.Abs(position.X - _focus.X) <= _span.X / 2 + margin
        && MathF.Abs(position.Y - _focus.Y) <= _span.Y / 2 + margin;

    public override void _Draw()
    {
        if (!_frame.Exists()) return;
        DrawGroundSites();
        DrawWingsAndExhaust();
        DrawCountermeasures();
        DrawProjectiles();
        DrawBlastEffects();
        DrawApproach();
        DrawDesignations();
    }

    private void DrawGroundSites()
    {
        Vector2[] sizes = [new(33, 29), new(30, 29), new(28, 27), new(30, 27), new(46, 36)];
        foreach (var site in _frame.Items("groundTargets"))
        {
            var world = site.Point();
            if (!InView(world)) continue;
            int kind = site.Text("kind") switch { "radar" => site.Id("team") == 0 ? 1 : 0, "cannon" => 2, "relay" => 3, _ => 4 };
            Vector2 size = sizes[kind] * _zoom, center = Screen(world);
            bool alive = site.Num("health") > 0;
            DrawTextureRectRegion(_sites, new Rect2(center - size / 2, size), new Rect2(kind * 96, alive ? 0 : 96, 96, 96));
            if (!alive) continue;
            if (kind <= 2)
            {
                var target = _frame.Items("aircraft").FirstOrDefault(plane => plane.Id() == site.Id("aimedAt"));
                Vector2 delta = target.Field("flight").Point() - world;
                float heading = target.Exists() ? MathF.Atan2(delta.X, -delta.Y) : 0;
                DrawSetTransform(center + new Vector2(1, kind == 0 ? 9 : 2) * size / 96, heading);
                DrawTextureRectRegion(_sites, new Rect2(-size / 2, size), new Rect2(kind * 96, 192, 96, 96));
                DrawSetTransform(Vector2.Zero);
            }
            var ground = _subject.Field("ground");
            bool designated = ground.On("active") && ground.Text("designated") == site.Text("id");
            bool selected = ground.On("active") && ground.Text("selected") == site.Text("id");
            Color color = designated ? Interface.Amber : selected ? Interface.Threat : new Color("d4ad76ac");
            DrawRect(new Rect2(center - size / 2, size), color, false, selected ? 2 : 1);
            if (site.On("emitting"))
            {
                float pulse = _time % 1.6f / 1.6f;
                DrawArc(center, (10 + pulse * 19) * _zoom, 0, Mathf.Tau, 38, new Color(color, (1 - pulse) * .65f), 1, true);
            }
            var font = GetParent<Control>().GetThemeDefaultFont();
            DrawString(font, center - new Vector2(size.X * .75f, size.Y / 2 + 3), site.Text("name"),
                HorizontalAlignment.Center, size.X * 1.5f, 13, Interface.Text);
        }
    }

    private void DrawWingsAndExhaust()
    {
        foreach (var series in _wake.Values)
        {
            for (int i = 1; i < series.Count; i++)
            {
                var previous = series[i - 1]; var next = series[i];
                if (next.Time - previous.Time > .11f) continue;
                Color white = new(1, 1, 1, Mathf.Clamp(1 - (_time - next.Time) / .65f, 0, 1) * next.Strength * .58f);
                DrawLine(Screen(previous.Left), Screen(next.Left), white, 1.5f, true);
                DrawLine(Screen(previous.Right), Screen(next.Right), white, 1.5f, true);
            }
        }
        foreach (var (point, heading, started) in _booms)
        {
            if (!InView(point)) continue;
            float age = (_time - started) / .52f;
            var center = Screen(point - DoverWorld.Direction(heading) * (2 + age * 9));
            float angle = heading - Mathf.Pi / 2;
            DrawArc(center, (6 + age * 32) * _zoom, angle + .72f, angle + Mathf.Tau - .72f, 30,
                new Color(1, 1, 1, (1 - age) * .48f), 1.4f, true);
        }
        foreach (var plane in _frame.Items("aircraft"))
        {
            var flight = plane.Field("flight");
            var location = DoverWorld.PlanePoint(plane, _time);
            if (!InView(location)) continue;
            var tail = -DoverWorld.Direction(flight.Num("heading"));
            var lateral = new Vector2(tail.Y, -tail.X);
            int index = flight.Id("airframe", 0);
            bool wreck = plane.Field("destroyedAt").Exists();
            if (wreck)
            {
                float age = _time - plane.Num("destroyedAt");
                if (age < 4f) DrawSmoke(Screen(location), Screen(location + tail * 19), 3 * _zoom, .46f * (1 - age / 4));
                continue;
            }
            float burn = Mathf.SmoothStep(0, 1, _burners.GetValueOrDefault(plane.Id()));
            float power = flight.Field("damage").Num("power", 1);
            float brake = flight.Num("airbrakeExtension");
            if (brake > 0) DrawLine(Screen(location + tail * 4), Screen(location + tail * 14), new Color(.87f, .94f, .93f, brake * .21f), 1, true);
            var engines = flight.Field("damage").Items("engines").ToArray();
            var outlets = index == 3 ? _sim.Display.Items("aircraft").ElementAt(3).Items("engineExhausts")
                .Select(pair => new Vector2(pair[0].Num(), pair[1].Num())).ToArray()
                : new Vector2[] { new(-1.45f, index == 1 ? 9.5f : 7.6f), new(1.45f, index == 1 ? 9.5f : 7.6f) };
            for (int i = 0; i < outlets.Length; i++)
            {
                var outlet = outlets[i];
                var nozzle = location + lateral * outlet.X * MathF.Cos(flight.Num("bank")) + tail * outlet.Y;
                float health = i < engines.Length ? engines[i].Num(1) : power;
                if (health < .76f) DrawSmoke(Screen(nozzle), Screen(nozzle + tail * (9 + 16 * (1 - health))), _zoom * 1.6f, .55f * (1 - health));
                if (index == 3 || burn < .01f) continue;
                var start = Screen(nozzle);
                var end = Screen(nozzle + tail * (2 + 10 * burn) * (.95f + MathF.Sin(_time * 36 + i) * .05f));
                DrawColoredPolygon([start - lateral * .7f * _zoom, start + lateral * .7f * _zoom, end], new Color("ffc05acd"));
                DrawColoredPolygon([start - lateral * .31f * _zoom, start + lateral * .31f * _zoom, start.Lerp(end, .68f)], new Color("fff7c5ef"));
            }
        }
    }

    private void DrawSmoke(Vector2 from, Vector2 to, float radius, float alpha)
    {
        for (int i = 0; i < 11; i++)
        {
            float p = i / 11f;
            DrawCircle(from.Lerp(to, p), radius * (.65f + 1.3f * p), new Color(.17f, .21f, .20f, alpha * (1 - p) * .42f), true, -1, true);
        }
    }

    private void DrawCountermeasures()
    {
        foreach (var flare in _frame.Items("flares"))
        {
            if (!InView(flare.Point())) continue;
            float life = Mathf.Clamp(1 - (_time - flare.Num("bornAt")) / _sim.Display.Num("flareLifetime"), 0, 1);
            var point = Screen(flare.Point());
            DrawCircle(point, 5 * life + 1, new Color(1f, .45f, .15f, life * .55f));
            DrawCircle(point, 2.5f, new Color(1f, .86f, .59f, life));
        }
        foreach (var cloud in _frame.Items("chaff"))
        {
            if (!InView(cloud.Point())) continue;
            float life = Mathf.Clamp((_time - cloud.Num("bornAt")) / _sim.Display.Num("chaffLifetime"), 0, 1);
            for (int n = 0; n < 13; n++)
            {
                var offset = Vector2.FromAngle(n * 2.39996f) * (6 + life * 13) * MathF.Sqrt(n / 13f);
                DrawCircle(Screen(cloud.Point() + offset), n % 3 == 0 ? 1.3f : .8f, new Color(.79f, .90f, .87f, (1 - life) * .53f));
            }
        }
    }

    private void DrawProjectiles()
    {
        foreach (var shot in _frame.Items("cannonTracers"))
        {
            float age = _time - shot[4].Num();
            Vector2 source = new(shot[0].Num(), shot[1].Num()), speed = new(shot[2].Num(), shot[3].Num());
            Vector2 point = source + age * speed;
            if (age < 0 || !InView(point)) continue;
            DrawLine(Screen(point - speed * .025f), Screen(point), new Color("ffdb9eda"), 1.35f, true);
        }
        foreach (var missile in _frame.Items("missiles"))
        {
            if (!InView(missile.Point())) continue;
            var path = missile.Items("trail").Select(point => Screen(point.Point())).Append(Screen(missile.Point())).ToArray();
            float alpha = 1 - Mathf.Clamp((_time - missile.Num("poweredUntil")) / .75f, 0, 1);
            if (path.Length > 1) DrawPolyline(path, new Color(.92f, .96f, .95f, .68f * alpha), 1f, true);
            DrawStore(missile.Text("type"), missile.Point(), missile.Num("heading"), 1, _time < missile.Num("poweredUntil"));
        }
        foreach (var weapon in _frame.Items("groundOrdnance"))
        {
            var (point, progress, boosting) = DoverWorld.GroundPosition(weapon, _sim.Display, _time);
            if (!InView(point)) continue;
            string type = weapon.Text("type");
            bool bomb = type == "GB-P";
            float heading = weapon.Num("heading");
            if (!bomb) DrawLine(Screen(point), Screen(point - DoverWorld.Direction(heading) * Math.Min(10, progress * 54)),
                new Color("ffe2b0a0"), 1, true);
            DrawStore(type, point, heading, bomb ? Mathf.Lerp(1, .45f, progress) : 1, boosting);
        }
        foreach (var shot in _frame.Items("defenseShots"))
        {
            if (!InView(shot.Point())) continue;
            var direction = DoverWorld.Direction(shot.Num("heading"));
            bool missile = shot.Text("kind") == "missile";
            DrawLine(Screen(shot.Point()), Screen(shot.Point() - direction * (missile ? 12 : 5)), new Color("ffc58be0"), missile ? 2 : 1.5f, true);
            if (missile) DrawStore("SAM", shot.Point(), shot.Num("heading"), 1, true);
        }
        var strike = _frame.Field("strike");
        if (strike.Exists() && _time < strike.Num("impactAt"))
        {
            Vector2 target = _sim.Mission.Field("factory").Point();
            float t = Mathf.Clamp((_time - strike.Num("droppedAt")) / (strike.Num("impactAt") - strike.Num("droppedAt")), 0, 1);
            DrawArc(Screen(target), Mathf.Lerp(22, 7, t) * _zoom, 0, Mathf.Tau, 32, Interface.Amber, 1, true);
            DrawCircle(Screen(strike.Point().Lerp(target, t)), Mathf.Lerp(2.1f, .9f, t) * _zoom, Interface.Amber);
        }
    }

    private void DrawStore(string type, Vector2 world, float heading, float size, bool flame)
    {
        if (!_stores.TryGetValue(type, out var art)) return;
        DrawSetTransform(Screen(world), heading, Vector2.One * (_zoom * size));
        foreach (Vector2[] fin in art.Fins) DrawColoredPolygon(fin, art.Wing);
        DrawColoredPolygon(art.Body, art.Hull);
        DrawColoredPolygon(art.Nose, art.Cap);
        if (flame)
        {
            float z = art.Length / 2;
            DrawColoredPolygon([new(-.15f, z), new(.15f, z), new(0, z + 1.5f)], new Color("ffeea5ee"));
        }
        DrawSetTransform(Vector2.Zero);
    }

    private void DrawBlastEffects()
    {
        foreach (var blast in _frame.Items("explosions"))
        {
            float p = (_time - blast.Num("time")) / _sim.Display.Num("explosionSeconds");
            if (p < 0 || p >= 1 || !InView(blast.Point(), 90)) continue;
            float radius = blast.Num("size") * _zoom;
            Vector2 center = Screen(blast.Point());
            float ring = radius * (.28f + p * 1.16f);
            DrawArc(center, ring, 0, Mathf.Tau, 37, new Color(1, .81f, .51f, .68f * (1 - p)), 1.65f, true);
            for (int i = 0; i < 21; i++)
            {
                float scatter = ((i * 71) % 13) / 13f;
                Vector2 offset = Vector2.FromAngle(i * 2.39996f) * ring * scatter;
                Color fire = p < .32f ? new Color(1f, .58f + scatter * .28f, .24f, .76f * (1 - p)) : new Color(.24f, .22f, .19f, .48f * (1 - p));
                DrawCircle(center + offset, Math.Max(1, radius * (.12f + .16f * scatter) * (1 - p * .7f)), fire, true, -1, true);
            }
            if (p < .11f) DrawCircle(center, radius * (.38f - p), new Color(1, .91f, .68f, 1 - p / .11f), true, -1, true);
        }
    }

    private void DrawApproach()
    {
        var flight = _subject.Field("flight");
        if (flight.Num("speed") > _sim.Display.Field("runway").Num("captureMaxKph", 460)) return;
        var runway = _sim.Display.Field("runway");
        foreach (var field in _sim.Display.Items("airfields").Where(site => site.Id("team", _subject.Id("team")) == _subject.Id("team")))
        {
            if (!InView(field.Point(), 360)) continue;
            float half = runway.Num("lengthM") * _sim.Display.Num("worldUnitsPerKilometer") / 2000;
            var dir = DoverWorld.Direction(field.Num("heading"));
            foreach (int side in new[] { -1, 1 })
            {
                var from = field.Point() + dir * half * side;
                DrawDashedLine(Screen(from), Screen(from + dir * side * 71), new Color("d5e89a84"), 1, 6, true, true);
            }
        }
    }

    private void DrawDesignations()
    {
        var radar = _subject.Field("radar");
        var rack = _subject.Field("rack");
        int target = _subject.Text("weapon") == "ir" ? rack.Id("target") : radar.Id("target", radar.Id("twsTarget"));
        if (target < 0) return;
        var selected = _frame.Items("aircraft").FirstOrDefault(plane => plane.Id() == target);
        if (!selected.Exists() || !InView(selected.Field("flight").Point())) return;
        Vector2 center = Screen(selected.Field("flight").Point());
        float radius = selected.Text("role") == "bomber" ? 30 : 13;
        DrawRect(new Rect2(center - Vector2.One * radius * _zoom, Vector2.One * radius * 2 * _zoom), Interface.Amber, false, 1.3f);
    }
}
