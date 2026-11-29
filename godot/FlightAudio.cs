using System.Text.Json;
using Godot;

namespace TerrorOfSky;

internal partial class FlightAudio : Node
{
    private readonly AudioStreamPlayer _engine = new();
    private readonly AudioStreamPlayer _speech = new();
    private readonly List<AudioStreamPlayer> _effects = [];
    private readonly Dictionary<string, AudioStreamWav> _sounds = [];
    private bool _enabled = true, _paused;
    private float _volumeDb;
    private int _voiceModel = -1;
    private bool _strain, _fuel;
    private float _lastTick = -1, _nextWarning, _nextGun, _nextVoice;

    public override void _Ready()
    {
        AddChild(_engine);
        AddChild(_speech);
        for (int i = 0; i < 6; i++) { var player = new AudioStreamPlayer(); _effects.Add(player); AddChild(player); }
        if (AudioServer.GetDriverName() == "Dummy") return;
        _sounds["engine"] = Synthesize(1f, (t, n) => MathF.Sin(t * Mathf.Tau * 61) * .38f +
            MathF.Sin(t * Mathf.Tau * 91) * .10f + MathF.Sin(t * Mathf.Tau * 204) * .06f + n * .14f, true);
        _sounds["fire"] = Synthesize(.16f, (t, n) => n * MathF.Exp(-t * 24) + .27f * MathF.Sin(t * Mathf.Tau * 106) * MathF.Exp(-t * 17));
        _sounds["launch"] = Synthesize(.42f, (t, n) => MathF.Exp(-t * 8) * (n * .85f + .16f * MathF.Sin(Mathf.Tau * (t * 108 - 65 * t * t))));
        _sounds["blast"] = Synthesize(.75f, (t, n) => MathF.Exp(-t * 7) * (.37f * n + .70f * MathF.Sin(Mathf.Tau * 56 * MathF.Sqrt(t + .02f))));
        _sounds["scan"] = Signal(.07f, 715, 782, 1);
        _sounds["lock"] = Signal(.24f, 1320, 1130, 2);
        _sounds["warning"] = Signal(.35f, 1660, 1250, 4);
        _sounds["soviet-lock"] = Signal(.26f, 835, 625, 3);
        _engine.Stream = _sounds["engine"];
        _engine.VolumeDb = -30;
        _engine.Play();
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (!enabled) { _speech.Stop(); foreach (var source in _effects) source.Stop(); }
        ApplyPause();
    }

    public void SetPaused(bool paused)
    {
        _paused = paused;
        ApplyPause();
    }

    public void SetVolume(float volume)
    {
        _volumeDb = volume == 0 ? -80 : Mathf.LinearToDb(volume);
        _engine.VolumeDb = Math.Min(_engine.VolumeDb, -28 + _volumeDb);
    }

    private void ApplyPause()
    {
        foreach (var source in _effects.Append(_speech).Append(_engine)) source.StreamPaused = !_enabled || _paused;
    }

    public void StopAll()
    {
        foreach (var source in _effects.Append(_speech).Append(_engine))
        {
            source.Stop();
            source.Stream = null;
        }
        foreach (var sound in _sounds.Values) sound.Dispose();
        _sounds.Clear();
    }

    public override void _ExitTree() => StopAll();

