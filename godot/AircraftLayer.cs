using System.Text.Json;
using Godot;

namespace TerrorOfSky;

internal partial class AircraftLayer : TextureRect
{
    private sealed record Model(ArrayMesh Hull, ArrayMesh? Brake, ArrayMesh? Wing, Vector3 BrakePivot, Vector3 WingPivot, float Span);
    private sealed record Aircraft(Node3D Root, MeshInstance3D Hull, MeshInstance3D? Brake, MeshInstance3D? Wing,
        Dictionary<string, MeshInstance3D> Stores, ShaderMaterial[] Finishes);
    private readonly SubViewport _viewport = new() { TransparentBg = true, OwnWorld3D = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Always, Msaa3D = Viewport.Msaa.Msaa2X };
    private readonly Camera3D _camera = new() { Projection = Camera3D.ProjectionType.Orthogonal, Position = new Vector3(0, 80, 0),
        RotationDegrees = new Vector3(-90, 0, 0), Near = 1f, Far = 160f };
    private readonly Dictionary<int, Aircraft> _planes = [];
    private readonly Dictionary<string, ArrayMesh> _stores = [];
    private readonly Model[] _models;
    private readonly Shader _shader;
    private readonly JsonElement _display;

    public AircraftLayer(Simulation simulation)
    {
        _display = simulation.Display;
        _shader = GD.Load<Shader>("res://aircraft.gdshader");
        _models = simulation.Models().Items().Select((details, i) => LoadModel(simulation.Mesh(i), details)).ToArray();
        foreach (var weapon in _display.Field("missiles").Fields().Concat(_display.Field("groundWeapons").Fields()))
        {
            float[] data = simulation.Store(weapon.Name);
            if (data.Length > 0) _stores.Add(weapon.Name, Mesh(data, 0, data.Length / 10));
        }
        MouseFilter = MouseFilterEnum.Ignore;
        ExpandMode = ExpandModeEnum.IgnoreSize;
        StretchMode = StretchModeEnum.Scale;
    }

    public override void _Ready()
    {
        AddChild(_viewport);
        _viewport.AddChild(_camera);
        Texture = _viewport.GetTexture();
        Resized += ResizeViewport;
        ResizeViewport();
    }

    private void ResizeViewport() => _viewport.Size = new Vector2I(Math.Max(1, (int)Size.X), Math.Max(1, (int)Size.Y));

    private static Model LoadModel(float[] data, JsonElement info)
    {
        int body = info.Id("bodyVertexCount"), wings = info.Id("wingVertexStart"), end = data.Length / 10;
        float[] brake = info.Items("brake").Select(value => value.Num()).ToArray();
        float[] pivot = info.Items("pivot").Select(value => value.Num()).ToArray();
        return new Model(Mesh(data, 0, body), body == wings ? null : Mesh(data, body, wings),
            wings == end ? null : Mesh(data, wings, end), brake.Length > 1 ? new Vector3(0, brake[1], brake[0]) : Vector3.Zero,
            pivot.Length > 1 ? new Vector3(pivot[0], 0, pivot[1]) : Vector3.Zero, info.Num("span"));
    }

