using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

// Run-and-observe capture: Game.exe --scene Shop --screenshot C:/abs/shop.png --after 60
public class ScreenshotOnArg : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        // Story 021: --open-settings shows the Setting screen over the first scene.
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--open-settings") >= 0) LastWave.UI.SettingsPanel.Open(null);
        // Story 024: --open-pause draws the pause menu over the first scene (no room needed; its buttons do nothing).
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "--open-pause") >= 0) LastWave.UI.PauseMenu.ShowSample();
        // Story 027: saved-progress test args (a normal run has none of them, so nothing changes):
        // --progress-reset clears the saved progress (only map 1 open); --unlock-all opens every map; --unlock <n> opens maps 1 to n;
        // --unlock-demo makes the end screen show the unlock line for map 2 without saving (use with --scene Game --force-outcome win).
        // Applied in this order, so "--progress-reset --unlock 2" gives exactly maps 1 and 2.
        var args = System.Environment.GetCommandLineArgs();
        if (System.Array.IndexOf(args, "--progress-reset") >= 0) LastWave.Progress.PlayerProgress.Reset();
        if (System.Array.IndexOf(args, "--unlock-all") >= 0) LastWave.Progress.PlayerProgress.SetHighestUnlocked(int.MaxValue);
        if (int.TryParse(Arg("--unlock"), out int unlockCount) && unlockCount >= 1) LastWave.Progress.PlayerProgress.SetHighestUnlocked(unlockCount - 1);
        if (System.Array.IndexOf(args, "--unlock-demo") >= 0) LastWave.Progress.PlayerProgress.ShowUnlockSample(1);
        // Story 022: --page play | howtoplay | select opens that menu page (default: the Main Menu).
        // Story 027: --page freeplay | join opens the Free Play screen or the join page; "play" is the Free Play screen (Play goes straight to it).
        var page = Arg("--page");
        var menu = page == null ? null : FindAnyObjectByType<LastWave.Network.RoomMenu>();
        if (menu != null && (page == "play" || page == "freeplay")) menu.ShowPage(LastWave.Network.RoomMenu.Page.FreePlay);
        if (menu != null && page == "join") menu.ShowPage(LastWave.Network.RoomMenu.Page.Room);
        if (menu != null && page == "howtoplay") menu.ShowPage(LastWave.Network.RoomMenu.Page.HowToPlay);
        // Story 023: --page select draws the character cards with fake picks (layout only, no room).
        if (menu != null && page == "select") menu.ShowSampleSelect();
        // Story 026: --map 1-3 --difficulty easy|medium|hard picks the match the host plays (applied by the
        // host's MatchSetup when its session starts; a client ignores it). The Free Play page (story 027) is the real menu.
        ReadMatchArgs();
        // Story 034: --swarm <count> makes every wave spawn <count> enemies (0.1 s apart); --start-wave <n> starts the host's
        // waves at wave n (the boss of that wave comes with it). Both are host-side and absent in a normal run.
        if (int.TryParse(Arg("--swarm"), out int swarm) && swarm > 0) LastWave.Enemies.WaveManager.DebugSwarmCount = swarm;
        if (int.TryParse(Arg("--start-wave"), out int startWave) && startWave > 1) LastWave.Enemies.WaveManager.DebugStartWave = startWave;
        // Story 031: --spawn <charger|spitter|bomber|brute>[:count] makes the host's first wave only that special kind (count
        // default 3). Combine with --start-wave and --swarm (the swarm still applies to the later waves). Needs the map to have a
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
        if (Arg("--screenshot") == null) return;
        var go = new GameObject(nameof(ScreenshotOnArg));
        DontDestroyOnLoad(go);
        go.AddComponent<ScreenshotOnArg>();
    }

    // Story 026: parses the match arguments into MatchSetup.CommandLineChoice. A missing or invalid value is "not given".
    static void ReadMatchArgs()
    {
        string map = Arg("--map"), difficulty = Arg("--difficulty");
        if (map == null && difficulty == null) return;
        var config = LastWave.Config.GameConfig.Instance;
        var choice = new LastWave.Network.MatchChoice { Map = -1, Difficulty = -1 };
        if (int.TryParse(map, out int m) && m >= 1) choice.Map = m - 1;
        else if (map != null) Debug.LogWarning($"--map {map}: expected a number from 1; ignored.");
        if (difficulty != null && config != null && config.Difficulties != null)
        {
            for (int i = 0; i < config.Difficulties.Length; i++)
                if (string.Equals(config.Difficulties[i].DisplayName, difficulty.Trim(), System.StringComparison.OrdinalIgnoreCase)) choice.Difficulty = i;
            if (choice.Difficulty < 0) Debug.LogWarning($"--difficulty {difficulty}: not a difficulty name in GameConfig; ignored.");
        }
        LastWave.Network.MatchSetup.CommandLineChoice = choice;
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
