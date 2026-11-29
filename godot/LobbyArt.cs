using System.Text.Json;
using Godot;

namespace TerrorOfSky;

internal partial class LobbyBrand : Control
{
    public override void _Draw()
    {
        Vector2[] points = [new(13, 0), new(26, 23), new(17, 20), new(13, 26), new(9, 20), new(0, 23)];
        DrawColoredPolygon(points, new Color("e8c484"));
    }
}

internal partial class LobbyMapPreview(JsonElement display) : Control
{
    private readonly Texture2D _map = Interface.Webp("dover.webp");
    public bool FullSize { get; set; }

    public override void _Draw()
    {
        if (Size.X < 30 || Size.Y < 30) return;
        Rect2 area = new(Vector2.Zero, Size);
        DrawTextureRect(_map, area, false, new Color("bfc6b7"));
        DrawRect(area, new Color("5e7780"), false, 1);
        Color grid = new("c7e6e634");
        for (int i = 1; i < 6; i++)
        {
            var point = Size * i / 6;
            DrawLine(new Vector2(point.X, 0), new Vector2(point.X, Size.Y), grid);
            DrawLine(new Vector2(0, point.Y), new Vector2(Size.X, point.Y), grid);
        }
        var bounds = display.Field("map").Field("bounds");
        Vector2 origin = new(bounds.Num("minX"), bounds.Num("minZ"));
        Vector2 span = new Vector2(bounds.Num("maxX"), bounds.Num("maxZ")) - origin;
        var font = GetThemeDefaultFont();
        foreach (var field in display.Items("airfields"))
        {
            bool uk = field.Id("team") == 0;
            Vector2 p = (field.Point() - origin) / span * Size;
            Color color = new(uk ? "b2f5ff" : "ffd1b8");
            Vector2[] mark = [p + new Vector2(0, -4.5f), p + new Vector2(4.5f, 0), p + new Vector2(0, 4.5f), p + new Vector2(-4.5f, 0)];
            DrawColoredPolygon(mark, new Color("112129"));
            DrawPolyline(mark.Append(mark[0]).ToArray(), color, 1.1f, true);
            string text = field.Text("name");
            int size = FullSize ? 13 : 10;
            float width = font.GetStringSize(text, fontSize: size).X;
            DrawString(font, p + new Vector2(uk ? 7 : -7 - width, 4), text, HorizontalAlignment.Left, -1, size, color);
        }
        DrawRect(new Rect2(Size.X - 42, 9, 32, 23), new Color("112129e0"));
        DrawString(font, new Vector2(Size.X - 37, 25), "↑ N", HorizontalAlignment.Left, -1, 11, Interface.Text);
        DrawLine(new Vector2(11, Size.Y - 12), new Vector2(11 + Size.X / 6, Size.Y - 12), new Color("c8dedb"), 1.5f);
        DrawString(font, new Vector2(11, Size.Y - 16), "10 km", HorizontalAlignment.Center, Size.X / 6, 10, Interface.Text);
    }
}

internal partial class LobbyPlanform(Simulation simulation) : Control
{
    private (JsonElement Station, OptionButton Choice)[] _slots = [];
    private Dictionary<string, string> _stores = [];
    private readonly List<Button> _markers = [];
    private string _airframe = "";
    private static readonly Color Gold = new("e8c484");
    private float Zoom => Math.Min(Size.X / 22, Size.Y / 25);
    private Vector2 DiagramPoint(Vector2 point) => Size / 2 + point * Zoom;

    public override void _Ready() => Resized += LayoutMarkers;

