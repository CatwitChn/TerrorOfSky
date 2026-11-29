using System.Text.Json;
using Godot;

namespace TerrorOfSky;

internal static class Interface
{
    public static readonly Color Text = new("dfefeb");
    public static readonly Color Muted = new("a5c1b9");
    public static readonly Color Accent = new("9be2cd");
    public static readonly Color Amber = new("f4cd8b");
    public static readonly Color Threat = new("ff9874");

    public static StyleBoxFlat Surface(string bg = "0c222b", string border = "36555b", int padding = 12) => new()
    {
        BgColor = new Color(bg), BorderColor = new Color(border),
        BorderWidthBottom = 1, BorderWidthTop = 1, BorderWidthLeft = 1, BorderWidthRight = 1,
        CornerRadiusBottomLeft = 5, CornerRadiusBottomRight = 5, CornerRadiusTopLeft = 5, CornerRadiusTopRight = 5,
        ContentMarginLeft = padding, ContentMarginRight = padding, ContentMarginTop = padding, ContentMarginBottom = padding,
    };

    public static Theme Theme()
    {
        var theme = new Theme
        {
            DefaultFont = new SystemFont { FontNames = ["Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans CJK SC", "DejaVu Sans"] },
            DefaultFontSize = 16,
        };
        foreach (string type in new[] { "Button", "OptionButton" })
        {
            theme.SetStylebox("normal", type, Surface("16333b", "41676b", 8));
            theme.SetStylebox("hover", type, Surface("254a4e", "80b8ae", 8));
            theme.SetStylebox("pressed", type, Surface("295957", "9be2cd", 8));
            theme.SetStylebox("disabled", type, Surface("1c2c31", "36494c", 8));
            theme.SetColor("font_color", type, Text);
        }
        theme.SetColor("font_color", "Label", Text);
        theme.SetStylebox("panel", "PopupMenu", Surface("172e37", "78a59f", 8));
        return theme;
    }

    public static PanelContainer Panel(bool hud = false)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", hud ? Surface("0b2329e8", "4f797b", 10) : Surface());
        return panel;
    }

    public static Label Label(string text, int size, Color? color = null) => new()
    {
        Text = text, MouseFilter = Control.MouseFilterEnum.Ignore,
        LabelSettings = new LabelSettings { FontSize = size, FontColor = color ?? Text },
    };

    public static Button Button(string text, Action action)
    {
        var button = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
        button.Pressed += action;
        return button;
    }

    public static ImageTexture Webp(string resource)
    {
        using var image = new Image();
        if (image.LoadWebpFromBuffer(SourceAssets.Bytes(resource)) != Error.Ok) throw new InvalidDataException(resource);
        return ImageTexture.CreateFromImage(image);
    }
}

internal sealed record FlightSettings(string Mission, string Airframe, string Team, Dictionary<string, string> Loadout, int Flares, int Chaff)
{
    public static FlightSettings Default(string mission) => new(mission, "f15", "uk", [], -1, -1);
}

internal partial class FlightMenu : Control
{
    private readonly Simulation _sim;
    private readonly Action<FlightSettings> _start;
    private readonly JsonElement[] _missions;
    private readonly JsonProperty[] _planes;
    private readonly Dictionary<string, OptionButton> _stations = [];
    private VBoxContainer _weaponRows = null!;
    private OptionButton _aircraft = null!;
    private OptionButton _team = null!;
    private OptionButton _presets = null!;
    private SpinBox _flares = null!;
    private Label _chaff = null!;
    private Label _objective = null!;
    private Label _warning = null!;
    private Label _missionTitle = null!;
    private Label _configuration = null!;
    private int _missionIndex;
    private int _capacity;
    private string MissionId => _missions[_missionIndex].Text("id");
    private string AirframeId => _planes[_aircraft.Selected].Name;
    private bool Strike => _missions[_missionIndex].Field("groundTargets").Exists();
    private bool Practice => MissionId == "tutorial";

    public FlightMenu(Simulation sim, Action<FlightSettings> start)
    {
        _sim = sim;
        _start = start;
        _missions = sim.Catalog.Items("missions").ToArray();
        _planes = sim.Catalog.Field("aircraft").Fields().ToArray();
    }

