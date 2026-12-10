using System.Text.Json;
using FMOD.Studio;
using HarmonyLib;
using RedLoader;
using SonsSdk;
using SonsSdk.Attributes;
using UnityEngine;

namespace SonsOfTheForestRU;

/// <summary>
/// Russian voice-over for Sons of the Forest (client-side, no game files touched).
///
/// Based on the in-game-verified RuVoiceTest 0.2 "instance watcher": every frame the live instances of each voiced FMOD
/// event are inspected (EventDescription.getInstanceList). A new instance is muted (setVolume 0); when it reaches PLAYING
/// a Russian file is played through FMOD Core at the instance's 3D position with the game's voice volume. The replacement
/// follows pause, position and the volume slider, is stopped when the original is cut short (cutscene skip) or the world
/// is exited, and is replayed when a looping event (bunker announcements) restarts. Events with several random variants
/// get one of their Russian variants at random. Everything runs only on this client: no network traffic, so it is safe
/// in multiplayer (players without the mod simply hear English).
///
/// Turn the voice-over off without uninstalling: UserData/SonsOfTheForestRU.cfg -> enabled = false (also live in game
/// via the RedLoader config menu) or the console command "ruvoice off".
/// </summary>
public class SonsOfTheForestRU : SonsMod, IOnUpdateReceiver
{
    internal static SonsOfTheForestRU Instance;
    private const string Tag = "[SotF-RU]";
    private const string Version = "0.4.0";
    private const int MaxErrors = 20;

    private readonly List<Replacement> _replacements = new();
    private readonly Dictionary<IntPtr, Tracked> _tracked = new();
    private readonly System.Random _rng = new();
    private float _maxDistance = 40f;
    private bool _soundsRegistered;
    private bool _brokenAfterErrors;
    private int _errorCount;
    private Bus _masterBus;
    private bool _masterBusValid;

    private ConfigCategory _cfg;
    private ConfigEntry<bool> _enabled;
    private ConfigEntry<float> _volume;
    private ConfigEntry<bool> _logEvents;

    public SonsOfTheForestRU()
    {
        Instance = this;
    }

    protected override void OnInitializeMod()
    {
        _cfg = ConfigSystem.CreateFileCategory("SonsOfTheForestRU", "Русская озвучка", "SonsOfTheForestRU.cfg");
        _enabled = _cfg.CreateEntry("enabled", true, "Русская озвучка", "Включить русскую озвучку (false = оригинальные голоса)");
        _volume = _cfg.CreateEntry("volume", 1.0f, "Громкость озвучки", "Множитель громкости русских реплик (0.0 - 2.0)");
        _logEvents = _cfg.CreateEntry("log_events", false, "Журнал событий", "Писать в лог все запрошенные голосовые события (диагностика)");
    }

    protected override void OnSdkInitialized()
    {
        try
        {
            LoadVoicePack();
        }
        catch (Exception e)
        {
            RLog.Error($"{Tag} failed to read voicepack.json: {e.Message}");
            _replacements.Clear();
        }
        SdkEvents.OnWorldExited.Subscribe(() => StopAll("world exited"));
        _enabled.OnValueChanged.Subscribe((_, now) =>
        {
            if (!now) StopAll("voice-over switched off", restoreOriginal: true);
            RLog.Msg($"{Tag} Russian voice-over {(now ? "ON" : "OFF")}");
        });
        if (_logEvents.Value)
        {
            try
            {
                var original = AccessTools.Method(typeof(FMOD_StudioSystem), nameof(FMOD_StudioSystem.GetEventDescription),
                    new[] { typeof(string), typeof(bool) });
                HarmonyInstance.Patch(original, prefix: new HarmonyMethod(typeof(VoiceEventLogger), nameof(VoiceEventLogger.Prefix)));
            }
            catch (Exception e)
            {
                RLog.Error($"{Tag} could not patch GetEventDescription for logging: {e.Message}");
            }
        }
        RLog.Msg($"{Tag} v{Version} initialised: {_replacements.Count} voiced event(s), voice-over {(_enabled.Value ? "ON" : "OFF")}");
    }

