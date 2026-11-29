using System.Text.Json;
using Godot;

namespace TerrorOfSky;

internal readonly record struct RadarWarning(float Angle, float Range, int Level);

internal partial class FlightHud : Control
{
    private readonly Simulation _sim;
    private readonly Action _backToLobby;
    private readonly Action<string> _lesson;
    private readonly Action<bool> _sound;
    private readonly Action<float> _volume;
    private readonly HudMap _map;
    private JsonElement _frame, _pilot, _subject, _weapon;
    private float _time, _scale;
    private Vector2 _layout;
    private bool _scores, _spectating, _groundMode;
    private PanelContainer _guide = null!;
    private VBoxContainer _toolbar = null!;
    private Button _back = null!, _aircraftBadge = null!;
    private Control _soundPanel = null!;
    private Label _guideTitle = null!, _guideText = null!;
    private Button _guideNext = null!;
    private Font _font = null!;
    private readonly Font _numbers = new SystemFont { FontNames = ["Cascadia Mono", "Consolas", "DejaVu Sans Mono"], FontWeight = 700 };
    private readonly StyleBoxFlat _surface = Interface.Surface("0b1c22ef", "7aa79963", 0);
    private static readonly Color Background = new("0b1c22e8");
    private static readonly Color Screen = new("061a1f");
    private static readonly Color Line = new("41635e");
    private static readonly Color Grid = new("3c67686b");
    public List<RadarWarning> Warnings { get; } = [];

    public FlightHud(Simulation sim, Action backToLobby, Action<string> lesson, Action<bool> sound, Action<float> volume)
    {
        _sim = sim;
        _backToLobby = backToLobby;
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
        _toolbar = FlightMenu.Column(this, 5);
        var wordmark = FlightMenu.Label("TERROR OF SKY", 25, new Color("eff4f0"), bold: true);
        wordmark.LabelSettings.Font = new FontVariation { BaseFont = wordmark.LabelSettings.Font, SpacingGlyph = 2 };
        _toolbar.AddChild(wordmark);
        var actions = FlightMenu.Row(_toolbar, 5);
        _aircraftBadge = HudButton("F-15A", () => { });
        _aircraftBadge.MouseFilter = MouseFilterEnum.Ignore;
        _aircraftBadge.AddThemeColorOverride("font_color", new Color("f7cb6b"));
        actions.AddChild(_aircraftBadge);
        actions.AddChild(HudButton("按键", ShowControls));
        actions.AddChild(HudButton("声音", () => _soundPanel.Visible = !_soundPanel.Visible));
        _soundPanel = Interface.Panel(true);
        _toolbar.AddChild(_soundPanel);
        var controls = FlightMenu.Row(_soundPanel, 6);
        var mute = new CheckButton { Text = "启用音效", ButtonPressed = true, FocusMode = FocusModeEnum.None };
        mute.Toggled += enabled => _sound(enabled);
        var volume = new HSlider { MinValue = 0, MaxValue = 1, Step = .05, Value = 1,
            CustomMinimumSize = new Vector2(57, 0), TooltipText = "音量", FocusMode = FocusModeEnum.None,
            SizeFlagsVertical = SizeFlags.ShrinkCenter };
        volume.ValueChanged += level => _volume((float)level);
        controls.AddChild(mute);
        controls.AddChild(volume);
        _soundPanel.Hide();
        AddChild(_back = HudButton("返回大厅", _backToLobby));
        _back.CustomMinimumSize = new Vector2(80, 36);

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

    private static Button HudButton(string text, Action action)
    {
        var button = Interface.Button(text, action);
        button.AddThemeStyleboxOverride("normal", Interface.Surface("0b1c22e8", "58767680", 6));
        button.AddThemeFontSizeOverride("font_size", 13);
        button.CustomMinimumSize = new Vector2(0, 30);
        return button;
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
        _scale = Math.Min(1.14f, Math.Min(Size.X / 1280, Size.Y / 800));
        _layout = Size / Math.Max(.1f, _scale);
        _toolbar.Scale = _back.Scale = Vector2.One * _scale;
        _toolbar.Position = new Vector2(Gutter, 24) * _scale;
        _back.Position = new Vector2(_layout.X - Gutter - _back.GetCombinedMinimumSize().X, 24) * _scale;
        _aircraftBadge.Text = _sim.Display.Items("aircraft").ElementAt(subject.Field("flight").Id("airframe", 0)).Text("name");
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
        _guide.Position = new Vector2(Gutter, _soundPanel.Visible ? 150 : 109) * _scale;
        Rect2 map = MapRect();
        float margin = _groundMode ? 9 : 0;
        _map.Position = (map.Position + new Vector2(margin, _groundMode ? 37 : 27)) * _scale;
        float mapWidth = map.Size.X - margin * 2;
        _map.Size = new Vector2(mapWidth, _groundMode ? mapWidth / 2 : mapWidth) * _scale;
        _map.Visible = !scores;
        _map.ShowFrame(frame, subject, _groundMode);
        QueueRedraw();
    }

    private float Gutter => Mathf.Clamp(_layout.X * .026f, 14, 40);
    private float Bottom => _layout.Y - Mathf.Clamp(_layout.Y * .032f, 10, 28);
    private float Sensors => Mathf.Clamp(_layout.Y * .32f, 120, 340);
    private Rect2 MapRect() => new(_layout.X - Gutter - 250, Bottom - 299, 250, 299);
    internal bool ToolbarFits => _toolbar.Position.X >= 0 && _back.Position.X + _back.Size.X * _scale <= Size.X;
    private Rect2 RadarRect() => new(_layout.X - Gutter - 208, Sensors, 208, 170);
    private Rect2 FlightRect() => new(Gutter, Bottom - 295, 208, 295);
    private Rect2 WarningRect() => new(Gutter, Sensors, 208, 164);

    private void Panel(Rect2 area, string title, string suffix = "")
    {
        DrawStyleBox(_surface, area);
        Caption(area.Position + new Vector2(9, 20), title, 13, Interface.Text);
        if (suffix.Length > 0) Right(area.Position + new Vector2(area.Size.X - 9, 20), suffix, 11, Interface.Accent);
    }

    private void Caption(Vector2 at, string text, int size = 14, Color? color = null) =>
        DrawString(_font, at, text, HorizontalAlignment.Left, -1, size, color ?? Interface.Text);
    private void Right(Vector2 end, string text, int size = 14, Color? color = null) =>
        Caption(end - new Vector2(_font.GetStringSize(text, fontSize: size).X, 0), text, size, color);
    private void Center(Vector2 middle, string text, int size = 14, Color? color = null) =>
        Caption(middle - new Vector2(_font.GetStringSize(text, fontSize: size).X / 2, 0), text, size, color);

    private void Numeric(Vector2 at, string text, int size, bool center = false, Color? color = null)
    {
        if (center) at.X -= _numbers.GetStringSize(text, fontSize: size).X / 2;
        DrawString(_numbers, at, text, HorizontalAlignment.Left, -1, size, color ?? new Color("d4f5e6"));
    }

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
        if (_weapon.Exists())
        {
            DrawWeaponCamera();
            if (!_weapon.Field("explosion").Exists()) DrawArc(_layout / 2, 13, 0, Mathf.Tau, 32, Interface.Amber, 1, true);
        }
        else DrawLoadout();
    }