    public override void _Ready()
    {
        var terrain = new TextureRect { Texture = Interface.Webp("dover.webp"), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(terrain);
        terrain.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var shade = new ColorRect { Color = new Color("071921ce"), MouseFilter = MouseFilterEnum.Ignore };
        AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var margins = new MarginContainer();
        AddChild(margins);
        margins.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        foreach (string side in new[] { "top", "bottom", "left", "right" }) margins.AddThemeConstantOverride("margin_" + side, 32);
        var screen = new VBoxContainer();
        screen.AddThemeConstantOverride("separation", 17);
        margins.AddChild(screen);
        var header = new HBoxContainer();
        screen.AddChild(header);
        var wordmark = Interface.Label("TERROR OF SKY", 40);
        wordmark.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(wordmark);
        header.AddChild(Interface.Label("单机任务   ·   v" + ProjectSettings.GetSetting("application/config/version").AsString(), 15, Interface.Accent));

        var columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 18);
        screen.AddChild(columns);
        var missionPanel = Interface.Panel();
        missionPanel.CustomMinimumSize = new Vector2(300, 0);
        missionPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        columns.AddChild(missionPanel);
        var missions = new VBoxContainer();
        missions.AddThemeConstantOverride("separation", 8);
        missionPanel.AddChild(missions);
        missions.AddChild(Interface.Label("选择任务", 22));
        var group = new ButtonGroup();
        for (int i = 0; i < _missions.Length; i++)
        {
            int index = i;
            var button = Interface.Button(_missions[i].Text("name"), () => SelectMission(index));
            button.Alignment = HorizontalAlignment.Left;
            button.ToggleMode = true;
            button.ButtonGroup = group;
            button.ButtonPressed = i == 0;
            missions.AddChild(button);
        }
        var spacer = new Control { SizeFlagsVertical = SizeFlags.ExpandFill };
        missions.AddChild(spacer);
        var keyboard = Interface.Label("W / S  油门     A / D  转向\nF  航炮     Space  导弹或投放\nH  对地模式     U  按住跟弹", 14, Interface.Muted);
        missions.AddChild(keyboard);

        var loadoutPanel = Interface.Panel();
        loadoutPanel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        loadoutPanel.SizeFlagsStretchRatio = 1.55f;
        columns.AddChild(loadoutPanel);
        var right = new VBoxContainer();
        right.AddThemeConstantOverride("separation", 8);
        loadoutPanel.AddChild(right);
        _missionTitle = Interface.Label("", 26);
        right.AddChild(_missionTitle);
        _objective = Interface.Label("", 14, Interface.Muted);
        _objective.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        right.AddChild(_objective);

        var aircraftRow = new HBoxContainer();
        aircraftRow.AddThemeConstantOverride("separation", 10);
        right.AddChild(aircraftRow);
        _aircraft = Choice(aircraftRow, "座机", _planes.Select(plane => plane.Value.Text("name")));
        _team = Choice(aircraftRow, "阵营", ["英国", "法国"]);
        _aircraft.ItemSelected += _ => RebuildLoadout();
        var storesHeading = new HBoxContainer();
        right.AddChild(storesHeading);
        _configuration = Interface.Label("挂载配置", 17, Interface.Accent);
        _configuration.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        storesHeading.AddChild(_configuration);
        _presets = new OptionButton { CustomMinimumSize = new Vector2(120, 0) };
        _presets.ItemSelected += ApplyPreset;
        storesHeading.AddChild(_presets);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            CustomMinimumSize = new Vector2(0, 60) };
        right.AddChild(scroll);
        _weaponRows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _weaponRows.AddThemeConstantOverride("separation", 3);
        scroll.AddChild(_weaponRows);

        var defenses = new HBoxContainer();
        defenses.AddThemeConstantOverride("separation", 10);
        defenses.AddChild(Interface.Label("热诱弹", 14));
        _flares = new SpinBox { MinValue = 0, CustomMinimumSize = new Vector2(89, 0) };
        _flares.ValueChanged += _ => UpdateChaff();
        defenses.AddChild(_flares);
        _chaff = Interface.Label("", 14, Interface.Muted);
        _chaff.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        defenses.AddChild(_chaff);
        defenses.AddChild(Interface.Button("恢复预设", RebuildLoadout));
        right.AddChild(defenses);
        _warning = Interface.Label("", 14, Interface.Amber);
        right.AddChild(_warning);
        var start = Interface.Button("开始任务", Launch);
        start.CustomMinimumSize = new Vector2(0, 44);
        start.AddThemeStyleboxOverride("normal", Interface.Surface("265b57", "88d1bd", 9));
        right.AddChild(start);