    private void LoadVoicePack()
    {
        var path = Path.Combine(DataPath, "voicepack.json");
        if (!File.Exists(path))
        {
            RLog.Error($"{Tag} {path} not found - nothing to replace");
            return;
        }
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;
        if (root.TryGetProperty("maxDistance", out var md)) _maxDistance = (float)md.GetDouble();
        foreach (var e in root.GetProperty("entries").EnumerateArray())
        {
            if (e.TryGetProperty("enabled", out var en) && !en.GetBoolean())
                continue;
            var r = new Replacement
            {
                Id = e.GetProperty("id").GetString(),
                Event = e.GetProperty("event").GetString(),
                Gain = e.TryGetProperty("gain", out var g) ? (float)g.GetDouble() : 1f,
            };
            foreach (var f in e.GetProperty("files").EnumerateArray())
                r.Files.Add(f.GetString());
            if (r.Files.Count > 0)
                _replacements.Add(r);
        }
    }

    /// <summary>Registered lazily: SoundTools.CoreSystem is a Lazy that would cache an exception if FMOD weren't ready.</summary>
    private void RegisterSounds()
    {
        var ok = 0;
        foreach (var r in _replacements)
        {
            for (var i = 0; i < r.Files.Count; i++)
            {
                var full = Path.Combine(DataPath, r.Files[i]);
                if (!File.Exists(full))
                {
                    RLog.Error($"{Tag} file not found: {full}");
                    continue;
                }
                var s = SoundTools.RegisterSound($"ru_{r.Id}_{i}", full, true);
                if (s != null && s.isValid())
                {
                    r.Sounds.Add(s);
                    ok++;
                }
                else
                    RLog.Error($"{Tag} FAILED to load {full}");
            }
            r.Loaded = r.Sounds.Count > 0;
        }
        RLog.Msg($"{Tag} {ok} Russian file(s) loaded for {_replacements.Count(x => x.Loaded)} event(s)");
    }

    // ---------------------------------------------------------------- per-frame watcher
    public void OnUpdate()
    {
        if (_brokenAfterErrors || !_enabled.Value || _replacements.Count == 0)
            return;
        try
        {
            Tick();
        }
        catch (Exception e)
        {
            _errorCount++;
            RLog.Error($"{Tag} error #{_errorCount} in update: {e}");
            if (_errorCount >= MaxErrors)
            {
                _brokenAfterErrors = true;
                StopAll("too many errors", restoreOriginal: true);
                RLog.Error($"{Tag} DISABLED after {MaxErrors} errors (game audio is untouched from now on)");
            }
        }
    }