    public void ShowStores(string airframe, (JsonElement Station, OptionButton Choice)[] slots, Dictionary<string, string> stores)
    {
        _airframe = airframe;
        _stores = stores;
        if (!_slots.Select(slot => slot.Choice).SequenceEqual(slots.Select(slot => slot.Choice)))
        {
            foreach (var marker in _markers) { RemoveChild(marker); marker.QueueFree(); }
            _markers.Clear();
            _slots = slots;
            for (int i = 0; i < slots.Length; i++)
            {
                var (station, choice) = slots[i];
                var marker = Interface.Button((i + 1).ToString(), choice.ShowPopup);
                marker.TooltipText = station.Text("label");
                marker.AddThemeFontSizeOverride("font_size", 10);
                marker.AddThemeStyleboxOverride("normal", FlightMenu.Paint("101c22", "52707c", 0, 8));
                marker.AddThemeStyleboxOverride("hover", FlightMenu.Paint("304850", "e8c484", 0, 8));
                AddChild(marker);
                _markers.Add(marker);
            }
        }
        for (int i = 0; i < _markers.Count; i++)
            _markers[i].Modulate = stores.ContainsKey(_slots[i].Station.Text("id")) ? Gold : Colors.White;
        LayoutMarkers();
        QueueRedraw();
    }

    private void LayoutMarkers()
    {
        var size = new Vector2(16, 16);
        for (int i = 0; i < _markers.Count; i++)
        {
            _markers[i].Size = size;
            _markers[i].Position = DiagramPoint(_slots[i].Station.Point()) - size / 2;
        }
    }

    public override void _Draw()
    {
        if (_airframe.Length == 0 || Size.X < 10 || Size.Y < 10) return;
        DrawStyleBox(FlightMenu.Paint("14262d", "2b424b", 0, 7), new Rect2(Vector2.Zero, Size));
        var outline = simulation.Planforms.Field(_airframe).Items().Select(point => new Vector2(point[0].Num(), point[1].Num())).ToArray();
        var mirrored = outline.Concat(outline.Reverse().Select(point => new Vector2(-point.X, point.Y))).Distinct().Select(DiagramPoint).ToArray();
        DrawColoredPolygon(mirrored, new Color(_airframe == "su27" ? "34576a" : "38515a"));
        DrawPolyline(mirrored.Append(mirrored[0]).ToArray(), new Color("71919a"), 1, true);
        var canopy = _airframe switch { "su27" => new Vector2(-7, 1.38f), "f14d" => new Vector2(-5.98f, 2.02f), _ => new Vector2(-5.25f, 1.38f) };
        var sheen = Enumerable.Range(0, 28).Select(i => DiagramPoint(new Vector2(0, canopy.X) +
            Vector2.FromAngle(i * Mathf.Tau / 28) * new Vector2(.49f, canopy.Y))).ToArray();
        DrawColoredPolygon(sheen, new Color("9db8bf"));
        foreach (var (station, _) in _slots)
        {
            if (!_stores.TryGetValue(station.Text("id"), out string? weapon)) continue;
            var shape = simulation.StoreOutline(weapon);
            foreach (var fin in shape.Fins) Paint(fin, shape.Wing);
            Paint(shape.Body, shape.Hull);
            Paint(shape.Nose, shape.Cap);
            void Paint(Vector2[] part, Color color) => DrawColoredPolygon(part.Select(point => DiagramPoint(point + station.Point())).ToArray(), color);
        }
    }
}

internal partial class LobbyTutorial(Action start) : Control
{
    private static readonly string[] Titles = ["飞行仪表", "雷达与发射", "警告与反制"];
    private static readonly string[] Files = ["flight.webp", "radar.webp", "rwr.webp"];
    private static readonly string[][] Notes = [
        ["航向\nA / D 左右转向。0° 为正北。", "飞机状态\nW / S 调油门。左下显示空速、过载、马赫和燃油。", "小地图\n箭头是本机，青色为友机。"],
        ["雷达\nG 切模式，Y 选目标，T 硬锁。", "挂载\n用 Q 切弹，高亮框对应当前武器。", "发射\n看到提示后按空格，按住 U 跟弹。"],
        ["RWR\n圆盘上方为机头，符号标示威胁来向。", "反制余量\nX 释放热诱弹，C 释放干扰箔条。"],
    ];
    private static readonly Rect2[][] Highlights = [
        [new(.457f, .065f, .086f, .05f), new(.023f, .526f, .181f, .37f), new(.796f, .588f, .181f, .385f)],
        [new(.796f, .315f, .181f, .257f), new(.318f, .803f, .364f, .171f), new(.47f, .185f, .06f, .04f)],
        [new(.023f, .315f, .181f, .22f), new(.032f, .894f, .164f, .063f)],
    ];
    private TutorialPreview _image = null!;
    private HBoxContainer _notes = null!;
    private readonly Texture2D?[] _images = new Texture2D?[3];
    private readonly List<Button> _tabs = [];