        var footer = Interface.Label("多佛海峡    /    © OpenStreetMap contributors    ·    ESA WorldCover 2021", 13, Interface.Muted);
        screen.AddChild(footer);
        SelectMission(0);
    }

    private static OptionButton Choice(Container parent, string title, IEnumerable<string> names)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        parent.AddChild(column);
        column.AddChild(Interface.Label(title, 14, Interface.Muted));
        var options = new OptionButton { CustomMinimumSize = new Vector2(112, 0) };
        column.AddChild(options);
        foreach (var name in names) options.AddItem(name);
        return options;
    }

    private void SelectMission(int index)
    {
        _missionIndex = index;
        var mission = _missions[index];
        _missionTitle.Text = mission.Text("name");
        _objective.Text = mission.Text("objective", "从己方机场上空出发，完成任务目标。");
        if (Practice) _aircraft.Select(0);
        _aircraft.Disabled = Practice;
        _team.Disabled = mission.Text("mode") != "pvp";
        if (_team.Disabled) _team.Select(0);
        RebuildLoadout();
    }

    private void RebuildLoadout()
    {
        foreach (Node row in _weaponRows.GetChildren())
        {
            _weaponRows.RemoveChild(row);
            row.QueueFree();
        }
        _stations.Clear();
        var model = _planes[_aircraft.Selected].Value;
        var stores = _sim.Presets(AirframeId, Strike);
        _capacity = model.Id("countermeasureCapacity");
        _flares.MaxValue = _capacity;
        _flares.SetValueNoSignal(stores.Field("countermeasures").Num("flares"));
        _flares.Editable = !Practice;
        UpdateChaff();
        _configuration.Text = Practice ? "教学挂载" : "逐挂点配置";
        _presets.Clear();
        AddPreset("选择预设", "");
        if (Strike) AddPreset("对地打击", "strike");
        AddPreset("均衡", "balanced");
        AddPreset("红外优先", "ir");
        AddPreset("半主动优先", "sarh");
        if (model.Field("arh").Exists()) AddPreset("主动雷达优先", "arh");
        _presets.Disabled = Practice;
        _warning.Text = "";
        foreach (var station in model.Items("stations"))
        {
            string id = station.Text("id");
            var row = new HBoxContainer();
            var name = Interface.Label(station.Text("label"), 14, Interface.Muted);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(name);
            var options = new OptionButton { CustomMinimumSize = new Vector2(162, 0), Disabled = Practice };
            options.AddItem("空挂");
            options.SetItemMetadata(0, "");
            string selected = stores.Field("loadout").Text(id);
            foreach (var value in station.Items("weapons"))
            {
                string weapon = value.Text();
                var profile = _sim.Catalog.Field("groundWeapons").Field(weapon);
                if (!Strike && profile.Exists()) continue;
                options.AddItem(profile.Exists() ? $"{weapon} · {profile.Text("label")}" : weapon);
                options.SetItemMetadata(options.ItemCount - 1, weapon);
                if (weapon == selected) options.Select(options.ItemCount - 1);
            }
            options.ItemSelected += _ => _warning.Text = "";
            row.AddChild(options);
            _weaponRows.AddChild(row);
            _stations.Add(id, options);
        }
    }

    private void UpdateChaff() => _chaff.Text = $"箔条 {_capacity - (int)_flares.Value}   ·   共 {_capacity} 发";

    private void AddPreset(string label, string mode)
    {
        _presets.AddItem(label);
        _presets.SetItemMetadata(_presets.ItemCount - 1, mode);
    }

    private void ApplyPreset(long selected)
    {
        string mode = _presets.GetItemMetadata((int)selected).AsString();
        if (mode.Length == 0) return;
        string priority = _planes[_aircraft.Selected].Value.Text(mode);
        var fallback = _sim.Presets(AirframeId, mode == "strike").Field("loadout");
        foreach (var (station, options) in _stations)
        {
            string desired = priority.Length > 0 && Matches(priority) > 0 ? priority : fallback.Text(station);
            options.Select(Math.Max(0, Matches(desired)));
            int Matches(string weapon) => Enumerable.Range(0, options.ItemCount)
                .FirstOrDefault(index => options.GetItemMetadata(index).AsString() == weapon, -1);
        }
        _warning.Text = "";
        _presets.Select(0);
    }

    private void Launch()
    {
        var stores = _stations.Select(station => new KeyValuePair<string, string>(station.Key,
            station.Value.GetItemMetadata(station.Value.Selected).AsString())).Where(entry => entry.Value.Length > 0)
            .ToDictionary();
        if (stores.Count == 0) { _warning.Text = "至少选择一项兼容挂载。"; return; }
        if (Strike && !stores.Values.Any(type => type is "GB-P" or "AGM-T"))
        {
            _warning.Text = "本任务需要至少一枚制导炸弹或空地导弹。";
            return;
        }
        _start(new FlightSettings(MissionId, AirframeId, _team.Selected == 1 ? "fr" : "uk", stores,
            (int)_flares.Value, _capacity - (int)_flares.Value));
    }
}