    private void Tick()
    {
        if (!FMOD_StudioSystem.IsValid())
            return;
        var studio = FMOD_StudioSystem._instance;
        if (studio == null)
            return;
        if (!_soundsRegistered)
        {
            if (!FMOD_StudioSystem.HasBanksLoaded)
                return;
            _soundsRegistered = true;
            RegisterSounds();
        }
        var system = studio.System;

        // 1) discover new instances of voiced events
        foreach (var r in _replacements)
        {
            if (!r.Loaded)
                continue;
            if (!r.DescriptionValid)
            {
                if (Time.unscaledTime < r.NextResolveTime)
                    continue;
                r.NextResolveTime = Time.unscaledTime + 5f;
                if (system.getEvent(r.Event, out var desc) == FMOD.RESULT.OK && desc.isValid())
                {
                    r.Description = desc;
                    r.DescriptionValid = true;
                    desc.is3D(out r.Is3D);
                    desc.getLength(out r.LengthMs);
                }
                continue;
            }
            if (r.Description.getInstanceCount(out var count) != FMOD.RESULT.OK || count == 0)
                continue;
            if (r.Description.getInstanceList(out var list) != FMOD.RESULT.OK || list == null)
                continue;
            for (var i = 0; i < list.Length; i++)
            {
                var inst = list[i];
                if (_tracked.ContainsKey(inst.handle))
                    continue;
                inst.getPlaybackState(out var st);
                if (st != PLAYBACK_STATE.STARTING && st != PLAYBACK_STATE.PLAYING)
                    continue;                                   // created-not-started or already ending
                inst.setVolume(0f);
                _tracked[inst.handle] = new Tracked { Instance = inst, Replacement = r, Variant = _rng.Next(r.Sounds.Count) };
            }
        }

        if (_tracked.Count == 0)
            return;

        // 2) drive tracked instances / replacement channels
        var gamePaused = IsGamePaused(system);
        var finished = new List<IntPtr>();
        foreach (var (handle, t) in _tracked)
        {
            var alive = t.Instance.isValid();
            var state = PLAYBACK_STATE.STOPPED;
            if (alive && t.Instance.getPlaybackState(out var s) == FMOD.RESULT.OK) state = s;
            else alive = false;
            if (alive) t.Instance.setVolume(0f);                 // re-apply in case game code changed it

            if (!t.Started)
            {
                // Start on PLAYING (not STARTING): while sample data loads the original stays in STARTING.
                if (alive && state == PLAYBACK_STATE.PLAYING)
                {
                    t.Started = true;
                    t.Channel = Play(t);
                }
                else if (!alive || state == PLAYBACK_STATE.STOPPING || state == PLAYBACK_STATE.STOPPED)
                {
                    finished.Add(handle);
                }
                continue;
            }

            if (alive && (state == PLAYBACK_STATE.PLAYING || state == PLAYBACK_STATE.SUSTAINING))
            {
                t.Instance.getTimelinePosition(out var pos);
                if (pos + 1000 < t.LastPositionMs)
                {
                    // looping event (bunker announcements) jumped back to its start -> play the line again
                    t.Channel?.stop();
                    t.Variant = _rng.Next(t.Replacement.Sounds.Count);
                    t.Channel = Play(t);
                    t.ChannelDone = false;
                    t.Paused = false;
                }
                t.LastPositionMs = pos;
            }

            var originalEnded = !alive || state == PLAYBACK_STATE.STOPPING || state == PLAYBACK_STATE.STOPPED;
            if (originalEnded && !t.OriginalEndHandled)
            {
                t.OriginalEndHandled = true;
                var len = t.Replacement.LengthMs;
                if (len > 0 && t.LastPositionMs < len - 250)
                {
                    t.Channel?.stop();                           // cut short (cutscene skipped / event stopped)
                    finished.Add(handle);
                    continue;
                }
                // finished normally: the Russian line plays to its end
            }

            var channelDone = t.ChannelDone || t.Channel == null ||
                              t.Channel.isPlaying(out var playing) != FMODCustom.RESULT.OK || !playing;
            if (channelDone)
            {
                t.ChannelDone = true;
                if (originalEnded) finished.Add(handle);     // keep a long original muted until it ends
                continue;
            }

            var instPaused = false;
            if (alive) t.Instance.getPaused(out instPaused);
            var paused = gamePaused || instPaused;
            if (paused != t.Paused)
            {
                t.Channel.setPaused(paused);
                t.Paused = paused;
            }
            t.Channel.setVolume(Volume(t));                     // follows the settings slider
            if (alive && t.Replacement.Is3D && t.Instance.get3DAttributes(out var a) == FMOD.RESULT.OK)
            {
                var ch = t.Channel;
                SoundTools.SetPosition(ref ch, a.position.x, a.position.y, a.position.z);
            }
        }
        foreach (var h in finished)
            _tracked.Remove(h);
    }

    private float Volume(Tracked t) => SoundTools.VoiceVolume * t.Replacement.Gain * Mathf.Clamp(_volume.Value, 0f, 2f);

