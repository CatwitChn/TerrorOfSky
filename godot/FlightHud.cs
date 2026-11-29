using System.Text.Json;
using Godot;

namespace TerrorOfSky;

internal readonly record struct RadarWarning(float Angle, float Range, int Level);

internal partial class FlightHud : Control
{
    private readonly Simulation _sim;
    private readonly Action _pause;
    private readonly Action<string> _lesson;
    private readonly Action<bool> _sound;
    private readonly Action<float> _volume;
    private readonly HudMap _map;
    private JsonElement _frame, _pilot, _subject, _weapon;
    private float _time, _scale;
    private Vector2 _layout;
    private bool _scores, _spectating, _groundMode;
    private PanelContainer _guide = null!;
    private HBoxContainer _toolbar = null!;
    private Label _guideTitle = null!, _guideText = null!;
    private Button _guideNext = null!;
    private Font _font = null!;
    private static readonly Color Background = new("0a232cde");
    private static readonly Color Line = new("568080");
    private static readonly Color Grid = new("3c67686b");
    public List<RadarWarning> Warnings { get; } = [];

    public FlightHud(Simulation sim, Action pause, Action<string> lesson, Action<bool> sound, Action<float> volume)
    {
        _sim = sim;
        _pause = pause;
        _lesson = lesson;
        _sound = sound;
        _volume = volume;
        _map = new HudMap(sim);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public override void _Ready()
    {
        _font = GetThemeDefaultFont();
        AddChild(_map);
        var toolbar = _toolbar = new HBoxContainer();
        toolbar.AddThemeConstantOverride("separation", 7);
        var mute = new CheckButton { Text = "声音", ButtonPressed = true, FocusMode = FocusModeEnum.None };
        mute.Toggled += enabled => _sound(enabled);
        var volume = new HSlider { MinValue = 0, MaxValue = 1, Step = .05, Value = 1,
            CustomMinimumSize = new Vector2(57, 0), TooltipText = "音量", FocusMode = FocusModeEnum.None,
            SizeFlagsVertical = SizeFlags.ShrinkCenter };
        volume.ValueChanged += level => _volume((float)level);
        toolbar.AddChild(mute);
        toolbar.AddChild(volume);
        toolbar.AddChild(Interface.Button("按键", ShowControls));
        toolbar.AddChild(Interface.Button("暂停", _pause));
        AddChild(toolbar);
        toolbar.SetAnchorsPreset(LayoutPreset.TopRight);
        toolbar.OffsetLeft = -278;
        toolbar.OffsetRight = -18;
        toolbar.OffsetTop = 15;
        toolbar.OffsetBottom = 54;
        var wordmark = Interface.Label("TERROR OF SKY", 23);
        wordmark.Position = new Vector2(18, 15);
        AddChild(wordmark);

        _guide = Interface.Panel(true);
        _guide.CustomMinimumSize = new Vector2(275, 0);
        var text = new VBoxContainer();
        _guide.AddChild(text);
        _guideTitle = Interface.Label("", 16, Interface.Accent);
        _guideText = Interface.Label("", 14);
        _guideText.CustomMinimumSize = new Vector2(249, 0);
        _guideText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        text.AddChild(_guideTitle);
        text.AddChild(_guideText);
        var buttons = new HBoxContainer();
        text.AddChild(buttons);
        _guideNext = Interface.Button("继续", () => _lesson("continue"));
        buttons.AddChild(_guideNext);
        buttons.AddChild(Interface.Button("结束引导", () => _lesson("skip")));
        AddChild(_guide);
        _guide.Position = new Vector2(18, 58);
        _guide.Hide();
    }

    private void ShowControls()
    {
        var help = new AcceptDialog { Title = "飞行按键", DialogText =
            "W / S  加减油门，满油门松开 W 后再按开启加力\nA / D  转向     B  减速板     右键  观察周边\nSpace  发射或投放     F  航炮     Q  选择武器\nT  锁定或指定     Y  换目标     G  雷达模式     H  对地模式\nX  热诱弹     C  箔条     U  跟随武器     Tab  战绩\n坠毁动画结束后按任意键，进入观战。左键切换队友。" };
        help.Confirmed += help.QueueFree;
        help.Canceled += help.QueueFree;
        AddChild(help);
        help.PopupCentered(new Vector2I(525, 320));
    }

    public void ShowFrame(JsonElement frame, JsonElement pilot, JsonElement subject, JsonElement weapon, float time, bool scores, bool spectating)
    {
        _frame = frame; _pilot = pilot; _subject = subject; _weapon = weapon;
        _time = time; _scores = scores; _spectating = spectating;
        _groundMode = subject.Field("ground").On("active") && !subject.Field("destroyedAt").Exists();
        _scale = Math.Min(1.12f, Math.Min(Size.X / 1150, Size.Y / 724));
        _layout = Size / Math.Max(.1f, _scale);
        CalculateWarnings();
        var tutorial = frame.Field("tutorial");
        _guide.Visible = tutorial.Exists() && tutorial.Text("id") != "complete" && !scores;
        if (_guide.Visible)
        {
            var feedback = tutorial.Field("feedback");
            _guideTitle.Text = $"教程 {tutorial.Id("index"):00}/{tutorial.Id("total"):00}  ·  {tutorial.Text("title")}";
            _guideText.Text = feedback.Exists() ? tutorial.Text("detail") + "\n" + feedback.Text("text") : tutorial.Text("detail");
            _guideNext.Visible = feedback.On("confirm");
            _guideNext.Text = feedback.Text("kind") == "retry" ? "重试" : "继续";
        }
        Rect2 map = MapRect();
        const float margin = 10;
        _map.Position = (map.Position + new Vector2(margin, 31)) * _scale;
        _map.Size = new Vector2(map.Size.X - margin * 2, _groundMode ? (map.Size.X - margin * 2) / 2 : map.Size.Y - 55) * _scale;
        _map.Visible = !scores;
        _map.ShowFrame(frame, subject, _groundMode);
        QueueRedraw();
    }

    private Rect2 MapRect() => new(_layout.X - 255, _layout.Y - 258, 237, 238);
    internal bool ToolbarFits => new Rect2(Vector2.Zero, Size).Encloses(_toolbar.GetRect());
    private Rect2 RadarRect() => new(_layout.X - 255, _layout.Y - 431, 237, 160);
    private Rect2 FlightRect() => new(18, _layout.Y - 304, 201, 284);
    private Rect2 WarningRect() => new(18, _layout.Y - 471, 201, 155);

    private void Panel(Rect2 area, string title, string suffix = "")
    {
        DrawRect(area, Background);
        DrawRect(area, Line, false, 1);
        Caption(area.Position + new Vector2(10, 20), title, 14, Interface.Text);
        if (suffix.Length > 0) Right(area.Position + new Vector2(area.Size.X - 9, 20), suffix, 12, Interface.Accent);
    }

    private void Caption(Vector2 at, string text, int size = 14, Color? color = null) =>
        DrawString(_font, at, text, HorizontalAlignment.Left, -1, size, color ?? Interface.Text);
    private void Right(Vector2 end, string text, int size = 14, Color? color = null) =>
        Caption(end - new Vector2(_font.GetStringSize(text, fontSize: size).X, 0), text, size, color);
    private void Center(Vector2 middle, string text, int size = 14, Color? color = null) =>
        Caption(middle - new Vector2(_font.GetStringSize(text, fontSize: size).X / 2, 0), text, size, color);

    public override void _Draw()
    {
        if (!_frame.Exists() || _scale <= 0) return;
        DrawSetTransform(Vector2.Zero, 0, new Vector2(_scale, _scale));
        if (_scores) { DrawScores(); return; }
        DrawHeading();
        DrawFlight();
        DrawRwr();
        DrawRadar();
        DrawMap();
        if (_weapon.Exists()) DrawWeaponCamera(); else DrawLoadout();
    }

    private void DrawHeading()
    {
        var flight = _subject.Field("flight");
        int heading = ((int)MathF.Round(Mathf.RadToDeg(flight.Num("heading"))) % 360 + 360) % 360;
        float center = _layout.X / 2;
        var ruler = new Rect2(center - 132, 15, 264, 42);
        DrawRect(ruler, Background);
        for (int offset = -30; offset <= 30; offset += 10)
        {
            float mark = center + offset * 3.8f;
            int label = ((heading / 10 * 10 + offset) % 360 + 360) % 360;
            DrawLine(new Vector2(mark, 20), new Vector2(mark, 27), offset == 0 ? Interface.Amber : Line);
            Center(new Vector2(mark, 38), $"{label:000}", 11, Interface.Muted);
        }
        Center(new Vector2(center, 52), $"航向 {heading:000}°", 13, Interface.Accent);
        int left = (int)Math.Max(0, _sim.Mission.Num("timeLimit") - _frame.Num("time"));
        string labelMission = _sim.Mission.Text("name");
        if (_sim.Mission.Field("timeLimit").Exists()) labelMission += $"   {left / 60}:{left % 60:00}";
        var targets = _frame.Items("groundTargets").Where(site => site.On("objective")).ToArray();
        if (targets.Length > 0) labelMission += $"   地面目标 {targets.Count(site => site.Num("health") > 0)}/{targets.Length}";
        Center(new Vector2(center, 78), labelMission, 14, Interface.Text);
        if (_spectating) Center(new Vector2(center, 101), "观战 · 左键切换", 14, Interface.Amber);
        else if (_pilot.Field("destroyedAt").Exists() && _time - _pilot.Num("destroyedAt") >= 2.95f)
            Center(new Vector2(center, 101), "座机已被击毁 · 按任意键观战", 15, Interface.Threat);
    }

    private void DrawFlight()
    {
        var area = FlightRect();
        var model = _sim.Display.Items("aircraft").ElementAt(_subject.Field("flight").Id("airframe", 0));
        Panel(area, "飞机状态", model.Text("name"));
        Vector2 a = area.Position;
        var flight = _subject.Field("flight");
        var damage = flight.Field("damage");
        var dial = a + new Vector2(73, 89);
        float speed = flight.Num("speed"), max = model.Num("topSpeedKph", 2000);
        float arc = 1.50f * Mathf.Pi;
        float begin = .75f * Mathf.Pi;
        DrawArc(dial, 46, begin, begin + arc, 45, Line, 2, true);
        for (int i = 0; i <= 12; i++)
        {
            var direction = Vector2.FromAngle(begin + arc * i / 12);
            DrawLine(dial + direction * (i % 3 == 0 ? 38 : 42), dial + direction * 46, Interface.Muted, 1, true);
        }
        var needle = Vector2.FromAngle(begin + arc * Mathf.Clamp(speed / max, 0, 1));
        DrawLine(dial + needle * 37, dial + needle * 48, Interface.Amber, 2, true);
        Center(dial + new Vector2(0, 6), $"{speed:0}", 29, Interface.Accent);
        Center(dial + new Vector2(0, 26), "km/h", 11, Interface.Muted);
        float throttle = flight.Num("throttle");
        Vector2 rod = a + new Vector2(153, 49);
        Center(rod - new Vector2(0, 7), "油门", 12);
        DrawRect(new Rect2(rod - new Vector2(4, 0), new Vector2(8, 78)), Grid);
        for (int i = 0; i <= 4; i++) DrawLine(rod + new Vector2(-8, 19.5f * i), rod + new Vector2(8, 19.5f * i), Line);
        Color throttleColor = flight.On("afterburner") ? Interface.Amber : Interface.Accent;
        DrawRect(new Rect2(rod + new Vector2(-11, 76 - 76 * throttle), new Vector2(22, 5)), throttleColor);
        Center(rod + new Vector2(0, 95), flight.On("afterburner") ? "加力" : $"{throttle:P0}", 13, throttleColor);
        DrawLine(a + new Vector2(10, 151), a + new Vector2(191, 151), Line);
        Caption(a + new Vector2(11, 173), $"过载 {flight.Num("loadFactor", 1):0.0} G  ·  马赫 {speed / _sim.Display.Num("machOneKph"):0.00}", 13);
        float fuel = flight.Num("fuel", 1);
        int endurance = (int)flight.Num("fuelSeconds");
        Caption(a + new Vector2(11, 196), $"燃油 {fuel:P0}    {endurance / 60}:{endurance % 60:00}", 13, fuel <= .25f ? Interface.Amber : Interface.Text);
        DrawRect(new Rect2(a + new Vector2(11, 203), new Vector2(178, 4)), Grid);
        DrawRect(new Rect2(a + new Vector2(11, 203), new Vector2(178 * fuel, 4)), fuel <= .25f ? Interface.Threat : Interface.Accent);
        Caption(a + new Vector2(11, 226), $"动力 {damage.Num("power", 1):P0}   操控 {damage.Num("control", 1):P0}   结构 {damage.Num("structure", 1):P0}", 12);
        Caption(a + new Vector2(11, 248), $"X 热诱 {Math.Max(0, _subject.Field("flareRack").Id("ammo"))}    C 箔条 {Math.Max(0, _subject.Field("chaffRack").Id("ammo"))}", 13);
        string state = flight.Text("phase") switch { "approach" => "自动进近", "landing" or "rollout" => "着陆滑行",
            "service" => "补给与维修", "ready" => "补给完成 · W 起飞", "takeoff" or "climb" => "起飞爬升",
            _ => flight.On("airbrake") ? "减速板已开启" : "" };
        if (state.Length > 0) Caption(a + new Vector2(11, 270), state, 13, Interface.Amber);
        else
        {
            var airfield = _sim.Display.Items("airfields").First(item => item.Id("team") == _subject.Id("team"));
            float km = airfield.Point().DistanceTo(flight.Point()) / _sim.Display.Num("worldUnitsPerKilometer");
            if (km < 8 || fuel <= .25f) Caption(a + new Vector2(11, 270), $"{airfield.Text("name")}  {km:0.0} km", 12, Interface.Accent);
        }
    }

    private void CalculateWarnings()
    {
        Warnings.Clear();
        if (_subject.Field("destroyedAt").Exists()) return;
        int id = _subject.Id(), team = _subject.Id("team");
        var flight = _subject.Field("flight");
        void Add(Vector2 location, int level)
        {
            Vector2 direction = (location - flight.Point()).Rotated(-flight.Num("heading"));
            Warnings.Add(new RadarWarning(MathF.Atan2(direction.X, -direction.Y), direction.Length() / _sim.Display.Num("worldUnitsPerKilometer"), level));
        }

        foreach (var site in _frame.Items("groundTargets"))
            if (site.On("emitting") && site.Id("aimedAt") == id && site.Num("health") > 0) Add(site.Point(), 2);
        foreach (var shot in _frame.Items("defenseShots"))
            if (shot.Text("kind") == "missile" && shot.Id("target") == id && !shot.Field("lostAt").Exists()) Add(shot.Point(), 3);
        foreach (var emitter in _frame.Items("aircraft"))
        {
            if (emitter.Id("team") == team || emitter.Field("destroyedAt").Exists()) continue;
            var radar = emitter.Field("radar");
            bool locked = radar.Id("target") == id;
            bool scanned = radar.Items("echoes").Any(echo => echo[0].Num() == id && _frame.Num("time") - echo[1].Num("time") <= 1.35f);
            if (locked || scanned) Add(emitter.Field("flight").Point(), locked ? 2 : 1);
        }
        if (!_sim.Display.Items("aircraft").ElementAt(flight.Id("airframe", 0)).On("launchWarning")) return;
        foreach (var missile in _frame.Items("missiles"))
        {
            if (missile.Id("team") == team || missile.Id("target") != id || missile.Field("lostAt").Exists()) continue;
            if (_sim.Display.Field("missiles").Field(missile.Text("type")).Text("guidance") != "ir") Add(missile.Point(), 3);
        }
    }

    private void DrawRwr()
    {
        int severity = Warnings.Count == 0 ? 0 : Warnings.Max(item => item.Level);
        Rect2 panel = WarningRect();
        Panel(panel, "RWR", severity switch { 3 => "雷达弹告警", 2 => "被锁定", 1 => "雷达照射", _ => "静默" });
        Vector2 origin = panel.Position + new Vector2(panel.Size.X / 2, 88);
        for (int r = 23; r <= 46; r += 23) DrawArc(origin, r, 0, Mathf.Tau, 44, Line, 1, true);
        for (int i = 0; i < 4; i++)
        {
            Vector2 axis = Vector2.FromAngle(i * Mathf.Pi / 2);
            DrawLine(origin + axis * 42, origin + axis * 50, Line, 1, true);
        }
        DrawCircle(origin, 2, Interface.Accent);
        foreach (var alert in Warnings)
        {
            Color color = alert.Level == 3 ? Interface.Threat : alert.Level == 2 ? Interface.Amber : Interface.Accent;
            Vector2 point = origin + DoverWorld.Direction(alert.Angle) * (13 + Math.Min(alert.Range / 22, 1) * 32);
            if (alert.Level >= 2) DrawLine(origin, point, new Color(color, .47f), 1, true);
            DrawRect(new Rect2(point - Vector2.One * 3.5f, Vector2.One * 7), color, false, 1.25f);
        }
    }

    private void DrawRadar()
    {
        var radar = _subject.Field("radar");
        string displayMode = radar.Text("mode").ToUpperInvariant();
        string mode = radar.Field("target").Exists() ? "硬锁" : "搜索";
        Rect2 panel = RadarRect();
        Panel(panel, "雷达", $"{displayMode} {mode}");
        var model = _sim.Display.Items("aircraft").ElementAt(_subject.Field("flight").Id("airframe", 0)).Field("radar");
        var area = new Rect2(panel.Position + new Vector2(20, 30), panel.Size - new Vector2(33, 53));
        DrawRect(area, Grid, false, 1);
        float range = Math.Max(1, model.Num("displayKm", 30));
        for (int i = 0; i <= 4; i++)
        {
            float x = area.Position.X + area.Size.X * i / 4;
            DrawLine(new Vector2(x, area.Position.Y), new Vector2(x, area.End.Y), Grid, 1);
        }
        for (int i = 0; i <= 3; i++)
        {
            float y = area.End.Y - area.Size.Y * i / 3;
            DrawLine(new Vector2(area.Position.X, y), new Vector2(area.End.X, y), Grid, 1);
            Right(new Vector2(area.Position.X - 2, y + 4), $"{range * i / 3:0}", 10, Interface.Muted);
        }
        float angle = Math.Max(.01f, model.Num("scanAngle", 1));
        float sweep = 1 - MathF.Abs(2 * (_time % Math.Max(.1f, model.Num("scanSeconds", 2)) / Math.Max(.1f, model.Num("scanSeconds", 2))) - 1);
        float trace = area.Position.X + area.Size.X * sweep;
        DrawLine(new Vector2(trace, area.Position.Y), new Vector2(trace, area.End.Y), new Color(Interface.Accent, .42f), 1, true);
        foreach (var echo in radar.Items("echoes"))
        {
            var hit = echo[1];
            var local = (hit.Point() - _subject.Field("flight").Point()).Rotated(-_subject.Field("flight").Num("heading"));
            float a = MathF.Atan2(local.X, -local.Y);
            float distance = local.Length() / _sim.Display.Num("worldUnitsPerKilometer");
            if (Math.Abs(a) > angle || distance > range) continue;
            var point = new Vector2(area.Position.X + (.5f + a / angle * .5f) * area.Size.X, area.End.Y - distance / range * area.Size.Y);
            bool selected = radar.Id("selected") == (int)echo[0].Num() || radar.Id("target") == (int)echo[0].Num();
            DrawRect(new Rect2(point - new Vector2(5, 3), new Vector2(10, 6)), selected ? Interface.Amber : Interface.Accent, !selected, 1.25f);
        }
        Caption(area.End - new Vector2(area.Size.X, -15), $"−{Mathf.RadToDeg(angle):0}°", 10, Interface.Muted);
        Right(area.End + new Vector2(0, 15), $"{Mathf.RadToDeg(angle):0}°", 10, Interface.Muted);
    }

    private void DrawMap()
    {
        Rect2 panel = MapRect();
        Panel(panel, _groundMode ? "对地 · 前方 10 km" : "战术地图", _groundMode ? "↑ 机头" : "× 60 km");
        if (_groundMode)
        {
            float y = panel.Position.Y + 148;
            string current = _subject.Field("ground").Text("selected");
            foreach (var (site, local) in _map.GroundContacts().Take(4))
            {
                bool selected = site.Text("id") == current;
                if (selected) DrawRect(new Rect2(panel.Position.X + 8, y - 14, panel.Size.X - 16, 18), new Color("244b47b5"));
                Caption(new Vector2(panel.Position.X + 12, y), site.Text("name"), 12, selected ? Interface.Amber : Interface.Text);
                Right(new Vector2(panel.End.X - 12, y), $"{local.Length():0.0} km", 12, Interface.Muted);
                y += 19;
            }
            if (y == panel.Position.Y + 148) Center(new Vector2(panel.GetCenter().X, y + 10), "前方暂无地面目标", 12, Interface.Muted);
        }
        Caption(panel.Position + new Vector2(11, panel.Size.Y - 8), "© OpenStreetMap contributors", 10, Interface.Muted);
    }

    private Rect2 LowerPanel(float width, float height) => new((_layout.X - width) / 2, _layout.Y - height - 20, width, height);

    private void DrawLoadout()
    {
        Rect2 panel = LowerPanel(Math.Min(420, _layout.X - 510), _groundMode ? 111 : 84);
        var ground = _subject.Field("ground");
        Panel(panel, "挂载", _groundMode ? "对地 · Q 切弹 · H 切换" : "对空 · Q 切弹");
        var weapons = _groundMode ? ground.Items("racks").ToArray() : new[] { _subject.Field("rack"), _subject.Field("radarRack"), _subject.Field("activeRack") }
            .Where(value => value.Field("type").Exists()).ToArray();
        float width = (panel.Size.X - 20) / (weapons.Length + (_groundMode ? 0 : 1));
        int i = 0;
        foreach (var rack in weapons)
        {
            string selected = _groundMode ? ground.Text("type") : _subject.Text("weapon") switch
                { "sarh" => _subject.Field("radarRack").Text("type"), "arh" => _subject.Field("activeRack").Text("type"), _ => _subject.Field("rack").Text("type") };
            var card = new Rect2(panel.Position + new Vector2(10 + i * width, 29), new Vector2(width - 4, 40));
            bool highlighted = selected == rack.Text("type");
            DrawRect(card, highlighted ? new Color("214843") : new Color("132f34"));
            DrawRect(card, highlighted ? Interface.Accent : Grid, false, 1);
            Caption(card.Position + new Vector2(5, 16), rack.Text("type"), 13);
            Right(card.End - new Vector2(5, 7), $"{rack.Id("ammo", 0):00}", 13, Interface.Accent);
            var art = _sim.StoreOutline(rack.Text("type"));
            for (int n = 0; n < rack.Id("capacity", 0); n++)
            {
                Vector2 origin = card.Position + new Vector2(8 + n * 5, 30);
                Color color = n < rack.Id("ammo") ? Interface.Accent : Line;
                foreach (Vector2[] fin in art.Fins) DrawColoredPolygon(Project(fin), color);
                DrawColoredPolygon(Project(art.Body), color);
                DrawPolyline(Project(art.Body.Append(art.Body[0]).ToArray()), color, .6f, true);
                Vector2[] Project(Vector2[] points) => points.Select(point => origin + point * 2.3f).ToArray();
            }
            i++;
        }
        var final = panel.Position + new Vector2(10 + i * width, 30);
        if (!_groundMode)
        {
            Caption(final + new Vector2(4, 14), "航炮 · F", 13);
            Caption(final + new Vector2(4, 35), $"{Math.Max(_subject.Id("cannonAmmo"), 0)} 发", 13, Interface.Accent);
            return;
        }
        var target = _frame.Items("groundTargets").FirstOrDefault(site => site.Text("id") == ground.Text("selected"));
        string targetName = target.Text("name", "无可用地面目标");
        string message = ground.Text("blocked");
        if (message.Length == 0) message = ground.Text("type") == "GB-P" ? "可投放 · 空格" : "可发射 · 空格";
        if (ground.Field("feedback").Exists() && _time - ground.Field("feedback").Num("time") < 2)
            message = ground.Field("feedback").Text("text");
        Center(new Vector2(panel.GetCenter().X, panel.End.Y - 22), $"{targetName} · T 指定 · Y 换目标", 12, Interface.Muted);
        Center(new Vector2(panel.GetCenter().X, panel.End.Y - 5), message, 13, Interface.Amber);
    }

    private void DrawWeaponCamera()
    {
        var box = LowerPanel(335, 105);
        string type = _weapon.Text("type");
        var ground = _sim.Display.Field("groundWeapons").Field(type);
        string name = ground.Exists() ? ground.Text("label") : "导弹";
        Panel(box, $"{type} {name}视角", "U 跟踪");
        var telemetry = _weapon.Field("telemetry");
        float speed = telemetry.Num("speedKph"), distance = telemetry.Num("distanceKm");
        float km = _sim.Display.Num("worldUnitsPerKilometer");
        string status;
        if (ground.Exists())
        {
            float time = Mathf.Clamp(_time, _weapon.Num("bornAt"), _weapon.Num("impactAt"));
            var sample = DoverWorld.GroundPosition(_weapon, _sim.Display, time);
            float earlier = Math.Max(_weapon.Num("bornAt"), time - .05f);
            if (time > earlier) speed = sample.Point.DistanceTo(DoverWorld.ProjectilePoint(_weapon, _sim.Display, earlier)) / (time - earlier) * 3600 / km;
            distance = sample.Point.DistanceTo(_weapon.Point()) / km;
            status = _weapon.Field("lostAt").Exists() ? "脱锁偏航" : ground.Text("mode") == "bomb" ? "制导滑翔" : "对地引导";
            if (sample.Boosting) status += " · 助推";
        }
        else status = _weapon.Field("lostAt").Exists() ? "脱锁直飞" : _weapon.On("activeRadar") ? "主动雷达"
            : _time < _weapon.Num("boostUntil") ? "助推" : _time < _weapon.Num("poweredUntil") ? "续推" : "无动力滑行";
        if (_weapon.Field("explosion").Exists()) status = _weapon.Text("endStatus");
        var a = box.Position;
        Caption(a + new Vector2(10, 44), $"速度 {speed:0} km/h   ·   马赫 {speed / _sim.Display.Num("machOneKph"):0.00}", 14);
        Caption(a + new Vector2(10, 66), $"已飞行 {distance:0.00} km" + (telemetry.Exists() ? $"   ·   过载 {telemetry.Num("loadG"):0.0} G" : ""), 14);
        Caption(a + new Vector2(10, 89), status, 14, Interface.Amber);
    }

    private void DrawScores()
    {
        var records = _frame.Items("aircraft").OrderBy(plane => plane.Id("team")).ThenByDescending(plane => plane.Field("combatStats").Id("points")).ToArray();
        float width = Math.Min(700, _layout.X - 60);
        float height = Math.Min(_layout.Y - 70, 102 + records.Length * 28 + 54);
        Rect2 area = new((_layout.X - width) / 2, (_layout.Y - height) / 2, width, height);
        Panel(area, "本局战绩", "松开 Tab 返回");
        Vector2 a = area.Position + new Vector2(16, 54);
        foreach (var group in records.GroupBy(plane => plane.Id("team")))
        {
            Caption(a, group.Key == 0 ? "英国" : "法国", 16, group.Key == 0 ? Interface.Accent : Interface.Amber);
            Right(new Vector2(area.End.X - 16, a.Y), "击毁     助攻     被击毁     得分", 13, Interface.Muted);
            a.Y += 24;
            foreach (var plane in group)
            {
                var stats = plane.Field("combatStats");
                if (plane.Id() == _sim.PlayerId) DrawRect(new Rect2(a - new Vector2(5, 16), new Vector2(width - 22, 24)), new Color("214742"));
                string name = plane.Id() == _sim.PlayerId ? "玩家" : plane.Text("name", "AI " + (plane.Id("slot") + 1));
                Caption(a, name, 14);
                Caption(a + new Vector2(width * .25f, 0), _sim.Display.Items("aircraft").ElementAt(plane.Field("flight").Id("airframe", 0)).Text("name"), 14, Interface.Muted);
                Right(new Vector2(area.End.X - 17, a.Y), $"{stats.Id("kills"),3}         {stats.Id("assists"),3}         {stats.Id("losses"),3}         {stats.Id("points"),4}", 13);
                a.Y += 25;
            }
            a.Y += 13;
        }
    }
}
