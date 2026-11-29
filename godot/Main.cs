using System.Text.Json;
using Godot;

namespace TerrorOfSky;

public partial class Main : Control
{
    private static readonly Dictionary<Key, string> Actions = new()
    {
        [Key.W] = "KeyW", [Key.S] = "KeyS", [Key.A] = "KeyA", [Key.D] = "KeyD", [Key.B] = "KeyB",
        [Key.F] = "KeyF", [Key.T] = "KeyT", [Key.G] = "KeyG", [Key.Y] = "KeyY", [Key.Q] = "KeyQ",
        [Key.H] = "KeyH", [Key.X] = "KeyX", [Key.C] = "KeyC", [Key.Space] = "Space",
    };
    private readonly HashSet<Key> _held = [];
    private readonly HashSet<string> _commands = [];
    private Simulation _sim = null!;
    private FlightMenu _menu = null!;
    private DoverWorld? _world;
    private FlightHud? _hud;
    private FlightAudio? _audio;
    private Control? _game;
    private PanelContainer? _pausePanel;
    private FlightSettings? _settings;
    private JsonElement _frame;
    private JsonElement _followed;
    private Vector2 _lookOffset;
    private int _spectator = -1;
    private bool _dirty;
    private bool _look;
    private bool _paused;
    private bool _wreckAcknowledged;
    private bool _resultShown;
    private float _resultTime;

    public override void _Ready()
    {
        Theme = Interface.Theme();
        try
        {
            _sim = new Simulation();
            _menu = new FlightMenu(_sim, StartFlight);
            AddChild(_menu);
            _menu.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            if (OS.GetCmdlineUserArgs().Contains("--smoke-test"))
                Callable.From(RunSmokeTest).CallDeferred();
            if (OS.GetCmdlineUserArgs().Contains("--preview-flight"))
                Callable.From(() =>
                {
                    StartFlight(FlightSettings.Default("dover-ground-strike"));
                    _commands.Add("KeyH");
                }).CallDeferred();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            AddChild(new Label { Text = "启动失败\n" + error.Message });
            if (OS.GetCmdlineUserArgs().Contains("--smoke-test")) GetTree().Quit(1);
        }
    }

    public override void _ExitTree()
    {
        _sim?.Dispose();
        DoverWorld.ReleaseTextures();
    }

    private void StartFlight(FlightSettings settings)
    {
        if (_game is not null) LeaveFlight();
        _settings = settings;
        _sim.Start(settings.Mission, settings.Airframe, settings.Team, settings.Loadout, settings.Flares, settings.Chaff, settings.Callsign);
        _frame = _sim.Frame();
        _followed = default;
        _spectator = -1;
        _resultTime = 0;
        _lookOffset = Vector2.Zero;
        _wreckAcknowledged = _resultShown = _paused = _look = false;
        ClearInput();
        _menu.Hide();

        _game = new Control { Name = "Battle", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_game);
        _game.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _world = new DoverWorld(_sim);
        _game.AddChild(_world);
        _world.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _hud = new FlightHud(_sim, LeaveFlight, operation => _sim.Lesson(operation),
            enabled => _audio?.SetEnabled(enabled), volume => _audio?.SetVolume(volume));
        _game.AddChild(_hud);
        _hud.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _audio = new FlightAudio();
        _game.AddChild(_audio);
    }