    public void ShowFrame(JsonElement frame, JsonElement receiver, List<RadarWarning> warnings, float time)
    {
        if (_engine.Stream is null || !_enabled || _paused) { _lastTick = frame.Num("time"); return; }
        var flight = receiver.Field("flight");
        bool alive = !receiver.Field("destroyedAt").Exists();
        float throttle = alive ? flight.Num("throttle") : 0;
        float power = alive ? flight.Field("damage").Num("power", 1) : 0;
        _engine.PitchScale = .8f + throttle * .72f + (flight.On("afterburner") ? .18f : 0);
        _engine.VolumeDb = Mathf.Lerp(_engine.VolumeDb, _volumeDb + (alive ? -33 + 5 * throttle * power : -65), .13f);

        float tick = frame.Num("time");
        if (tick > _lastTick)
        {
            PlayNew(frame.Items("explosions"), receiver, "time", "blast", -10);
            PlayNew(frame.Items("missiles").Concat(frame.Items("groundOrdnance").Where(shot => shot.Text("type") != "GB-P"))
                .Concat(frame.Items("defenseShots").Where(shot => shot.Text("kind") == "missile")), receiver, "bornAt", "launch", -16);
            bool gun = frame.Items("cannonTracers").Any(shot => shot[4].Num() > _lastTick &&
               new Vector2(shot[0].Num(), shot[1].Num()).DistanceTo(flight.Point()) < 175);
            if (gun && time >= _nextGun) { Play("fire", -21); _nextGun = time + .08f; }
            _lastTick = tick;
        }
        if (!alive) return;

        int model = flight.Id("airframe", 0);
        if (model != _voiceModel) { _voiceModel = model; _fuel = _strain = false; }
        var alert = warnings.OrderByDescending(item => item.Level).ThenBy(item => item.Range).FirstOrDefault();
        if (alert.Level > 0 && time >= _nextWarning)
        {
            Play(alert.Level switch { 3 => "warning", 2 => model == 1 ? "soviet-lock" : "lock", _ => "scan" }, alert.Level == 1 ? -28 : -19);
            _nextWarning = time + (alert.Level == 3 ? .48f : alert.Level == 2 ? .75f : 1.4f);
        }
        if (time < _nextVoice || _speech.Playing) return;
        if (model == 1 && alert.Level == 3)
        {
            float angle = Mathf.RadToDeg(alert.Angle);
            string side = Math.Abs(angle) < 45 ? "front" : Math.Abs(angle) >= 135 ? "rear" : angle < 0 ? "left" : "right";
            Speak($"su27-missile-{side}.wav", time + 2.6f);
        }
        else if (flight.Num("fuel", 1) <= .23f && !_fuel && model is 1 or 2)
        {
            _fuel = true;
            Speak(model == 1 ? "su27-low-fuel.wav" : "f14-bingo.wav", time + 1.6f);
        }
        else if (!_strain && flight.Num("loadFactor") >= 8.6f && model is 0 or 1)
        {
            _strain = true;
            Speak(model == 1 ? "su27-over-g.wav" : "f15-over-g.wav", time + 1.6f);
        }
        if (flight.Num("loadFactor") < 6) _strain = false;
        if (flight.Num("fuel", 1) > .3f) _fuel = false;
    }

    private void PlayNew(IEnumerable<JsonElement> events, JsonElement receiver, string clock, string sound, float baseDb)
    {
        Vector2 listener = receiver.Field("flight").Point();
        float distance = events.Where(item => item.Num(clock) > _lastTick).Select(item => item.Point().DistanceTo(listener)).DefaultIfEmpty(2500).Min();
        if (distance < 1700) Play(sound, baseDb - distance * .018f);
    }

    private void Speak(string file, float next)
    {
        if (!_sounds.TryGetValue(file, out var audio)) _sounds.Add(file, audio = AudioStreamWav.LoadFromBuffer(SourceAssets.Bytes(file)));
        _speech.Stream = audio;
        _speech.VolumeDb = Math.Max(-80, -12 + _volumeDb);
        _speech.Play();
        _nextVoice = next;
    }

    private void Play(string key, float volume)
    {
        var channel = _effects.FirstOrDefault(player => !player.Playing);
        if (channel is null) return;
        channel.Stream = _sounds[key];
        channel.VolumeDb = Math.Max(-80, volume + _volumeDb);
        channel.Play();
    }

    private static AudioStreamWav Signal(float seconds, float start, float end, int bursts) => Synthesize(seconds, (t, _) =>
        (t / seconds * bursts % 1 < .6f ? 1 : 0) * MathF.Sin(Mathf.Tau * (start * t + (end - start) * t * t / (2 * seconds))) * .4f);

    private static AudioStreamWav Synthesize(float seconds, Func<float, float, float> signal, bool loop = false)
    {
        const int rate = 24000;
        int count = (int)(rate * seconds);
        var samples = new byte[count * 2];
        var random = new Random(4070);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / rate;
            float gain = loop ? 1 : Math.Min(1, Math.Min(t, seconds - t) * 220);
            short sample = (short)(short.MaxValue * Mathf.Clamp(signal(t, random.NextSingle() * 2 - 1) * gain, -1, 1));
            samples[2 * i] = (byte)sample;
            samples[2 * i + 1] = (byte)(sample >> 8);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Data = samples,
            LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled, LoopEnd = count };
    }
}