    public override void _Ready()
    {
        var dim = new ColorRect { Color = new Color("040a0cbd"), MouseFilter = MouseFilterEnum.Stop };
        AddChild(dim);
        dim.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var center = new CenterContainer();
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var modal = FlightMenu.Box(center, padding: 18);
        var body = FlightMenu.Column(modal, 10);
        var header = FlightMenu.Row(body, 10);
        var title = FlightMenu.Label("入门教程", 24, Interface.Text, true);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);
        header.AddChild(FlightMenu.Button("关闭", QueueFree));
        header.AddChild(FlightMenu.Button("开始实操教程", () => { QueueFree(); start(); }, primary: true));
        var tabs = FlightMenu.Row(body, 6);
        var group = new ButtonGroup();
        for (int i = 0; i < Titles.Length; i++)
        {
            int tab = i;
            var button = FlightMenu.Button(Titles[i], () => Choose(tab));
            button.ToggleMode = true;
            button.ButtonGroup = group;
            button.ButtonPressed = i == 0;
            tabs.AddChild(button);
            _tabs.Add(button);
        }
        _image = new TutorialPreview();
        body.AddChild(_image);
        _notes = FlightMenu.Row(body, 13);
        void Fit()
        {
            float width = Math.Clamp(Size.X - 90, 440, 920);
            _image.CustomMinimumSize = new Vector2(width, Math.Min(width * .586f, Math.Max(165, Size.Y - 218)));
        }
        Resized += Fit;
        Fit();
        Choose(0);
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!input.IsActionPressed("ui_cancel")) return;
        GetViewport().SetInputAsHandled();
        QueueFree();
    }

    private void Choose(int tab)
    {
        for (int i = 0; i < _tabs.Count; i++)
        {
            _tabs[i].SetPressedNoSignal(i == tab);
            _tabs[i].Modulate = i == tab ? new Color("fce0a7") : Colors.White;
        }
        _image.ShowImage(_images[tab] ??= Interface.Webp(Files[tab]), Highlights[tab]);
        foreach (var node in _notes.GetChildren()) { _notes.RemoveChild(node); node.QueueFree(); }
        for (int i = 0; i < Notes[tab].Length; i++)
        {
            var label = FlightMenu.Label($"{i + 1}  {Notes[tab][i]}", 13, Interface.Muted, wrap: true);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _notes.AddChild(label);
        }
    }
}

internal partial class TutorialPreview : Control
{
    private Texture2D? _picture;
    private Rect2[] _highlights = [];
    private static readonly Color Gold = new("e8c484");

    public void ShowImage(Texture2D picture, Rect2[] highlights)
    {
        _picture = picture;
        _highlights = highlights;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (_picture is null || Size.X < 1 || Size.Y < 1) return;
        Vector2 original = _picture.GetSize();
        Vector2 fitted = original * Math.Min(Size.X / original.X, Size.Y / original.Y);
        Vector2 origin = (Size - fitted) / 2;
        DrawTextureRect(_picture, new Rect2(origin, fitted), false);
        for (int i = 0; i < _highlights.Length; i++)
        {
            Rect2 spot = new(origin + _highlights[i].Position * fitted, _highlights[i].Size * fitted);
            DrawRect(spot, Gold, false, 1.3f);
            Vector2 anchor = spot.Position;
            DrawCircle(anchor, 8, Gold, true, -1, true);
            DrawString(GetThemeDefaultFont(), anchor + new Vector2(-3.2f, 4), (i + 1).ToString(), HorizontalAlignment.Left, -1, 11, new Color("211b11"));
        }
    }
}
