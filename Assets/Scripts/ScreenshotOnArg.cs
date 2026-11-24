using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// Run-and-observe capture: Game.exe --scene Game --screenshot C:/abs/game.png --after 60
public class ScreenshotOnArg : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        // Story 021: --open-settings shows the Setting screen over the first scene.
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--open-settings") >= 0) LastWave.UI.SettingsPanel.Open(null);
        // Story 024: --open-pause draws the pause menu over the first scene (no room needed; its buttons do nothing).
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--open-pause") >= 0) LastWave.UI.PauseMenu.ShowSample();
        // Story 022: --page play | howtoplay | select opens that menu page (default: the Main Menu).
        // Story 027: --page freeplay | join opens the Free Play screen or the join page; "play" is the Free Play screen (Play goes straight to it).
        var page = Arg("--page");
        var menu = page == null ? null : FindAnyObjectByType<LastWave.Network.RoomMenu>();
        if (menu != null && (page == "play" || page == "freeplay")) menu.ShowPage(LastWave.Network.RoomMenu.Page.FreePlay);
        if (menu != null && page == "join") menu.ShowPage(LastWave.Network.RoomMenu.Page.Room);
        if (menu != null && page == "howtoplay") menu.ShowPage(LastWave.Network.RoomMenu.Page.HowToPlay);
        // Story 023: --page select draws the character cards with fake picks (layout only, no room).
        if (menu != null && page == "select") menu.ShowSampleSelect();
        // Story 026: --difficulty easy|medium|hard picks the difficulty the host plays (applied by the host's MatchSetup when its
        // session starts; a client ignores it). The Free Play page (story 027) is the real menu.
        ReadMatchArgs();
        // Story 045: --endless makes the host start in Endless (no win; the map wraps 3 -> 1). Combine with --start-level 31 to see a level past 30.
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--endless") >= 0) LastWave.Network.MatchSetup.CommandLineEndless = true;
        // Story 034: --swarm <count> makes every wave spawn <count> enemies (0.1 s apart). Story 050: --start-level <n> starts the host's
        // run at level n (the map follows: levels 11-20 are map 2, 21-30 map 3; the boss of that level comes with it); --start-wave is
        // the same argument under its old name. Host-side and absent in a normal run.
        if (int.TryParse(Arg("--swarm"), out int swarm) && swarm > 0) LastWave.Enemies.WaveManager.DebugSwarmCount = swarm;
        if ((int.TryParse(Arg("--start-level"), out int startLevel) || int.TryParse(Arg("--start-wave"), out startLevel)) && startLevel > 1)
            LastWave.Enemies.WaveManager.DebugStartLevel = startLevel;
        // Story 031: --spawn <charger|spitter|bomber|brute>[:count] makes the host's first wave only that special kind (count
        // default 3). Combine with --start-level and --swarm (the swarm still applies to the later waves). Needs the map to have a
        // row for the kind (map 1 does). Absent in a normal run.
        ReadSpawnArg();
        // Story 047: --camera-x <0..1> holds this machine's camera at that fraction of the map width (0 = left end, 1 = right end;
        // clamped so the view stays on the map); --player-x <0..1> spawns this machine's own player at that fraction of the map
        // width. Each machine reads its own arguments (give them to the host and to a client alike). Absent in a normal run.
        if (float.TryParse(Arg("--camera-x"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float cameraX))
            LastWave.Map.CameraFollow.DebugCameraFraction = Mathf.Clamp01(cameraX);
        if (float.TryParse(Arg("--player-x"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float playerX))
            LastWave.Player.PlayerMovement.DebugSpawnFraction = Mathf.Clamp01(playerX);
        // Story 048: --wall-health <0..1> makes the host's city wall start at that fraction of its health (0.5 = damaged look,
        // 0.2 = destroyed look; the lowest is 0.01 so the game does not end). Give it to the host. Absent in a normal run.
        if (float.TryParse(Arg("--wall-health"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float wallHealth))
            LastWave.Base.BaseHealth.DebugStartFraction = Mathf.Clamp01(wallHealth);
        // Story 043: --drop medkit|power|repair|all puts those pickups on the ground right of the host's player at start (absent in a normal run).
        ReadDropArg();
        // Story 038: --character <1-4> makes the host pick and confirm that character (1 Olive Medic, 2 Desert Mechanic, 3 Slate Gunner,
        // 4 Graphite Guardian) as soon as its session starts. Give it to the host. Absent in a normal run.
        if (int.TryParse(Arg("--character"), out int character) && character >= 1) LastWave.Network.CharacterSelection.DebugHostCharacter = character - 1;
        // Story 039: --fake-downed draws one synthetic downed ally at the far end of the map (this machine only).
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--fake-downed") >= 0) LastWave.UI.DownedAllyArrows.DebugFakeDowned = true;
        // Story 041: --fake-stats fills the end-screen summary with sample numbers for 4 players (host or offline preview; use with --force-outcome win).
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), LastWave.Flow.MatchStats.FakeStatsArgument) >= 0) LastWave.Flow.MatchStats.DebugFakeStats = true;
        // Story 046: --fake-rooms fills the join page's public room list with 3 sample rooms (no service call; their Join shows an error). Use with --page join.
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--fake-rooms") >= 0) LastWave.Network.RoomService.DebugFakeRooms = true;
        if (Arg("--screenshot") == null) return;
        var go = new GameObject(nameof(ScreenshotOnArg));
        DontDestroyOnLoad(go);
        go.AddComponent<ScreenshotOnArg>();
    }

    // Story 026: parses --difficulty into MatchSetup.CommandLineDifficulty. A missing or invalid value is "not given".
    static void ReadMatchArgs()
    {
        string difficulty = Arg("--difficulty");
        var config = LastWave.Config.GameConfig.Instance;
        if (difficulty == null || config == null || config.Difficulties == null) return;
        for (int i = 0; i < config.Difficulties.Length; i++)
            if (string.Equals(config.Difficulties[i].DisplayName, difficulty.Trim(), System.StringComparison.OrdinalIgnoreCase))
                LastWave.Network.MatchSetup.CommandLineDifficulty = i;
        if (LastWave.Network.MatchSetup.CommandLineDifficulty < 0) Debug.LogWarning($"--difficulty {difficulty}: not a difficulty name in GameConfig; ignored.");
    }

    // Story 031: parses --spawn kind[:count]; an unknown kind is a warning and ignored.
    static void ReadSpawnArg()
    {
        string value = Arg("--spawn");
        if (value == null) return;
        string[] parts = value.Split(':');
        if (!System.Enum.TryParse(parts[0].Trim(), true, out LastWave.Config.EnemyKind kind) || !LastWave.Config.EnemyKinds.IsSpecial(kind))
        {
            Debug.LogWarning($"--spawn {value}: expected charger|spitter|bomber|brute[:count]; ignored.");
            return;
        }
        int count = parts.Length > 1 && int.TryParse(parts[1], out int c) && c > 0 ? c : 3;
        LastWave.Enemies.WaveManager.DebugSpawnKind = kind;
        LastWave.Enemies.WaveManager.DebugSpawnCount = count;
    }

    static void ReadDropArg()
    {
        string value = Arg("--drop");
        if (value == null) return;
        var kinds = new System.Collections.Generic.List<LastWave.Items.PickupKind>();
        foreach (var part in value.Split(','))
        {
            switch (part.Trim().ToLowerInvariant())
            {
                case "medkit": kinds.Add(LastWave.Items.PickupKind.Medkit); break;
                case "power": case "powerbox": kinds.Add(LastWave.Items.PickupKind.PowerBox); break;
                case "repair": kinds.Add(LastWave.Items.PickupKind.RepairPart); break;
                case "all":
                    kinds.Add(LastWave.Items.PickupKind.Medkit);
                    kinds.Add(LastWave.Items.PickupKind.PowerBox);
                    kinds.Add(LastWave.Items.PickupKind.RepairPart);
                    break;
                default: Debug.LogWarning($"--drop {part}: expected medkit|power|repair|all; skipped."); break;
            }
        }
        if (kinds.Count > 0) LastWave.Items.PickupDrops.DebugDrop = kinds;
    }

    static string Arg(string name)
    {
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == name) return args[i + 1];
        return null;
    }

    IEnumerator Start()
    {
        var scene = Arg("--scene");
        if (!string.IsNullOrEmpty(scene)) yield return SceneManager.LoadSceneAsync(scene);
        int after = int.TryParse(Arg("--after"), out var n) ? n : 60;
        for (int i = 0; i < after; i++) yield return null;
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(Arg("--screenshot"));
        for (int i = 0; i < 3; i++) yield return null;   // the file is written after the frame
        Application.Quit();
    }
}