    private void DrawHeading()
    {
        var flight = _subject.Field("flight");
        float realHeading = Mathf.PosMod(Mathf.RadToDeg(flight.Num("heading")), 360);
        int heading = Mathf.RoundToInt(realHeading) % 360;
        float center = _layout.X / 2;
        int first = (int)Math.Ceiling((realHeading - 30) / 5) * 5;
        for (int mark = first; mark <= realHeading + 30; mark += 5)
        {
            float x = center + (mark - realHeading) * 4.9f;
            bool major = mark % 10 == 0;
            DrawLine(new Vector2(x, 24), new Vector2(x, major ? 31 : 28), new Color("a2c6b98d"));
            if (major) Numeric(new Vector2(x, 43), $"{(mark + 360) % 360:000}", 10, center: true);
        }
        DrawLine(new Vector2(center, 24), new Vector2(center, 32), Interface.Amber);
        DrawStyleBox(_surface, new Rect2(center - 45, 52, 90, 25));
        Center(new Vector2(center, 70), $"航向 {heading:000}°", 14, Interface.Accent);
        var living = _frame.Items("aircraft").Where(plane => !plane.Field("destroyedAt").Exists()).ToArray();
        int friend = living.Count(plane => plane.Id("team") == 0), enemy = living.Length - friend;
        bool versus = _sim.Mission.Text("mode") == "pvp";
        if (_sim.Mission.Text("id") != "free")
        {
            DrawStyleBox(_surface, new Rect2(center - 74, 81, 148, 24));
            Center(new Vector2(center - 37, 97), $"{(versus ? "英国侧" : "友方编队")} {friend}", 11, new Color("b2f5ff"));
            Center(new Vector2(center + 37, 97), $"{(versus ? "法国侧" : "剩余敌机")} {enemy}", 11, new Color("ffd1b8"));
        }
        int left = (int)Math.Max(0, Math.Ceiling(_sim.Mission.Num("timeLimit") - _frame.Num("time")));
        string labelMission = _sim.Mission.Text("name");
        if (_sim.Mission.Field("timeLimit").Exists()) labelMission += $" · {left / 60}:{left % 60:00}";
        Center(new Vector2(center, 122), labelMission, 12);
        var targets = _frame.Items("groundTargets").Where(site => site.On("objective")).ToArray();
        if (targets.Length > 0)
        {
            var danger = _frame.Items("groundTargets").FirstOrDefault(site => site.Id("aimedAt") == _subject.Id());
            string hint = danger.Text("defense") switch { "cannon" => "高炮警戒", "missile" => "地面雷达锁定", _ => "H 切换对地模式" };
            Center(new Vector2(center, 143), $"地面目标 {targets.Count(site => site.Num("health") > 0)}/{targets.Length} · {hint}", 12,
                danger.Exists() ? Interface.Threat : Interface.Amber);
        }
        else if (_sim.Mission.Field("factory").Exists())
        {
            var factory = _sim.Mission.Field("factory");
            var bombers = living.Where(plane => plane.Text("role") == "bomber").ToArray();
            var bomb = _frame.Field("strike");
            string alert = _frame.Text("resultReason") == "factory-hit" ? "工厂被炸毁" : bomb.Exists() ?
                $"炸弹已投下 · {Math.Max(1, Math.Ceiling(bomb.Num("impactAt") - _time))} 秒" : bombers.Length == 0 ? "工厂安全" :
                $"距工厂最近 {bombers.Min(air => air.Field("flight").Point().DistanceTo(factory.Point())) / _sim.Display.Num("worldUnitsPerKilometer"):0.0} km";
            Center(new Vector2(center, 143), $"{factory.Text("name")} · B-52 {bombers.Length}/{_sim.Mission.Field("raid").Id("bombers")} · {alert}", 12, Interface.Amber);
        }
        var (message, color) = Feedback();
        if (message.Length > 0) Center(new Vector2(center, 164), message, 13, color);
    }