    private bool IsGamePaused(FMOD.Studio.System system)
    {
        var busPaused = false;
        if (!_masterBusValid && system.getBus("bus:/", out var bus) == FMOD.RESULT.OK)
        {
            _masterBus = bus;
            _masterBusValid = true;
        }
        if (_masterBusValid) _masterBus.getPaused(out busPaused);
        return busPaused || Time.timeScale < 0.01f;
    }

    private FMODCustom.Channel Play(Tracked t)
    {
        var r = t.Replacement;
        var sound = r.Sounds[Math.Min(t.Variant, r.Sounds.Count - 1)];
        if (r.Is3D && t.Instance.get3DAttributes(out var a) == FMOD.RESULT.OK)
        {
            var attrs = Audio3dAttributes.FromPosition(a.position.x, a.position.y, a.position.z);
            return SoundTools.PlaySound(sound, attrs, FMODCustom.MODE._3D_WORLDRELATIVE, _maxDistance, Volume(t));
        }
        var ch = SoundTools.PlaySound(sound, Volume(t));
        ch.setMode(FMODCustom.MODE._2D);
        return ch;
    }

    private void StopAll(string reason, bool restoreOriginal = false)
    {
        try
        {
            var n = 0;
            foreach (var t in _tracked.Values)
            {
                if (t.Channel != null) { t.Channel.stop(); n++; }
                if (restoreOriginal && t.Instance.isValid()) t.Instance.setVolume(1f);   // let the English line continue
            }
            _tracked.Clear();
            if (n > 0) RLog.Msg($"{Tag} stopped {n} Russian line(s): {reason}");
        }
        catch (Exception e)
        {
            RLog.Error($"{Tag} StopAll failed: {e.Message}");
        }
    }

    [DebugCommand("ruvoice")]
    private static void VoiceCommand(string args)
    {
        var a = (args ?? "").Trim().ToLowerInvariant();
        var self = Instance;
        if (self == null) return;
        if (a == "on" || a == "off")
        {
            self._enabled.Value = a == "on";
            ConfigSystem.Save();
        }
        RLog.Msg($"{Tag} v{Version}: voice-over {(self._enabled.Value ? "ON" : "OFF")}, {self._replacements.Count} event(s), " +
                 $"{self._tracked.Count} playing now, volume x{self._volume.Value:0.00}");
    }

    // ---------------------------------------------------------------- types
    private class Replacement
    {
        public string Id, Event;
        public readonly List<string> Files = new();
        public readonly List<FMODCustom.Sound> Sounds = new();
        public float Gain = 1f;
        public bool Loaded;
        public EventDescription Description;
        public bool DescriptionValid;
        public bool Is3D;
        public int LengthMs;
        public float NextResolveTime;
    }

    private class Tracked
    {
        public EventInstance Instance;
        public Replacement Replacement;
        public int Variant;
        public bool Started;
        public bool Paused;
        public bool OriginalEndHandled;
        public bool ChannelDone;
        public int LastPositionMs;
        public FMODCustom.Channel Channel;
    }
}

/// <summary>Logs voice / cutscene event requests that go through the game's FMOD wrapper (diagnostics only).</summary>
internal static class VoiceEventLogger
{
    private static readonly HashSet<string> Seen = new(StringComparer.OrdinalIgnoreCase);

    public static void Prefix(string __0)
    {
        try
        {
            if (string.IsNullOrEmpty(__0))
                return;
            var p = __0;
            if (p.IndexOf("/VO/", StringComparison.OrdinalIgnoreCase) < 0 &&
                p.IndexOf("InGame Sequences", StringComparison.OrdinalIgnoreCase) < 0 &&
                p.IndexOf("Intro_Events", StringComparison.OrdinalIgnoreCase) < 0)
                return;
            if (Seen.Add(p))
                RLog.Msg($"[SotF-RU] VO event requested: {p}");
        }
        catch
        {
            // never let diagnostics break the game's audio call
        }
    }
}
