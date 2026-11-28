using System.Collections.Generic;
using LastWave.Config;
using LastWave.Enemies;
using LastWave.Flow;
using LastWave.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LastWave.Audio
{
    /// <summary>2026-11-29: every sound effect the game plays. The file each one loads is set in <see cref="GameConfig.Sounds"/>.</summary>
    public enum SoundId
    {
        /// <summary>Any menu or HUD button is clicked.</summary>
        UiClick,
        /// <summary>A player's shot was accepted (every machine).</summary>
        Shoot,
        /// <summary>A bullet hit an enemy.</summary>
        BulletHit,
        /// <summary>An enemy starts a hit on a player or the wall.</summary>
        EnemyAttack,
        /// <summary>A normal or special enemy (not a Bomber or a boss) was killed.</summary>
        EnemyDeath,
        /// <summary>A Bomber blew up.</summary>
        BomberExplode,
        /// <summary>A Spitter spat a glob of acid.</summary>
        SpitterSpit,
        /// <summary>A mini-boss appeared.</summary>
        MiniBossRoar,
        /// <summary>A boss appeared.</summary>
        BossRoar,
        /// <summary>A mini-boss or boss was killed.</summary>
        BossDeath,
        /// <summary>The wall lost health.</summary>
        WallHit,
        /// <summary>The wall changed to its damaged look.</summary>
        WallCrack,
        /// <summary>The wall was destroyed.</summary>
        WallDestroyed,
        /// <summary>A player lost health.</summary>
        PlayerHurt,
        /// <summary>A player went down.</summary>
        PlayerDown,
        /// <summary>A downed player got back up (revived).</summary>
        PlayerRevive,
        /// <summary>Repeats while a player repairs the wall.</summary>
        Repair,
        /// <summary>A player took a medkit.</summary>
        Medkit,
        /// <summary>A new level starts.</summary>
        WaveStart,
        /// <summary>The level is cleared and this player's upgrade cards appear.</summary>
        RestStart,
        /// <summary>The team won.</summary>
        Victory,
        /// <summary>The team lost.</summary>
        Defeat,
    }

    /// <summary>
    /// 2026-11-29: plays the game's sound effects and music. One object for the whole session, made on start. Sounds are files
    /// under <c>Assets/Resources/Audio/</c> (wav, ogg or mp3, named in <see cref="GameConfig.Sounds"/> and the music fields);
    /// a missing file is silent, so the game runs before the sounds exist. Effects are started where the game already shows the
    /// event on every machine (RPCs and synced values), so everyone in the room hears the same thing. Effects use the Effects
    /// slider, music the Music slider; Master scales everything (<see cref="SettingsPanel"/>).
    /// </summary>
    /// <example><code>GameAudio.Play(SoundId.BulletHit, hitPosition);</code></example>
    public sealed class GameAudio : MonoBehaviour
    {
        private const string Folder = "Audio/";
        private const int VoiceCount = 12;

        private static GameAudio _instance;
        private static readonly Dictionary<string, AudioClip> Clips = new Dictionary<string, AudioClip>();
        private static readonly HashSet<string> Missing = new HashSet<string>();
        private static readonly Dictionary<SoundId, float> LastPlayed = new Dictionary<SoundId, float>();

        private AudioSource[] _voices;
        private int _nextVoice;
        private AudioSource _music;
        private string _musicFile;     // the track that should be playing ("" = none)
        private float _fade = 1f;       // 0..1 volume of the current track while switching
        private string _pendingFile;    // the track to start once the fade-out is done
        private float _nextMusicCheck;
        private WaveManager _waves;
        private int _lastWave;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            Clips.Clear();
            Missing.Clear();
            LastPlayed.Clear();
            if (_instance != null) return;
            var go = new GameObject(nameof(GameAudio));
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<GameAudio>();
        }

        private void Awake()
        {
            _voices = new AudioSource[VoiceCount];
            for (int i = 0; i < VoiceCount; i++)
            {
                _voices[i] = gameObject.AddComponent<AudioSource>();
                _voices[i].playOnAwake = false;
                _voices[i].spatialBlend = 0f;
            }
            _music = gameObject.AddComponent<AudioSource>();
            _music.playOnAwake = false;
            _music.loop = true;
            _music.spatialBlend = 0f;
            _musicFile = string.Empty;
            SceneManager.activeSceneChanged += HandleSceneChanged;
        }

        private void OnDestroy()
        {
            SceneManager.activeSceneChanged -= HandleSceneChanged;
            if (_instance == this) _instance = null;
        }

        private void HandleSceneChanged(Scene from, Scene to)
        {
            _waves = null;
            _lastWave = 0;
            _nextMusicCheck = 0f;
        }

        /// <summary>Plays a sound effect heard the same everywhere (UI, wave and result sounds).</summary>
        /// <param name="id">Which sound.</param>
        public static void Play(SoundId id) => PlayAt(id, null);

        /// <summary>
        /// Plays a sound effect that happened at a world position: full volume on screen, fading out to
        /// <see cref="GameConfig.SoundOffscreenFadeDistance"/> world units beyond the camera's view.
        /// </summary>
        /// <param name="id">Which sound.</param>
        /// <param name="position">Where it happened (world units).</param>
        public static void Play(SoundId id, Vector2 position) => PlayAt(id, position);

        private static void PlayAt(SoundId id, Vector2? position)
        {
            if (_instance == null) return;
            var config = GameConfig.Instance;
            var row = config.GetSound(id);
            if (row == null || string.IsNullOrEmpty(row.File) || row.Volume <= 0f) return;
            float now = Time.unscaledTime;
            if (LastPlayed.TryGetValue(id, out float last) && now - last < row.MinInterval) return; // many at once: one sound
            var clip = Load(row.File);
            if (clip == null) return;
            float volume = row.Volume * SettingsPanel.SfxVolume * (position.HasValue ? OnScreenFactor(position.Value, config) : 1f);
            if (volume <= 0.001f) return;
            LastPlayed[id] = now;
            var voice = _instance._voices[_instance._nextVoice];
            _instance._nextVoice = (_instance._nextVoice + 1) % VoiceCount;
            voice.pitch = 1f + Random.Range(-row.PitchJitter, row.PitchJitter);
            voice.PlayOneShot(clip, volume);
        }

        // 1 inside the camera's view, falling to 0 at SoundOffscreenFadeDistance beyond its edge (no camera: 1).
        private static float OnScreenFactor(Vector2 position, GameConfig config)
        {
            var camera = Camera.main;
            if (camera == null || !camera.orthographic) return 1f;
            Vector2 centre = camera.transform.position;
            float halfH = camera.orthographicSize, halfW = halfH * camera.aspect;
            float dx = Mathf.Max(0f, Mathf.Abs(position.x - centre.x) - halfW);
            float dy = Mathf.Max(0f, Mathf.Abs(position.y - centre.y) - halfH);
            float outside = Mathf.Sqrt(dx * dx + dy * dy);
            if (config.SoundOffscreenFadeDistance <= 0f) return outside > 0f ? 0f : 1f;
            return Mathf.Clamp01(1f - outside / config.SoundOffscreenFadeDistance);
        }

        // Loaded once per file; a missing file is remembered (and logged once) so it is not looked up every time.
        private static AudioClip Load(string file)
        {
            if (Clips.TryGetValue(file, out var clip)) return clip;
            if (Missing.Contains(file)) return null;
            clip = Resources.Load<AudioClip>(Folder + file);
            if (clip == null)
            {
                Missing.Add(file);
                Debug.Log($"GameAudio: Assets/Resources/{Folder}{file} (.wav, .ogg or .mp3) not found; that sound is silent.");
                return null;
            }
            Clips[file] = clip;
            return clip;
        }

        private void Update()
        {
            var config = GameConfig.Instance;
            WatchWaves();
            if (Time.unscaledTime >= _nextMusicCheck)
            {
                _nextMusicCheck = Time.unscaledTime + 0.5f;
                string want = WantedTrack(config);
                if (want != _musicFile && want != _pendingFile) SwitchTo(want);
            }
            StepMusic(config);
        }

        // A new level on this machine (the level number arrives on every machine) plays the wave horn once.
        private void WatchWaves()
        {
            if (_waves == null)
            {
                if (SceneManager.GetActiveScene().name != GameConfig.Instance.GameSceneName) return;
                _waves = FindFirstObjectByType<WaveManager>();
                if (_waves == null) return;
                _lastWave = _waves.CurrentWave;
            }
            int wave = _waves.CurrentWave;
            if (wave > _lastWave && wave > 0 && !GameOutcome.IsOver) Play(SoundId.WaveStart);
            _lastWave = wave;
        }

        // Menu scene: menu music. Game scene: battle music, boss music while a boss is alive, none once the game is over.
        private string WantedTrack(GameConfig config)
        {
            if (SceneManager.GetActiveScene().name != config.GameSceneName) return config.MusicMenuFile;
            if (GameOutcome.IsOver) return string.Empty;
            var enemies = Enemy.All;
            for (int i = 0; i < enemies.Count; i++)
            {
                var enemy = enemies[i];
                if (enemy != null && !enemy.Died && enemy.Kind == EnemyKind.Boss) return config.MusicBossFile;
            }
            return config.MusicBattleFile;
        }

        private void SwitchTo(string file)
        {
            _pendingFile = file ?? string.Empty;
            if (!_music.isPlaying) _fade = 0f; // nothing playing: start the new track at once
        }

        // Fades the current track out, starts the pending one, fades it in; volume follows the Music slider live.
        private void StepMusic(GameConfig config)
        {
            float step = config.MusicFadeSeconds > 0f ? Time.unscaledDeltaTime / config.MusicFadeSeconds : 1f;
            if (_pendingFile != null)
            {
                _fade = Mathf.Max(0f, _fade - step);
                if (_fade <= 0f)
                {
                    _musicFile = _pendingFile;
                    _pendingFile = null;
                    _music.Stop();
                    var clip = string.IsNullOrEmpty(_musicFile) ? null : Load(_musicFile);
                    if (clip != null)
                    {
                        _music.clip = clip;
                        _music.Play();
                    }
                }
            }
            else
            {
                _fade = Mathf.Min(1f, _fade + step);
            }
            _music.volume = _fade * config.MusicLevel * SettingsPanel.MusicVolume;
        }

        /// <summary>The game ended (every machine): the music stops and the result sting plays. Called by <see cref="GameOutcome"/>.</summary>
        /// <param name="result">The new result; <see cref="GameResult.None"/> (restart) plays nothing.</param>
        public static void OnOutcome(GameResult result)
        {
            if (result == GameResult.None) return;
            Play(result == GameResult.Win ? SoundId.Victory : SoundId.Defeat);
            if (_instance != null) _instance._nextMusicCheck = 0f;
        }
    }
}