    private (string Text, Color Color) Feedback()
    {
        var flight = _subject.Field("flight");
        if (_spectating) return ($"观战 {_subject.Text("name", "友机")} · 左键切换 · U 跟弹", Interface.Amber);
        if (_pilot.Field("destroyedAt").Exists())
        {
            string crash = flight.Text("crashReason") switch { "runway-overrun" => "冲出跑道 · 本机损毁", "fuel-exhausted" => "断油失速 · 本机坠毁",
                "engine-failure" => "发动机失效 · 本机坠毁", _ => "本机被击毁" };
            return (crash + (_time - _pilot.Num("destroyedAt") >= 2.95f ? " · 按任意键观战" : ""), Interface.Threat);
        }
        if (Warnings.Any(warning => warning.Level == 3))
        {
            bool surface = _frame.Items("defenseShots").Any(shot => shot.Text("kind") == "missile" &&
                shot.Id("target") == _subject.Id() && !shot.Field("lostAt").Exists());
            string warning = surface ? "地空导弹来袭" : "雷达弹告警";
            if (_subject.Field("chaffRack").Id("ammo", 0) > 0) warning += " · C 干扰箔";
            return (warning, Interface.Threat);
        }
        if (_frame.Items("missiles").Any(missile => missile.Id("target") == _subject.Id() && !missile.Field("lostAt").Exists() &&
            _sim.Display.Field("missiles").Field(missile.Text("type")).Text("guidance") == "ir"))
            return (_subject.Field("flareRack").Id("ammo", 0) > 0 ? "红外弹来袭 · X 热诱弹" : "红外弹来袭", Interface.Threat);
        var damage = _subject.Field("damageReport");
        if (damage.Exists() && _time - damage.Num("time") < 1.4f)
            return ($"{damage.Text("part")}受损", Interface.Threat);
        if (!_groundMode)
        {
            var outcome = _subject.Field("missileOutcome");
            if (outcome.Exists() && _time - outcome.Num("time") < 1.5f) return (outcome.Text("text"), Interface.Amber);
            var (seeker, ready) = Seeker();
            if (ready || seeker is "锁定中" or "T 锁定目标" or "机头指向目标" or "目标距离过远") return (seeker, Interface.Amber);
        }
        var airport = _sim.Display.Items("airfields").First(site => site.Id("team") == _subject.Id("team"));
        Vector2 offset = airport.Point() - flight.Point();
        float km = offset.Length() / _sim.Display.Num("worldUnitsPerKilometer");
        if (flight.Text("phase") == "airborne" && km < 4)
        {
            float bearing = Mathf.PosMod(Mathf.RadToDeg(MathF.Atan2(offset.X, -offset.Y)), 360);
            return ($"{airport.Text("name")} {km:0.0} km / {bearing:000}° · S / B 预减速", new Color("ffcbae"));
        }
        return ("", Interface.Text);
    }

