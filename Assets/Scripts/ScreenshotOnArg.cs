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
        // Story 022: --page play | howtoplay | select opens that menu page (default: the Main Menu).
        var page = Arg("--page");
        var menu = page == null ? null : FindAnyObjectByType<LastWave.Network.RoomMenu>();
        if (menu != null && page == "play") menu.ShowPage(LastWave.Network.RoomMenu.Page.Room);
        if (menu != null && page == "howtoplay") menu.ShowPage(LastWave.Network.RoomMenu.Page.HowToPlay);
        // Story 023: --page select draws the character cards with fake picks (layout only, no room).
        if (menu != null && page == "select") menu.ShowSampleSelect();
        // Story 026: --map 1-3 --stage 1-5|free --difficulty easy|medium|hard picks the match the host plays (applied by the
        // host's MatchSetup when its session starts; a client ignores it). Stories 027/028 add the real menus.
        ReadMatchArgs();
        if (Arg("--screenshot") == null) return;
        var go = new GameObject(nameof(ScreenshotOnArg));
        DontDestroyOnLoad(go);
        go.AddComponent<ScreenshotOnArg>();
    }

    // Story 026: parses the match arguments into MatchSetup.CommandLineChoice. A missing or invalid value is "not given".
    static void ReadMatchArgs()
    {
        string map = Arg("--map"), stage = Arg("--stage"), difficulty = Arg("--difficulty");
        if (map == null && stage == null && difficulty == null) return;
        var config = LastWave.Config.GameConfig.Instance;
        var choice = new LastWave.Network.MatchChoice { Map = -1, Stage = -2, Difficulty = -1 };
        if (int.TryParse(map, out int m) && m >= 1) choice.Map = m - 1;
        else if (map != null) Debug.LogWarning($"--map {map}: expected a number from 1; ignored.");
        if (stage != null && stage.Trim().ToLowerInvariant() == "free") choice.Stage = LastWave.Network.MatchSetup.FreePlayStage;
        else if (int.TryParse(stage, out int s) && s >= 1) choice.Stage = s - 1;
        else if (stage != null) Debug.LogWarning($"--stage {stage}: expected a number from 1 or 'free'; ignored.");
        if (difficulty != null && config != null && config.Difficulties != null)
        {
            for (int i = 0; i < config.Difficulties.Length; i++)
                if (string.Equals(config.Difficulties[i].DisplayName, difficulty.Trim(), System.StringComparison.OrdinalIgnoreCase)) choice.Difficulty = i;
            if (choice.Difficulty < 0) Debug.LogWarning($"--difficulty {difficulty}: not a difficulty name in GameConfig; ignored.");
        }
        LastWave.Network.MatchSetup.CommandLineChoice = choice;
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
