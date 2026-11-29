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

internal sealed record FlightSettings(string Mission, string Airframe, string Team, Dictionary<string, string> Loadout, int Flares, int Chaff,
    string Callsign = "玩家")
{
    public static FlightSettings Default(string mission) => new(mission, "f15", "uk", [], -1, -1);
}

internal partial class FlightMenu : Control
{
    private readonly Simulation _sim;
    private readonly Action<FlightSettings> _start;
    private readonly JsonElement[] _missions;
    private readonly JsonProperty[] _planes;
    private readonly Dictionary<string, LoadoutSlot> _slots = [];
    private readonly List<Label> _briefDetails = [];
    private readonly List<Label> _mapMode = [];
    private readonly List<Button> _missionButtons = [];
    private readonly Label[] _roster = new Label[2];
    private readonly Label[] _rosterTitle = new Label[2];
    private readonly Button[] _joinSide = new Button[2];
    private const string PilotFile = "user://pilot.cfg";
    private static readonly Color Muted = new("a5b6bb"), Brass = new("e8c484"), Ink = new("edf3ef");
    private static readonly Color Uk = new("89d4db"), Fr = new("e8a392");
    private LineEdit _callsign = null!;
    private OptionButton _missionSelect = null!, _aircraft = null!;
    private Label _briefTitle = null!, _briefObjective = null!, _storeSummary = null!, _validation = null!;
    private Label _departure = null!;
    private Control _front = null!, _preparation = null!, _storePanel = null!;
    private VBoxContainer _slotRows = null!;
    private LobbyPlanform _diagram = null!;
    private SpinBox _flares = null!, _chaff = null!;
    private Button _loadoutToggle = null!;
    private HBoxContainer _presets = null!;
    private int _missionIndex, _side, _capacity;
    private bool _changingCountermeasures;
    private JsonElement Mission => _missions[_missionIndex];
    private string MissionId => Mission.Text("id");
    private string AirframeId => _planes[_aircraft.Selected].Name;
    private bool Strike => Mission.Field("groundTargets").Exists();
    private bool Versus => Mission.Text("mode") == "pvp";
    private string Callsign => string.IsNullOrWhiteSpace(_callsign.Text) ? "本地飞行员" : _callsign.Text.Trim();
    private sealed record LoadoutSlot(JsonElement Station, OptionButton Choice);

    public FlightMenu(Simulation sim, Action<FlightSettings> start)
    {
        _sim = sim;
        _start = start;
        _missions = sim.Catalog.Items("missions").Where(mission => mission.Text("id") != "tutorial").ToArray();
        _planes = sim.Catalog.Field("aircraft").Fields().ToArray();
    }

