using LastWave.Config;
using UnityEngine;

namespace LastWave.Progress
{
    /// <summary>
    /// Story 027: the player's saved progress on THIS machine: the highest unlocked map (PlayerPrefs). Map 1 is open from the
    /// start; winning a map in Free Play unlocks the next one (<see cref="RecordMapWin"/>, called by <c>GameOutcome</c> on the
    /// host or solo machine only, so a joining client's machine never unlocks from a win it did not host). Stage wins
    /// (Campaign, story 028) do not call it. Two copies of the game on one PC share the same saved value.
    /// </summary>
    /// <example>
    /// <code>
    /// bool open = PlayerProgress.IsMapUnlocked(1);             // is map 2 playable?
    /// PlayerProgress.RecordMapWin(0);                           // won map 1: opens map 2 (once)
    /// </code>
    /// </example>
    public static class PlayerProgress
    {
        private const string HighestMapKey = "LastWave.HighestUnlockedMap";

        private static int _highest = -1; // cached; -1 = not read yet
        private static bool _sample; // --unlock-demo: the shown line survives the forced result

        /// <summary>Index of the map unlocked by the win being shown on the end screen; -1 when the last win unlocked nothing (or no win yet).</summary>
        public static int NewlyUnlockedMap { get; private set; } = -1;

        // Domain reload is off in the editor: statics survive Stop/Play, so clear them at the start of every run.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _highest = -1;
            NewlyUnlockedMap = -1;
            _sample = false;
        }

        /// <summary>Index into <see cref="GameConfig.Maps"/> of the last map the player may play (0 = only map 1).</summary>
        public static int HighestUnlockedMap
        {
            get
            {
                if (_highest < 0) _highest = Mathf.Clamp(PlayerPrefs.GetInt(HighestMapKey, 0), 0, MaxIndex());
                return _highest;
            }
        }

        /// <summary>True when the map at <paramref name="map"/> (index into <see cref="GameConfig.Maps"/>) may be played on this machine.</summary>
        /// <param name="map">Map index.</param>
        public static bool IsMapUnlocked(int map) => map >= 0 && map <= HighestUnlockedMap;

        /// <summary>
        /// A map was won in Free Play. When it is the highest unlocked one and a next map exists, unlocks the next map, saves it
        /// and sets <see cref="NewlyUnlockedMap"/>; otherwise sets it to -1. Returns true when a map was unlocked.
        /// </summary>
        /// <param name="map">Index of the map that was won.</param>
        public static bool RecordMapWin(int map)
        {
            NewlyUnlockedMap = -1;
            if (map != HighestUnlockedMap || map + 1 > MaxIndex()) return false;
            SetHighestUnlocked(map + 1);
            NewlyUnlockedMap = map + 1;
            return true;
        }

        /// <summary>Forgets the unlock message (a new game or Restart starts).</summary>
        public static void ClearNewlyUnlocked() { if (!_sample) NewlyUnlockedMap = -1; }

        /// <summary>Sets and saves the highest unlocked map (clamped to the config). Used by the command-line test args.</summary>
        /// <param name="map">Map index, 0 = only map 1.</param>
        public static void SetHighestUnlocked(int map)
        {
            _highest = Mathf.Clamp(map, 0, MaxIndex());
            PlayerPrefs.SetInt(HighestMapKey, _highest);
            PlayerPrefs.Save();
        }

        /// <summary>Clears the saved progress: only map 1 is open again.</summary>
        public static void Reset()
        {
            PlayerPrefs.DeleteKey(HighestMapKey);
            PlayerPrefs.Save();
            _highest = 0;
            NewlyUnlockedMap = -1;
        }

        /// <summary>Capture help (<c>--unlock-demo</c>): makes the end screen show the unlock line for <paramref name="map"/> without saving anything.</summary>
        /// <param name="map">Map index to announce.</param>
        public static void ShowUnlockSample(int map) { NewlyUnlockedMap = map; _sample = true; }

        private static int MaxIndex()
        {
            var maps = GameConfig.Instance.Maps;
            return maps != null && maps.Length > 0 ? maps.Length - 1 : 0;
        }
    }
}