    private void LeaveFlight()
    {
        _audio?.StopAll();
        _game?.QueueFree();
        _game = null;
        _world = null;
        _hud = null;
        _audio = null;
        _pausePanel = null;
        ClearInput();
        _look = false;
        _menu.Show();
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut)
        {
            ClearInput();
            _look = false;
        }
    }

    private void ClearInput()
    {
        _held.Clear();
        _commands.Clear();
    }

    public override void _Input(InputEvent input)
    {
        if (_game is null) return;
        if (input is InputEventKey key)
        {
            Key code = key.PhysicalKeycode == Key.None ? key.Keycode : key.PhysicalKeycode;
            if (!key.Pressed)
            {
                _held.Remove(code);
                return;
            }
            if (key.Echo) return;
            if (code == Key.Escape)
            {
                TogglePause();
                GetViewport().SetInputAsHandled();
                return;
            }
            if (_paused || _resultShown) return;
            var player = Player();
            if (!_wreckAcknowledged && player.Field("destroyedAt").Exists())
            {
                if (DisplayTime() - player.Num("destroyedAt") >= 2.95f)
                {
                    _wreckAcknowledged = true;
                    NextSpectator();
                }
                GetViewport().SetInputAsHandled();
                return;
            }
            if (code is Key.U or Key.Tab || Actions.ContainsKey(code))
            {
                _held.Add(code);
                if (Actions.TryGetValue(code, out string? action)) _commands.Add(action);
                if (code == Key.U) _sim.Lesson("follow");
                GetViewport().SetInputAsHandled();
            }
            else if (code is Key.Enter or Key.KpEnter)
            {
                _sim.Lesson("continue");
                GetViewport().SetInputAsHandled();
            }
        }
        if (input is InputEventMouseButton mouse && mouse.ButtonIndex == MouseButton.Right)
        {
            _look = mouse.Pressed && !_paused && !_resultShown;
        }
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_game is null || _paused || !_wreckAcknowledged) return;
        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) NextSpectator();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_game is null || _paused || _frame.Field("result").Exists()) return;
        int throttle = Axis(Key.W, Key.S);
        int turn = Axis(Key.D, Key.A);
        _sim.Tick(throttle, turn, _held.Contains(Key.F), string.Join(',', _commands));
        _commands.Clear();
        _dirty = true;
    }

    private int Axis(Key plus, Key minus) => (_held.Contains(plus) ? 1 : 0) - (_held.Contains(minus) ? 1 : 0);
    private JsonElement Player() => _frame.Items("aircraft").First(plane => plane.Id() == _sim.PlayerId);
    private float DisplayTime() => _frame.Num("time") + _resultTime;

    private void NextSpectator()
    {
        int team = Player().Id("team");
        int[] alive = _frame.Items("aircraft").Where(plane => plane.Id("team") == team && !plane.Field("destroyedAt").Exists())
            .Select(plane => plane.Id()).ToArray();
        _spectator = alive.Length == 0 ? -1 : alive[(Array.IndexOf(alive, _spectator) + 1) % alive.Length];
        _followed = default;
    }

    public override void _Process(double delta)
    {
        if (_game is null || _world is null || _hud is null || _paused) return;
        if (_dirty)
        {
            _frame = _sim.Frame();
            _dirty = false;
        }
        if (_frame.Field("result").Exists()) _resultTime += (float)delta;
        var player = Player();
        var subject = _frame.Items("aircraft").FirstOrDefault(plane => plane.Id() == _spectator && !plane.Field("destroyedAt").Exists());
        if (!subject.Exists()) subject = player;

        float time = DisplayTime();
        UpdateTracking(subject, time);
        bool impact = _followed.Field("explosion").Exists();
        Vector2 focus = _followed.Exists() ? impact ? _followed.Field("explosion").Point()
            : DoverWorld.ProjectilePoint(_followed, _sim.Display, time) : DoverWorld.PlanePoint(subject, time);
        if (_frame.Text("resultReason") == "factory-hit") focus = _sim.Mission.Field("factory").Point();
        bool looks = _look && !_followed.Exists() && !subject.Field("destroyedAt").Exists();
        Vector2 offsets = looks ? (GetLocalMousePosition() / Size - new Vector2(.5f, .5f)).Clamp(-Vector2.One / 2, Vector2.One / 2)
            : Vector2.Zero;
        if (looks && offsets.Length() > .12f) _sim.Lesson("look");
        _lookOffset = looks ? offsets : _lookOffset.Lerp(Vector2.Zero, 1 - Mathf.Exp(-(float)delta * 14));
        _world.ShowFrame(_frame, subject, focus, looks || !_followed.Exists() ? _lookOffset : Vector2.Zero, time, (float)delta);
        _hud.ShowFrame(_frame, player, subject, _followed, time, _held.Contains(Key.Tab), _wreckAcknowledged);
        _audio?.ShowFrame(_frame, subject, _hud.Warnings, time);

        if (_resultTime > 3.1f && !_followed.Exists() && !_resultShown)
        {
            _resultShown = true;
            ShowOverlay(_frame.Text("result") switch { "won" => "任务完成", "lost" => "任务失败", "draw" => "平局",
                "uk" => "英国阵营胜利", "fr" => "法国阵营胜利", _ => "任务结束" }, "再次出击", () => StartFlight(_settings!));
        }
    }

    private void UpdateTracking(JsonElement plane, float time)
    {
        if (_followed.Exists() && !_followed.Field("explosion").Exists())
        {
            int id = _followed.Id();
            var ended = _frame.Items("endedMissiles").FirstOrDefault(weapon => weapon.Id() == id);
            if (ended.Exists()) _followed = ended;
        }
        if (_followed.Id("source") == plane.Id() && _followed.Field("explosion").Exists() && time - _followed.Num("endedAt") < 1)
            return;
        _followed = default;
        if (!_held.Contains(Key.U) || plane.Field("destroyedAt").Exists() || _frame.Field("result").Exists()) return;
        _followed = _frame.Items("missiles").Concat(_frame.Items("groundOrdnance"))
            .Where(weapon => weapon.Id("source") == plane.Id()).OrderByDescending(weapon => weapon.Id()).FirstOrDefault();
        if (_followed.Exists()) _sim.Lesson("follow");
    }

    private void TogglePause()
    {
        if (_resultShown) return;
        _paused = !_paused;
        ClearInput();
        _look = false;
        _audio?.SetPaused(_paused);
        if (_paused) ShowOverlay("任务暂停", "继续飞行", TogglePause);
        else if (_pausePanel is not null)
        {
            _pausePanel.QueueFree();
            _pausePanel = null;
        }
    }

    private void ShowOverlay(string title, string action, Action resume)
    {
        _pausePanel?.QueueFree();
        _pausePanel = Interface.Panel();
        _pausePanel.ZIndex = 5;
        var contents = new VBoxContainer();
        contents.AddThemeConstantOverride("separation", 12);
        contents.AddChild(Interface.Label(title, 28));
        contents.AddChild(Interface.Button(action, resume));
        contents.AddChild(Interface.Button("返回任务菜单", LeaveFlight));
        _pausePanel.AddChild(contents);
        _game!.AddChild(_pausePanel);
        _pausePanel.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
        _pausePanel.Position -= new Vector2(124, 77);
        _pausePanel.Size = new Vector2(248, 154);
    }

    private async void RunSmokeTest()
    {
        try
        {
            foreach (var mission in _sim.Catalog.Items("missions"))
            {
                string id = mission.Text("id");
                var settings = FlightSettings.Default(id);
                _sim.Start(id, settings.Airframe, settings.Team, settings.Loadout, settings.Flares, settings.Chaff);
                var first = _sim.Frame();
                Check(first.Items("aircraft").Any(), id + " aircraft");
                if (id == "tutorial") Check(first.Field("tutorial").Text("id") == "throttle-up", "tutorial starts waiting");
                if (id == "free") Check(first.Items("aircraft").Count() == 1, "free flight is solo");
                for (int i = 0; i < 72; i++) _sim.Tick(1, 0, false, i == 0 ? (id == "dover-ground-strike" ? "KeyH" : "KeyW") : "");
                var frame = _sim.Frame();
                Check(frame.Num("time") > 0, id + " simulation advances");
                if (id == "dover-ground-strike") Check(frame.Items("aircraft").First().Field("ground").On("active"), "ground mode toggles");
            }
            PressMenuButton("海峡对地打击");
            PressMenuButton("任务准备");
            PressMenuButton("开始任务");
            Check(_sim.Mission.Text("id") == "dover-ground-strike", "menu starts the selected mission");
            for (int i = 0; i < 6; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(_world!.HasRendered, "native world rendered");
            Check(_hud!.ToolbarFits, "battle toolbar stays inside the viewport");
            var fixture = _sim.RunTestFixtures();
            var live = _frame;
            _frame = fixture.Field("launched");
            _Input(new InputEventKey { PhysicalKeycode = Key.U, Pressed = true });
            UpdateTracking(Player(), DisplayTime());
            Check(_followed.Text("type") == "AGM-T", "native U follows ground ordnance");
            _frame = fixture.Field("impact");
            _Input(new InputEventKey { PhysicalKeycode = Key.U, Pressed = false });
            UpdateTracking(Player(), DisplayTime() + .5f);
            Check(_followed.Field("explosion").Exists(), "camera holds impact after U is released");
            UpdateTracking(Player(), DisplayTime() + 1.1f);
            Check(!_followed.Exists(), "camera returns to aircraft");
            _frame = live;
            _Input(new InputEventKey { PhysicalKeycode = Key.Escape, Pressed = true });
            Check(_paused && _pausePanel is not null, "pause overlay opens");
            _Input(new InputEventKey { PhysicalKeycode = Key.Escape, Pressed = true });
            Check(!_paused && _pausePanel is null, "pause overlay closes");
            LeaveFlight();
            Check(_menu.Visible && _game is null, "mission returns to native menu");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print("Godot offline smoke test passed");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static void Check(bool passes, string feature)
    {
        if (!passes) throw new InvalidOperationException("Smoke test failed: " + feature);
    }

    private void PressMenuButton(string text)
    {
        var button = _menu.FindChildren("*", "Button", recursive: true, owned: false).OfType<Button>()
            .First(node => node.Text == text);
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }
}