    private (string Text, bool Ready) Seeker()
    {
        string weapon = _subject.Text("weapon");
        string rackName = weapon switch { "arh" => "activeRack", "sarh" => "radarRack", _ => "rack" };
        var rack = _subject.Field(rackName);
        if (!rack.Field("type").Exists() || rack.Id("ammo", 0) == 0) return ("待机", false);
        var profile = _sim.Display.Field("missiles").Field(rack.Text("type"));
        var radar = _subject.Field("radar");
        if (weapon == "ir")
        {
            if (!rack.On("armed")) return ("待机", false);
            if (rack.Num("lock") >= profile.Num("lockSeconds") && rack.Field("target").Exists()) return ("空格发射", true);
            return (rack.Field("target").Exists() ? "锁定中" : "机头指向目标", false);
        }
        int track = radar.Id("target", weapon == "arh" ? radar.Id("twsTarget") : -1);
        if (track >= 0)
        {
            var target = _frame.Items("aircraft").FirstOrDefault(air => air.Id() == track);
            float range = target.Field("flight").Point().DistanceTo(_subject.Field("flight").Point()) / _sim.Display.Num("worldUnitsPerKilometer");
            if (range > profile.Num("launchRangeKm")) return ("目标距离过远", false);
            return (weapon == "arh" && !radar.Field("target").Exists() ? "空格发射 AIM-54C · Y 切换目标" : "空格发射", true);
        }
        if (radar.Field("pending").Exists()) return ("锁定中", false);
        return (radar.Field("selected").Exists() ? "T 锁定目标" : "待机", false);
    }