    private static ArrayMesh Mesh(float[] data, int begin, int end)
    {
        int count = end - begin;
        var vertices = new Vector3[count];
        var normals = new Vector3[count];
        var colors = new Color[count];
        for (int i = 0; i < count; i++)
        {
            int offset = (i + begin) * 10;
            vertices[i] = new Vector3(data[offset], data[offset + 1], data[offset + 2]);
            normals[i] = new Vector3(data[offset + 3], data[offset + 4], data[offset + 5]).Normalized();
            colors[i] = new Color(data[offset + 6], data[offset + 7], data[offset + 8], data[offset + 9]);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Godot.Mesh.ArrayType.Normal] = normals;
        arrays[(int)Godot.Mesh.ArrayType.Color] = colors;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private ShaderMaterial Finish() => new() { Shader = _shader };

    private static MeshInstance3D SpawnMesh(Node3D parent, ArrayMesh mesh, ShaderMaterial material)
    {
        var node = new MeshInstance3D { Mesh = mesh, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        parent.AddChild(node);
        return node;
    }

    private Aircraft Spawn(Model model)
    {
        var root = new Node3D();
        _viewport.AddChild(root);
        var paint = new ShaderMaterial[] { Finish(), Finish(), Finish(), Finish() };
        if (model.Brake is not null) paint[1].SetShaderParameter("brake_pivot", new Vector2(model.BrakePivot.Y, model.BrakePivot.Z));
        if (model.Wing is not null) paint[2].SetShaderParameter("wing_pivot", new Vector2(model.WingPivot.X, model.WingPivot.Z));
        return new Aircraft(root, SpawnMesh(root, model.Hull, paint[0]),
            model.Brake is null ? null : SpawnMesh(root, model.Brake, paint[1]),
            model.Wing is null ? null : SpawnMesh(root, model.Wing, paint[2]), [], paint);
    }

    public void ShowFrame(JsonElement frame, Vector2 focus, Vector2 span, float time, Func<JsonElement, Vector2> locate)
    {
        _camera.Size = span.Y;
        foreach (JsonElement plane in frame.Items("aircraft"))
        {
            var flight = plane.Field("flight");
            int index = flight.Id("airframe", 0);
            var relative = locate(plane) - focus;
            bool visible = MathF.Abs(relative.X) < span.X / 2 + 32 && MathF.Abs(relative.Y) < span.Y / 2 + 32;
            if (!_planes.TryGetValue(plane.Id(), out var instance))
            {
                if (!visible) continue;
                _planes.Add(plane.Id(), instance = Spawn(_models[index]));
            }
            instance.Root.Visible = visible;
            if (!visible) continue;
            var model = _models[index];
            bool destroyed = plane.Field("destroyedAt").Exists();
            float age = destroyed ? Math.Max(0, time - plane.Num("destroyedAt")) : 0;
            float altitude = flight.Num("altitudeM", _display.Num("flightAltitudeM"));
            float altitudeRatio = Mathf.Clamp(altitude / _display.Num("flightAltitudeM"), 0, 1);
            float fall = destroyed ? Mathf.Clamp(age / Math.Max(.05f, 2.35f * Mathf.Sqrt(altitudeRatio)), 0, 1) : 0;
            float pitchRoll = destroyed ? Mathf.Lerp(flight.Num("bank"), .19f, fall) : flight.Num("bank");
            float heading = flight.Num("heading") + fall * .26f;
            float size = Mathf.Lerp(.64f, 1, altitudeRatio * (1 - fall * fall));
            instance.Root.Position = new Vector3(relative.X, 0, relative.Y);
            instance.Root.Basis = new Basis(Vector3.Up, -heading) * new Basis(Vector3.Back, -pitchRoll);
            instance.Root.Scale = Vector3.One * size;
            float afterburner = destroyed || !flight.On("afterburner") ? 0 : 1;
            foreach (var paint in instance.Finishes)
            {
                paint.SetShaderParameter("afterburner", afterburner);
                paint.SetShaderParameter("wreck_span", destroyed ? model.Span : 0);
            }
            if (instance.Brake is not null) instance.Finishes[1].SetShaderParameter("brake_angle", flight.Num("airbrakeExtension") * Mathf.Pi / 3);
            if (instance.Wing is not null) instance.Finishes[2].SetShaderParameter("sweep", Mathf.DegToRad(Math.Max(0, flight.Num("wingSweep", 20) - 20)));
            var stations = _display.Items("aircraft").ElementAt(index).Field("stations");
            var stores = plane.Field("stores");
            foreach (var (id, node) in instance.Stores) node.Visible = !destroyed && stores.Field(id).Exists();
            if (destroyed) continue;
            foreach (var store in stores.Fields())
            {
                if (instance.Stores.ContainsKey(store.Name) || !_stores.TryGetValue(store.Value.Text(), out var mesh)) continue;
                float[] offset = stations.Field(store.Name).Items().Select(number => number.Num()).ToArray();
                if (offset.Length != 3) continue;
                var mounted = SpawnMesh(instance.Root, mesh, instance.Finishes[3]);
                mounted.Position = new Vector3(offset[0], offset[1], offset[2]);
                instance.Stores.Add(store.Name, mounted);
            }
        }
    }
}