    public override void _Ready()
    {
        Theme = LobbyTheme();
        var background = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, Material = new ShaderMaterial { Shader = new Shader { Code = """
            shader_type canvas_item;
            render_mode unshaded;
            void fragment() {
                float falloff = 1.0 - smoothstep(0.0, 0.80, length((UV - vec2(0.78, 0.0)) * vec2(1.0, 1.25)));
                COLOR = vec4(mix(vec3(0.043, 0.082, 0.102), vec3(0.086, 0.192, 0.224), falloff), 1.0);
            }
            """ } } };
        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var root = Column(this, 0);
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BuildHeader(root);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        root.AddChild(scroll);
        var margins = Inset(scroll, 32, 24);
        margins.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var content = Column(margins, 16);
        content.AddChild(Label("单机大厅", 40, Ink, bold: true));
        _front = BuildDirectory(content);
        _preparation = BuildPreparation(content);
        _preparation.Hide();
        SelectMission(0);
    }

    private void BuildHeader(Container root)
    {
        var bar = Box(root, "0e191e", "20343b", 0, 0);
        bar.CustomMinimumSize = new Vector2(0, 64);
        var header = Row(Inset(bar, 32, 10), 10);
        header.AddChild(new LobbyBrand { CustomMinimumSize = new Vector2(26, 28), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        header.AddChild(Label("TERROR OF SKY", 15, Ink, true));
        header.AddChild(Label("v" + ProjectSettings.GetSetting("application/config/version").AsString(), 12, Muted));
        header.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        header.AddChild(Label("●  单机", 12, new Color("9acdb1")));
        header.AddChild(Button("入门教程", OpenTutorial));
    }

    private Control BuildDirectory(Container content)
    {
        var front = Column(content, 16);
        var entry = Row(Box(front, padding: 16), 12);
        var who = Field(entry, "飞行员呼号");
        _callsign = new LineEdit { PlaceholderText = "输入你的呼号", MaxLength = 32, CustomMinimumSize = new Vector2(192, 41) };
        var profile = new ConfigFile();
        if (profile.Load(PilotFile) == Error.Ok) _callsign.Text = profile.GetValue("pilot", "callsign", "").AsString();
        who.AddChild(_callsign);
        var missionField = Field(entry, "出击任务");
        _missionSelect = new OptionButton { CustomMinimumSize = new Vector2(175, 41) };
        missionField.AddChild(_missionSelect);
        foreach (var mission in _missions) _missionSelect.AddItem(Mode(mission) + " · " + mission.Text("name"));
        _missionSelect.ItemSelected += index => SelectMission((int)index);
        _callsign.TextSubmitted += _ => OpenPreparation();
        var prepare = Button("任务准备", OpenPreparation, primary: true, minHeight: 41);
        prepare.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        entry.AddChild(prepare);

        var directory = Row(front, 16);
        var catalogue = Box(directory, padding: 0);
        catalogue.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        catalogue.SizeFlagsStretchRatio = 2.25f;
        catalogue.ClipContents = true;
        var table = Column(catalogue, 0);
        var count = Row(Inset(table, 18, 14), 8);
        var title = Label("任务列表", 18, Ink, true);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        count.AddChild(title);
        count.AddChild(Label($"{_missions.Length} 项", 13, Muted));
        var columns = Row(Box(table, "192c35", "2b424b", 6, 0), 10);
        TableText(columns, "任务", 0, grow: true);
        TableText(columns, "模式", 84);
        TableText(columns, "编队", 105);
        TableText(columns, "时限", 63);
        TableText(columns, "操作", 70);
        var missionScroll = new ScrollContainer { CustomMinimumSize = new Vector2(0, 274),
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        table.AddChild(missionScroll);
        var list = Column(missionScroll, 0);
        list.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        for (int i = 0; i < _missions.Length; i++)
        {
            int index = i;
            var mission = _missions[index];
            var strip = Row(Box(list, i % 2 == 0 ? "111f26" : "14242c", "1f333b", 7, 0), 10);
            var name = Button(mission.Text("name"), () => SelectMission(index), minHeight: 34);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            name.Alignment = HorizontalAlignment.Left;
            _missionButtons.Add(name);
            strip.AddChild(name);
            TableText(strip, Mode(mission), 84);
            TableText(strip, Formation(mission), 105);
            TableText(strip, Duration(mission), 63);
            strip.AddChild(Button("准备", () => { SelectMission(index); OpenPreparation(); }, minHeight: 31, minWidth: 70));
        }

        var preview = Box(directory, padding: 17);
        preview.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        preview.CustomMinimumSize = new Vector2(220, 0);
        var notes = Column(preview, 11);
        notes.AddChild(Label("任务简报", 18, Ink, true));
        _briefTitle = Label("", 16, Brass, true);
        notes.AddChild(_briefTitle);
        _briefDetails.Add(Label("", 14, Muted, wrap: true));
        notes.AddChild(_briefDetails[^1]);
        notes.AddChild(Rule());
        notes.AddChild(Label("出发地点", 12, Muted));
        _departure = Label("", 14, Ink);
        notes.AddChild(_departure);
        var bottomMap = Row(Box(front, padding: 13), 19);
        var mapHeader = Column(bottomMap, 5);
        mapHeader.CustomMinimumSize = new Vector2(145, 0);
        mapHeader.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        mapHeader.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        AddMapTitle(mapHeader);
        bottomMap.AddChild(new LobbyMapPreview(_sim.Display) { CustomMinimumSize = new Vector2(154, 154) });
        var mapStats = MapStats(bottomMap);
        mapStats.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        mapStats.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        return front;
    }

    private Control BuildPreparation(Container root)
    {
        var columns = Row(root, 16);
        var briefing = Box(columns, padding: 24);
        briefing.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        briefing.SizeFlagsStretchRatio = 1.3f;
        var content = Column(briefing, 15);
        var heading = Row(content, 10);
        var title = Label("任务准备", 26, Ink, true);
        heading.AddChild(title);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        heading.AddChild(Button("返回任务列表", ClosePreparation));

        var objective = Column(Box(content, "101c22", "2b424b", 11, 6), 5);
        _briefObjective = Label("", 14, Brass, true);
        objective.AddChild(_briefObjective);
        _briefDetails.Add(Label("", 13, Muted, wrap: true));
        objective.AddChild(_briefDetails[^1]);

        var teams = Row(content, 12);
        for (int i = 0; i < 2; i++)
        {
            int side = i;
            var sideBox = Box(teams, "101c22", padding: 9, radius: 8);
            sideBox.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            var sideColumn = Column(sideBox, 7);
            var sideHeader = Row(sideColumn, 6);
            var label = _rosterTitle[i] = Label("", 14, i == 0 ? Uk : Fr, true);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            sideHeader.AddChild(label);
            _joinSide[i] = Button("加入", () => { _side = side; UpdateTeams(); }, minHeight: 26);
            sideHeader.AddChild(_joinSide[i]);
            sideColumn.AddChild(Rule());
            _roster[i] = Label("", 13, Ink, wrap: true);
            _roster[i].CustomMinimumSize = new Vector2(0, 76);
            sideColumn.AddChild(_roster[i]);
        }
        var launch = Row(content, 8);
        var airplane = Field(launch, "座机");
        _aircraft = new OptionButton { CustomMinimumSize = new Vector2(135, 42) };
        airplane.AddChild(_aircraft);
        foreach (var plane in _planes) _aircraft.AddItem(plane.Value.Text("name"));
        _aircraft.ItemSelected += _ => { RebuildLoadout(); UpdateTeams(); };
        launch.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var start = Button("开始任务", Launch, primary: true, minHeight: 43);
        launch.AddChild(start);
        start.SizeFlagsVertical = SizeFlags.ShrinkEnd;

        var loadout = Column(Box(content, "101c22", padding: 9, radius: 8), 8);
        var packet = Row(loadout, 10);
        _loadoutToggle = Button("▸  挂载配置", ToggleLoadout, minHeight: 28);
        _loadoutToggle.Alignment = HorizontalAlignment.Left;
        _loadoutToggle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        packet.AddChild(_loadoutToggle);
        _storeSummary = Label("", 13, Brass, true);
        packet.AddChild(_storeSummary);
        _storePanel = BuildStores(loadout);
        _storePanel.Hide();
        _validation = Label("", 13, Brass, wrap: true);
        content.AddChild(_validation);

        var mapCard = Box(columns, padding: 17);
        mapCard.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        mapCard.SizeFlagsVertical = SizeFlags.ShrinkBegin;
        var map = Column(mapCard, 12);
        AddMapTitle(map);
        var square = new AspectRatioContainer { Ratio = 1, CustomMinimumSize = new Vector2(245, 245) };
        map.AddChild(square);
        square.AddChild(new LobbyMapPreview(_sim.Display) { FullSize = true });
        map.Resized += () => square.CustomMinimumSize = new Vector2(245, Math.Max(245, map.Size.X));
        MapStats(map);
        return columns;
    }

    private Control BuildStores(Container parent)
    {
        var panel = Column(parent, 9);
        _presets = Row(panel, 6);
        var diagrams = Row(panel, 10);
        _diagram = new LobbyPlanform(_sim) { CustomMinimumSize = new Vector2(176, 213), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        diagrams.AddChild(_diagram);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(243, 218), SizeFlagsHorizontal = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        diagrams.AddChild(scroll);
        _slotRows = Column(scroll, 4);
        _slotRows.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var row = Row(panel, 8);
        _flares = Countermeasure(Field(row, "热诱弹"), changeChaff: true);
        _chaff = Countermeasure(Field(row, "箔条"), changeChaff: false);
        var reset = Button("恢复默认", RebuildLoadout);
        row.AddChild(reset);
        reset.SizeFlagsVertical = SizeFlags.ShrinkEnd;
        return panel;
    }

    private SpinBox Countermeasure(Container parent, bool changeChaff)
    {
        var spin = new SpinBox { MinValue = 0, CustomMinimumSize = new Vector2(85, 35) };
        parent.AddChild(spin);
        spin.ValueChanged += value =>
        {
            if (_changingCountermeasures) return;
            (changeChaff ? _chaff : _flares).SetValueNoSignal(_capacity - value);
        };
        return spin;
    }

    private void OpenTutorial()
    {
        _callsign.ReleaseFocus();
        var tutorial = new LobbyTutorial(() =>
        {
            SavePilot();
            _start(FlightSettings.Default("tutorial") with { Callsign = Callsign });
        });
        AddChild(tutorial);
        tutorial.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private void SelectMission(int index)
    {
        _missionIndex = index;
        _missionSelect.Select(index);
        _briefTitle.Text = Mission.Text("name");
        _briefObjective.Text = Mode(Mission) + " · " + Mission.Text("name");
        _departure.Text = Versus ? "肯特机场 / 加来机场" : "肯特机场";
        foreach (var label in _briefDetails) label.Text = Mission.Text("objective") +
            (Mission.Field("timeLimit").Exists() ? $"  限时 {Duration(Mission)}。" : "");
        foreach (var label in _mapMode) label.Text = Mode(Mission);
        for (int n = 0; n < _missionButtons.Count; n++)
            _missionButtons[n].Modulate = n == index ? new Color("fce0a7") : Colors.White;
    }

    private void OpenPreparation()
    {
        _callsign.ReleaseFocus();
        _front.Hide();
        _preparation.Show();
        _side = 0;
        _storePanel.Hide();
        _loadoutToggle.Text = "▸  挂载配置";
        RebuildLoadout();
        UpdateTeams();
    }

    private void ClosePreparation() { _preparation.Hide(); _front.Show(); }

    private void UpdateTeams()
    {
        _rosterTitle[0].Text = Versus ? "英国侧" : "友方编队";
        _rosterTitle[1].Text = Versus ? "法国侧" : "AI 敌机";
        for (int i = 0; i < 2; i++)
        {
            _joinSide[i].Visible = Versus;
            _joinSide[i].Disabled = i == _side;
            _joinSide[i].Text = i == _side ? "已选" : "加入";
            bool friendly = i == _side;
            _roster[i].Text = friendly ? $"{Callsign}（你）\n{_aircraft.Text}" + (Versus ? "\nAI 僚机 ×3" : "") :
                MissionId == "free" ? "自由空域" : Mission.Field("raid").Exists() ? "B-52 ×4\n护航战斗机 ×4" : Versus ? "AI 战斗机 ×4" : "AI 战斗机 ×1";
        }
    }

    private void ToggleLoadout()
    {
        _storePanel.Visible = !_storePanel.Visible;
        _loadoutToggle.Text = _storePanel.Visible ? "▾  挂载配置" : "▸  挂载配置";
    }

    private void RebuildLoadout()
    {
        Clear(_slotRows);
        Clear(_presets);
        _slots.Clear();
        var model = _planes[_aircraft.Selected].Value;
        var settings = _sim.Presets(AirframeId, Strike);
        _capacity = model.Id("countermeasureCapacity");
        _changingCountermeasures = true;
        _flares.MaxValue = _chaff.MaxValue = _capacity;
        _flares.SetValueNoSignal(settings.Field("countermeasures").Id("flares", 0));
        _chaff.SetValueNoSignal(_capacity - _flares.Value);
        _changingCountermeasures = false;
        AddPreset("均衡", "balanced");
        if (Strike) AddPreset("对地打击", "strike");
        AddPreset("红外优先", "ir");
        AddPreset("半主动优先", "sarh");
        if (model.Field("arh").Exists()) AddPreset("主动雷达优先", "arh");
        int number = 0;
        foreach (var station in model.Items("stations"))
        {
            string id = station.Text("id");
            var strip = Row(_slotRows, 6);
            var name = Label($"{++number}  {station.Text("label")}", 12, Muted);
            name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            strip.AddChild(name);
            var options = new OptionButton { CustomMinimumSize = new Vector2(112, 29) };
            strip.AddChild(options);
            options.AddItem("空挂");
            options.SetItemMetadata(0, "");
            foreach (var value in station.Items("weapons"))
            {
                string weapon = value.Text();
                if (!Strike && _sim.Catalog.Field("groundWeapons").Field(weapon).Exists()) continue;
                options.AddItem(weapon);
                options.SetItemMetadata(options.ItemCount - 1, weapon);
            }
            SelectStore(options, settings.Field("loadout").Text(id));
            options.ItemSelected += _ => UpdateStores();
            _slots.Add(id, new LoadoutSlot(station, options));
        }
        UpdateStores();
    }

    private void AddPreset(string text, string mode) => _presets.AddChild(Button(text, () =>
    {
        string priority = _planes[_aircraft.Selected].Value.Text(mode);
        var fallback = _sim.Presets(AirframeId, mode == "strike").Field("loadout");
        foreach (var (id, entry) in _slots)
            if (priority.Length == 0 || !SelectStore(entry.Choice, priority)) SelectStore(entry.Choice, fallback.Text(id));
        UpdateStores();
    }, minHeight: 29));

    private static bool SelectStore(OptionButton choice, string weapon)
    {
        for (int i = 0; i < choice.ItemCount; i++)
        {
            if (choice.GetItemMetadata(i).AsString() != weapon) continue;
            choice.Select(i);
            return true;
        }
        return false;
    }

    private Dictionary<string, string> CurrentStores() => _slots.Select(slot => (slot.Key, Value: slot.Value.Choice.GetSelectedMetadata().AsString()))
        .Where(pair => pair.Value.Length > 0).ToDictionary(pair => pair.Key, pair => pair.Value);

    private void UpdateStores()
    {
        var stores = CurrentStores();
        _storeSummary.Text = $"{stores.Count}/{_slots.Count} 枚";
        _validation.Text = Strike ? "挂载至少一枚制导炸弹或空地导弹后可出击。" : "";
        _diagram.ShowStores(AirframeId, _slots.Values.Select(slot => (slot.Station, slot.Choice)).ToArray(), stores);
    }

    private void SavePilot()
    {
        var profile = new ConfigFile();
        profile.SetValue("pilot", "callsign", _callsign.Text.Trim());
        profile.Save(PilotFile);
    }

    private void Launch()
    {
        var stores = CurrentStores();
        if (stores.Count == 0) { _validation.Text = "至少选择一项兼容挂载。"; return; }
        if (Strike && !stores.Values.Any(type => type is "GB-P" or "AGM-T"))
        {
            _validation.Text = "请至少挂载一枚制导炸弹或空地导弹。";
            return;
        }
        SavePilot();
        _start(new FlightSettings(MissionId, AirframeId, _side == 1 ? "fr" : "uk", stores, (int)_flares.Value, (int)_chaff.Value, Callsign));
    }

    private void AddMapTitle(Container container)
    {
        var header = Row(container, 8);
        var title = Column(header, 3);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        title.AddChild(Label("多佛白崖", 22, Ink, true));
        title.AddChild(Label("英吉利海峡", 12, Muted));
        var mode = Label("多佛", 12, Uk, true);
        _mapMode.Add(mode);
        header.AddChild(mode);
    }

    private static HBoxContainer MapStats(Container panel)
    {
        var stats = Row(panel, 12);
        foreach (var (key, value) in new[] { ("地图范围", "60 × 60 km"), ("交战高度", "3,000 m"), ("出击方式", "本地单机") })
        {
            if (stats.GetChildCount() > 0) stats.AddChild(new VSeparator());
            var cell = Column(stats, 4);
            cell.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            foreach (var label in new[] { Label(key, 11, Muted), Label(value, 14, Ink, true) })
            {
                label.HorizontalAlignment = HorizontalAlignment.Center;
                cell.AddChild(label);
            }
        }
        return stats;
    }

    private static string Mode(JsonElement mission) => mission.Text("mode") switch { "pvp" => "编队空战", "pve" => "AI 作战", _ => "自由飞行" };
    private static string Formation(JsonElement mission) => mission.Text("mode") == "pvp" ? "4 对 4" : mission.Field("raid").Exists() ? "轰炸与护航" :
        mission.Field("groundTargets").Exists() ? "对地打击" : mission.Text("id") == "free" ? "单机" : "单机拦截";
    private static string Duration(JsonElement mission) => mission.Field("timeLimit").Exists() ? $"{mission.Id("timeLimit") / 60} 分钟" : "不限时";

    private static Theme LobbyTheme()
    {
        var theme = Interface.Theme();
        theme.DefaultFont = new SystemFont { FontNames = ["Segoe UI", "Microsoft YaHei UI", "Noto Sans CJK SC", "DejaVu Sans"] };
        theme.DefaultFontSize = 14;
        foreach (string type in new[] { "Button", "OptionButton", "LineEdit" })
        {
            theme.SetStylebox("normal", type, Paint(type == "Button" ? "1c3039" : "101c22", "36505b", 9, 6));
            theme.SetStylebox("hover", type, Paint("243c46", "557179", 9, 6));
            theme.SetStylebox("pressed", type, Paint("243c46", "92aeb4", 9, 6));
            theme.SetStylebox("disabled", type, Paint("1b272c", "2b424b", 9, 6));
            theme.SetColor("font_color", type, Ink);
        }
        theme.SetStylebox("panel", "PopupMenu", Paint("14242c", "36505b", 8, 7));
        return theme;
    }

    internal static StyleBoxFlat Paint(string bg, string border, int padding, int radius)
    {
        var style = Interface.Surface(bg, border, padding);
        style.SetCornerRadiusAll(radius);
        return style;
    }

    internal static Label Label(string text, int size, Color color, bool bold = false, bool wrap = false)
    {
        var label = Interface.Label(text, size, color);
        if (bold) label.LabelSettings.Font = new SystemFont { FontNames = ["Segoe UI", "Microsoft YaHei UI", "Noto Sans CJK SC"], FontWeight = 700 };
        if (wrap) label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return label;
    }

    internal static Button Button(string text, Action action, bool primary = false, int minHeight = 37, int minWidth = 0)
    {
        var button = Interface.Button(text, action);
        button.CustomMinimumSize = new Vector2(minWidth, minHeight);
        if (!primary) return button;
        button.AddThemeStyleboxOverride("normal", Paint("e8c484", "e8c484", 12, 6));
        button.AddThemeStyleboxOverride("hover", Paint("f2d49a", "f2d49a", 12, 6));
        button.AddThemeStyleboxOverride("pressed", Paint("d3a859", "d3a859", 12, 6));
        foreach (var state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
            button.AddThemeColorOverride(state, new Color("211b11"));
        return button;
    }

    internal static PanelContainer Box(Node parent, string bg = "132128", string border = "2b424b", int padding = 14, int radius = 13)
    {
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", Paint(bg, border, padding, radius));
        parent.AddChild(panel);
        return panel;
    }

    internal static MarginContainer Inset(Node parent, int horizontal, int vertical)
    {
        var margin = new MarginContainer();
        foreach (string edge in new[] { "left", "right" }) margin.AddThemeConstantOverride("margin_" + edge, horizontal);
        foreach (string edge in new[] { "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + edge, vertical);
        parent.AddChild(margin);
        return margin;
    }

    internal static VBoxContainer Column(Node parent, int separation)
    {
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", separation);
        parent.AddChild(box);
        return box;
    }

    internal static HBoxContainer Row(Node parent, int separation)
    {
        var box = new HBoxContainer();
        box.AddThemeConstantOverride("separation", separation);
        parent.AddChild(box);
        return box;
    }

    private static VBoxContainer Field(Node row, string title)
    {
        var column = Column(row, 5);
        column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        column.AddChild(Label(title, 13, Ink, true));
        return column;
    }

    private static void TableText(Node row, string text, int width, bool grow = false)
    {
        var label = Label(text, 12, Muted);
        label.CustomMinimumSize = new Vector2(width, 0);
        if (grow) label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(label);
    }

    private static HSeparator Rule() => new();
    private static void Clear(Node node)
    {
        foreach (var child in node.GetChildren()) { node.RemoveChild(child); child.QueueFree(); }
    }
}