    private void DrawFlight()
    {
        var area = FlightRect();
        var model = _sim.Display.Items("aircraft").ElementAt(_subject.Field("flight").Id("airframe", 0));
        Panel(area, "飞机状态");
        Vector2 a = area.Position;
        var flight = _subject.Field("flight");
        var damage = flight.Field("damage");
        var dial = a + new Vector2(85, 101);
        float speed = flight.Num("speed"), max = model.Num("topSpeedKph", 2000);
        float arc = 1.50f * Mathf.Pi;
        float begin = .75f * Mathf.Pi;
        DrawArc(dial, 61, begin, begin + arc, 54, new Color("75c4b1"), 1.65f, true);
        for (int i = 0; i <= 12; i++)
        {
            var direction = Vector2.FromAngle(begin + arc * i / 12);
            DrawLine(dial + direction * (i % 3 == 0 ? 50 : 55), dial + direction * 61, Interface.Muted, 1, true);
            if (i % 3 == 0)
                Numeric(dial + direction * 41 + new Vector2(0, 3), $"{max * i / 12:0}", 9, center: true, color: Interface.Muted);
        }
        var needle = Vector2.FromAngle(begin + arc * Mathf.Clamp(speed / max, 0, 1));
        DrawLine(dial + needle * 48, dial + needle * 63, Interface.Amber, 2, true);
        Numeric(dial + new Vector2(0, 8), $"{speed:0}", 28, center: true);
        Center(dial + new Vector2(0, 25), "km/h", 10, Interface.Muted);
        float throttle = flight.Num("throttle");
        Vector2 rod = a + new Vector2(182, 54);
        Center(rod - new Vector2(0, 7), "油门", 12);
        DrawRect(new Rect2(rod - new Vector2(2, 0), new Vector2(4, 97)), Line, false, 1);
        for (int i = 0; i <= 4; i++) DrawLine(rod + new Vector2(-9, 24.25f * i), rod + new Vector2(9, 24.25f * i), Line);
        Color throttleColor = flight.On("afterburner") ? Interface.Amber : Interface.Accent;
        DrawRect(new Rect2(rod + new Vector2(-8, 95 - 95 * throttle), new Vector2(16, 6)), throttleColor, false, 1);
        Center(rod + new Vector2(0, 112), flight.On("afterburner") ? "加力" : $"{throttle:P0}", 11, throttleColor);
        if (!flight.On("afterburner") && throttle >= 1 && !_spectating && flight.Text("phase") == "airborne")
            Center(rod + new Vector2(0, 125), "再按 W", 10, Interface.Amber);
        DrawLine(a + new Vector2(10, 179), a + new Vector2(198, 179), Line);
        bool strain = flight.Num("pilotStrain") > _sim.Display.Num("pilotStrainThreshold");
        Caption(a + new Vector2(11, 197), strain ? "过载疲劳" : "过载", 10, strain ? Interface.Threat : Interface.Muted);
        Numeric(a + new Vector2(11, 212), $"{flight.Num("loadFactor", 1):0.0} G", 12, color: strain ? Interface.Threat : Interface.Accent);
        Caption(a + new Vector2(107, 197), "马赫", 10, Interface.Muted);
        Numeric(a + new Vector2(107, 212), $"{speed / _sim.Display.Num("machOneKph"):0.00}", 12);
        float fuel = flight.Num("fuel", 1);
        int endurance = (int)flight.Num("fuelSeconds");
        Caption(a + new Vector2(11, 232), "燃油", 11, Interface.Muted);
        Right(a + new Vector2(197, 232), $"{fuel:P0}  {endurance / 60}:{endurance % 60:00}", 11, fuel <= .25f ? Interface.Amber : Interface.Accent);
        DrawRect(new Rect2(a + new Vector2(11, 239), new Vector2(186, 4)), Grid);
        DrawRect(new Rect2(a + new Vector2(11, 239), new Vector2(186 * fuel, 4)), fuel <= .25f ? Interface.Threat : Interface.Accent);
        DrawLine(a + new Vector2(10, 249), a + new Vector2(198, 249), Line);
        Caption(a + new Vector2(11, 266), "热诱弹  X", 10, Interface.Muted);
        Caption(a + new Vector2(107, 266), "干扰箔  C", 10, Interface.Muted);
        Numeric(a + new Vector2(11, 282), $"{Math.Max(0, _subject.Field("flareRack").Id("ammo"))}", 13);
        Numeric(a + new Vector2(107, 282), $"{Math.Max(0, _subject.Field("chaffRack").Id("ammo"))}", 13);
        Caption(a + new Vector2(30, 282), "枚", 11, Interface.Text);
        Caption(a + new Vector2(126, 282), "组", 11, Interface.Text);
        string state = flight.Text("phase") switch { "approach" => "自动进近", "landing" or "rollout" => "着陆滑行",
            "service" => "补给与维修", "ready" => "补给完成 · W 起飞", "takeoff" or "climb" => "起飞爬升",
            _ => flight.On("airbrake") ? "减速板已开启" : "" };
        if (state.Length > 0) Right(a + new Vector2(198, 20), state, 11, Interface.Amber);
        else if (Math.Min(Math.Min(damage.Num("power", 1), damage.Num("control", 1)), damage.Num("structure", 1)) < .99f)
            Right(a + new Vector2(198, 20), $"动 {damage.Num("power", 1):P0}  控 {damage.Num("control", 1):P0}  构 {damage.Num("structure", 1):P0}", 10, Interface.Threat);
        else if (flight.Num("wingSweep") > 0) Right(a + new Vector2(198, 20), $"翼后掠 {flight.Num("wingSweep"):0}°", 11, Interface.Muted);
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
            if (_sim.Display.Field("missiles").Field(missile.Text("type")).Text("guidance") == "ir") continue;
            var source = _frame.Items("aircraft").FirstOrDefault(plane => plane.Id() == missile.Id("source"));
            var radar = source.Field("radar");
            bool tracked = !missile.On("tws") && source.Exists() && !source.Field("destroyedAt").Exists() &&
                radar.Id("target") == id && radar.Id("trackId") == missile.Id("trackId");
            if (missile.On("activeRadar") || tracked) Add(missile.Point(), 3);
        }
    }

    private void DrawRwr()
    {
        int severity = Warnings.Count == 0 ? 0 : Warnings.Max(item => item.Level);
        Rect2 panel = WarningRect();
        Panel(panel, "RWR");
        Right(panel.Position + new Vector2(panel.Size.X - 9, 20), severity switch { 3 => "雷达弹告警", 2 => "被锁定", 1 => "被搜索", _ => "静默" },
            11, severity >= 2 ? Interface.Threat : Interface.Accent);
        float insetHeight = severity >= 3 ? 109 : 126;
        DrawRect(new Rect2(panel.Position + new Vector2(8, 29), new Vector2(panel.Size.X - 16, insetHeight)), Screen);
        Vector2 origin = panel.Position + new Vector2(panel.Size.X / 2, 29 + insetHeight / 2);
        float radius = insetHeight * .42f;
        foreach (float ring in new[] { radius * .56f, radius }) DrawArc(origin, ring, 0, Mathf.Tau, 48, Line, 1, true);
        for (int i = 0; i < 8; i++)
        {
            Vector2 axis = Vector2.FromAngle(i * Mathf.Pi / 4);
            DrawLine(origin + axis * radius, origin + axis * (radius + 4), Line, 1, true);
        }
        DrawRect(new Rect2(origin - Vector2.One, Vector2.One * 2), Interface.Accent);
        Vector2 north = origin - new Vector2(0, radius);
        DrawColoredPolygon([north + new Vector2(0, -5), north + new Vector2(4, 0), north + new Vector2(-4, 0)], Interface.Accent);
        foreach (var alert in Warnings)
        {
            Color color = alert.Level == 3 ? Interface.Threat : alert.Level == 2 ? Interface.Amber : Interface.Accent;
            float ring = alert.Level == 3 ? Mathf.Lerp(.14f, 1, Math.Min(alert.Range / _sim.Display.Num("rwrRangeKm", 22), 1)) : alert.Level == 2 ? .55f : .78f;
            Vector2 point = origin + DoverWorld.Direction(alert.Angle) * radius * ring;
            if (alert.Level == 3)
            {
                DrawDashedLine(origin, point, color, 1, 4);
                DrawPolyline([point - new Vector2(0, 5), point + new Vector2(5, 0), point + new Vector2(0, 5),
                    point - new Vector2(5, 0), point - new Vector2(0, 5)], color, 1.3f, true);
            }
            else if (alert.Level == 2)
            {
                DrawLine(origin, point, color, 1, true);
                DrawRect(new Rect2(point - Vector2.One * 3.5f, Vector2.One * 7), color, false, 1.25f);
            }
            else DrawArc(point, 3, 0, Mathf.Tau, 12, color, 1.2f, true);
        }
        if (severity >= 3) Right(panel.End - new Vector2(9, 8), $"最近 · {Warnings.Where(w => w.Level == 3).Min(w => w.Range):0.0} km", 11, Interface.Threat);
    }

    private void DrawRadar()
    {
        var radar = _subject.Field("radar");
        string displayMode = radar.Text("mode").ToUpperInvariant();
        string mode = radar.Field("target").Exists() ? "硬锁" : radar.Field("pending").Exists() ? "锁定中" :
            radar.Text("mode") == "tws" ? "边扫边跟" : "搜索";
        Rect2 panel = RadarRect();
        Panel(panel, "雷达", $"{displayMode} {mode}");
        var aircraft = _sim.Display.Items("aircraft").ElementAt(_subject.Field("flight").Id("airframe", 0));
        var model = aircraft.Field("radar");
        DrawRect(new Rect2(panel.Position + new Vector2(8, 29), panel.Size - new Vector2(16, 50)), Screen);
        var area = new Rect2(panel.Position + new Vector2(31, 38), panel.Size - new Vector2(52, 76));
        DrawRect(area, Grid, false, 1);
        float range = Math.Max(1, model.Num("displayKm", 30));
        float angle = Math.Max(.01f, model.Num("trackAngle", 1));
        int angleMax = (int)(Mathf.RadToDeg(angle) / 10) * 10;
        float MapX(float a) => area.Position.X + (.5f + a / angle * .5f) * area.Size.X;
        float MapY(float distance) => area.End.Y - distance / range * area.Size.Y;
        for (int i = 0; i <= 4; i++)
        {
            float x = MapX(Mathf.DegToRad(angleMax * (i - 2) / 2f));
            DrawLine(new Vector2(x, area.Position.Y), new Vector2(x, area.End.Y), Grid, 1);
            if (i % 2 == 0) Center(new Vector2(x, area.End.Y + 15), $"{angleMax * (i - 2) / 2}°", 10, Interface.Muted);
        }
        for (int i = 0; i <= 4; i++)
        {
            float y = MapY(range * i / 4);
            DrawLine(new Vector2(area.Position.X, y), new Vector2(area.End.X, y), Grid, 1);
            if (i % 2 == 0) Right(new Vector2(area.Position.X - 3, y + 4), $"{range * i / 4:0}", 10, Interface.Muted);
        }
        if (!radar.Field("target").Exists() && !radar.Field("pending").Exists())
        {
            float trace = MapX(Mathf.Clamp(radar.Num("sweep"), -angle, angle));
            DrawLine(new Vector2(trace, area.Position.Y), new Vector2(trace, area.End.Y), new Color("629e86"), 1, true);
        }
        var flight = _subject.Field("flight");
        Vector2 Local(Vector2 point) => (point - flight.Point()).Rotated(-flight.Num("heading"));
        float units = _sim.Display.Num("worldUnitsPerKilometer");
        float? selectedRange = null;
        foreach (var echo in radar.Items("echoes"))
        {
            int id = (int)echo[0].Num();
            var target = _frame.Items("aircraft").FirstOrDefault(plane => plane.Id() == id);
            if (target.Field("destroyedAt").Exists()) continue;
            bool track = radar.Id("target") == id;
            bool selected = track || radar.Id("selected") == id;
            var local = Local(track ? target.Field("flight").Point() : EchoPoint(echo[1], radar, _time, model));
            float a = MathF.Atan2(local.X, -local.Y);
            float distance = local.Length() / units;
            if (selected) selectedRange = distance;
            if (Math.Abs(a) > angle || distance > model.Num("rangeKm", range)) continue;
            var point = new Vector2(MapX(a), MapY(distance));
            bool friendly = target.Id("team") == _subject.Id("team");
            Color contact = new(friendly ? "8ed2d9" : "b9edc4");
            if (!track && !friendly && radar.Text("mode") == "tws")
                DrawPolyline([point - new Vector2(4, 0), point - new Vector2(0, 3), point + new Vector2(4, 0),
                    point + new Vector2(0, 3), point - new Vector2(4, 0)], contact, 1, true);
            else DrawRect(new Rect2(point - new Vector2(4, 1), new Vector2(8, 2)), contact);
            if (selected) DrawRect(new Rect2(point - new Vector2(7, 5), new Vector2(14, 10)), track ? contact : Interface.Amber, false, 1);
        }
        foreach (var cloud in _frame.Items("chaff"))
        {
            var local = Local(cloud.Point());
            float a = MathF.Atan2(local.X, -local.Y), distance = local.Length() / units;
            if (Math.Abs(a) > model.Num("scanAngle", 1) || distance > model.Num("rangeKm", range)) continue;
            foreach (int offset in new[] { -3, 0, 3 }) DrawRect(new Rect2(MapX(a) + offset, MapY(distance), 1.5f, 2), Interface.Muted);
        }
        string footer = selectedRange is float km ? $"目标 · {km:0.0} km" : $"{aircraft.Text("radarName", "—")} · km";
        Right(panel.End - new Vector2(9, 8), footer, 10, Interface.Muted);
    }

    internal static Vector2 EchoPoint(JsonElement point, JsonElement radar, float time, JsonElement profile)
    {
        if (radar.Text("mode") != "tws" || !point.Field("vx").Exists()) return point.Point();
        float offset = Mathf.Clamp(time - point.Num("time"), 0, profile.Num("scanSeconds"));
        return point.Point() + new Vector2(point.Num("vx"), point.Num("vz")) * offset;
    }

    private void DrawMap()
    {
        Rect2 panel = MapRect();
        Panel(panel, _groundMode ? "对地 · 前方 10 km" : _sim.Display.Field("map").Text("name"), _groundMode ? "↑ 机头" : "↑ N");
        if (_groundMode)
        {
            float y = panel.Position.Y + 180;
            string current = _subject.Field("ground").Text("selected");
            foreach (var (site, local) in _map.GroundContacts().Take(4))
            {
                bool selected = site.Text("id") == current;
                if (selected) DrawRect(new Rect2(panel.Position.X + 8, y - 14, panel.Size.X - 16, 18), new Color("244b47b5"));
                Caption(new Vector2(panel.Position.X + 12, y), site.Text("name"), 12, selected ? Interface.Amber : Interface.Text);
                Right(new Vector2(panel.End.X - 12, y), $"{local.Length():0.0} km", 12, Interface.Muted);
                y += 19;
            }
            if (y == panel.Position.Y + 180) Center(new Vector2(panel.GetCenter().X, y), "前方暂无地面目标", 12, Interface.Muted);
        }
        DrawLine(panel.End - new Vector2(panel.Size.X, 24), panel.End - new Vector2(0, 24), Line);
        Caption(panel.Position + new Vector2(8, panel.Size.Y - 8), _groundMode ? "2 km / 格" : "10 km / 格", 11, Interface.Muted);
        Right(panel.End - new Vector2(8, 8), "© OpenStreetMap", 11, Interface.Muted);
    }

    private Rect2 LowerPanel(float width, float height) => new((_layout.X - width) / 2 - 21, Bottom - height, width, height);

    private void DrawLoadout()
    {
        Rect2 panel = LowerPanel(Math.Min(414, _layout.X - 550), _groundMode ? 155 : 108);
        var ground = _subject.Field("ground");
        string weapon = _subject.Text("weapon");
        string guidance = weapon switch { "arh" => "主动雷达", "sarh" => "半主动雷达", _ => "红外" };
        var seeker = Seeker();
        Panel(panel, "挂载", _groundMode ? "对地 · Q 切弹 · H 切换" : $"{guidance} · {seeker.Text}");
        var weapons = _groundMode ? ground.Items("racks").ToArray() : new[] { _subject.Field("rack"), _subject.Field("radarRack"), _subject.Field("activeRack") }
            .Where(value => value.Field("type").Exists()).ToArray();
        float width = (panel.Size.X - 20) / (weapons.Length + (_groundMode ? 0 : 1));
        int i = 0;
        foreach (var rack in weapons)
        {
            string selected = _groundMode ? ground.Text("type") : _subject.Text("weapon") switch
                { "sarh" => _subject.Field("radarRack").Text("type"), "arh" => _subject.Field("activeRack").Text("type"), _ => _subject.Field("rack").Text("type") };
            var card = new Rect2(panel.Position + new Vector2(10 + i * width, 31), new Vector2(width - 6, 66));
            bool highlighted = selected == rack.Text("type");
            DrawRect(card, highlighted ? new Color("214843") : new Color("132f34"));
            DrawRect(card, highlighted ? Interface.Accent : Grid, false, 1);
            Numeric(card.Position + new Vector2(7, 19), rack.Text("type"), 13);
            string type = rack.Text("type");
            string description = _groundMode ? type switch { "ARM-S" => "反辐射", "GB-P" => "制导炸弹", _ => "空地" }
                : _sim.Display.Field("missiles").Field(type).Text("guidance") switch { "arh" => "主动雷达", "sarh" => "半主动雷达", _ => "红外" };
            Caption(card.Position + new Vector2(7, 37), description, 10, Interface.Muted);
            Numeric(card.End - new Vector2(27, 8), $"{rack.Id("ammo", 0):00}", 13);
            var art = _sim.StoreOutline(rack.Text("type"));
            for (int n = 0; n < rack.Id("capacity", 0); n++)
            {
                Vector2 origin = card.Position + new Vector2(10 + n * 6, 53);
                Color color = n < rack.Id("ammo") ? Interface.Accent : Line;
                foreach (Vector2[] fin in art.Fins) DrawColoredPolygon(Project(fin), color);
                DrawColoredPolygon(Project(art.Body), color);
                DrawPolyline(Project(art.Body.Append(art.Body[0]).ToArray()), color, .6f, true);
                Vector2[] Project(Vector2[] points) => points.Select(point => origin + point * 2.3f).ToArray();
            }
            i++;
        }
        var final = new Rect2(panel.Position + new Vector2(10 + i * width, 31), new Vector2(width - 6, 66));
        if (!_groundMode)
        {
            DrawRect(final, new Color("132f34"));
            DrawRect(final, Grid, false, 1);
            Caption(final.Position + new Vector2(7, 19), "航炮", 13);
            Caption(final.Position + new Vector2(7, 37), "按住 F", 10, Interface.Muted);
            int ammo = Math.Max(_subject.Id("cannonAmmo"), 0);
            float capacity = _sim.Display.Items("aircraft").ElementAt(_subject.Field("flight").Id("airframe", 0)).Field("cannon").Num("capacity", 1);
            DrawRect(new Rect2(final.Position + new Vector2(7, 51), new Vector2((final.Size.X - 49) * ammo / capacity, 2)), Interface.Accent);
            Numeric(final.End - new Vector2(32, 8), ammo.ToString(), 13);
            return;
        }
        var target = _frame.Items("groundTargets").FirstOrDefault(site => site.Text("id") == ground.Text("selected"));
        string targetName = target.Text("name", "无可用地面目标");
        string message = ground.Text("blocked");
        if (target.Exists())
        {
            Vector2 delta = target.Point() - _subject.Field("flight").Point();
            float bearing = Mathf.PosMod(Mathf.RadToDeg(MathF.Atan2(delta.X, -delta.Y)), 360);
            float distance = delta.Length() / _sim.Display.Num("worldUnitsPerKilometer");
            float max = _sim.Display.Field("groundWeapons").Field(ground.Text("type")).Num("launchRangeKm");
            targetName += $" · {bearing:000}° · {distance:0.0}/{max:0} km · {(ground.Text("selected") == ground.Text("designated") ? "已指定" : "T 指定")}";
        }
        if (message.Length == 0) message = ground.Text("type") == "GB-P" ? "可投放 · 空格" : "可发射 · 空格";
        else if (message == "T 指定目标") message = "等待指定";
        if (ground.Field("feedback").Exists() && _time - ground.Field("feedback").Num("time") < 2)
            message = ground.Field("feedback").Text("text");
        Center(new Vector2(panel.GetCenter().X, panel.End.Y - 36), $"{targetName} · Y 换目标", 12, Interface.Muted);
        Center(new Vector2(panel.GetCenter().X, panel.End.Y - 15), message, 13, Interface.Amber);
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
                string name = plane.Text("name", "AI " + (plane.Id("slot") + 1));
                if (plane.Id() == _sim.PlayerId) name += "（你）";
                DrawString(_font, a, name, HorizontalAlignment.Left, width * .23f, 14, Interface.Text);
                Caption(a + new Vector2(width * .25f, 0), _sim.Display.Items("aircraft").ElementAt(plane.Field("flight").Id("airframe", 0)).Text("name"), 14, Interface.Muted);
                Right(new Vector2(area.End.X - 17, a.Y), $"{stats.Id("kills"),3}         {stats.Id("assists"),3}         {stats.Id("losses"),3}         {stats.Id("points"),4}", 13);
                a.Y += 25;
            }
            a.Y += 13;
        }
    }
}
