using LastWave.Config;
using LastWave.Defences;
using LastWave.Flow;
using UnityEngine;

namespace LastWave.UI
{
    /// <summary>
    /// Story 042 (Brief MVP feature 42): the team shop panel, drawn in IMGUI on every machine while <see cref="TeamCash.IsResting"/>
    /// (the rest between levels) and the game is not over. It sits at the right edge under the cash plate, so the upgrade cards
    /// (centred low) stay fully usable at the same time. One art button per item (name and price) with a line of description under
    /// it; a row the team cannot afford or cannot use is drawn greyed, but a click still goes to the server, which answers with the
    /// reason as a toast (also drawn here, even when the shop has just closed). The panel and buttons are registered with
    /// <see cref="UiPointerBlock"/>, so a click never fires a shot. It holds no game state: the server decides every purchase.
    /// Pictures, texts, sizes (reference pixels, see <see cref="UiSkin.Scale"/>) and colours come from <see cref="GameConfig"/>.
    /// Story 049: below the four items a second section sells the slot defences (turret, barricade, mine, heal station): a click starts
    /// choosing a slot (<see cref="DefenceManager.BeginPlacement"/>); the buying itself is the manager's.
    /// </summary>
    /// <example>
    /// Scene object in the Game scene (added by <c>LastWaveSetup.Run</c>); nothing to configure.
    /// </example>
    public sealed class TeamShop : MonoBehaviour
    {
        // Above the health bars, below the end screen (-1000); the cards are at -100 and never overlap this panel.
        private const int GuiDepth = -90;

        private GameConfig _builtFor;
        private string[] _buttonTexts;
        private string[] _descTexts;
        private string[] _defenceButtonTexts;

        private void OnGUI()
        {
            var cash = TeamCash.Current;
            if (cash == null) return;
            GUI.depth = GuiDepth; // every OnGUI call, layout and repaint alike
            var config = GameConfig.Instance;

            if (cash.IsResting && !GameOutcome.IsOver && !PauseMenu.GameplayBlocked) DrawPanel(cash, config);
            DrawToast(cash, config);
        }

        private void DrawPanel(TeamCash cash, GameConfig config)
        {
            RebuildTextIfNeeded(config);
            float s = UiSkin.Scale;
            int count = CashRules.ItemCount;
            float width = config.ShopPanelWidth * s;
            float pad = config.ShopPanelPadding * s;
            float gap = config.ShopRowGap * s;
            float titleHeight = config.ShopTitleFontSize * 1.6f * s;
            float buttonHeight = config.ShopButtonHeight * s;
            float descHeight = config.ShopDescFontSize * 1.6f * s;
            var defences = DefenceManager.Current;
            int defenceCount = defences != null ? DefenceRules.KindCount : 0;
            float sectionHeight = defenceCount * (config.ShopDefenceButtonHeight * s + descHeight + gap);
            float sectionTitle = config.ShopDefenceTitleFontSize * 1.6f * s;
            float height = pad + titleHeight + count * (buttonHeight + descHeight + gap) - gap + pad
                + (defenceCount > 0 ? sectionTitle + sectionHeight : 0f);
            var panel = new Rect(Screen.width - config.ShopPanelRightMargin * s - width, config.ShopPanelTop * s, width, height);
            bool repaint = Event.current.type == EventType.Repaint;
            if (repaint) UiPointerBlock.Register(panel);

            UiSkin.Panel(panel);
            UiSkin.Label(new Rect(panel.x + pad, panel.y + pad * 0.5f, panel.width - 2f * pad, titleHeight), config.ShopTitle,
                config.ShopTitleFontSize, TextAnchor.MiddleCenter, config.UiTextColor, FontStyle.Bold);

            float y = panel.y + pad + titleHeight - pad * 0.5f;
            for (int i = 0; i < count; i++)
            {
                var button = new Rect(panel.x + pad, y, panel.width - 2f * pad, buttonHeight);
                bool ready = cash.IsUsable(i) && cash.Balance >= cash.PriceOf(i);

                var savedColor = GUI.color;
                var savedContent = GUI.contentColor;
                if (!ready)
                {
                    // Greyed, yet still clickable: the server's answer says why (not enough cash, nothing to do).
                    GUI.color = new Color(savedColor.r, savedColor.g, savedColor.b, savedColor.a * config.ShopDisabledAlpha);
                    GUI.contentColor = new Color(savedContent.r, savedContent.g, savedContent.b, savedContent.a * config.ShopDisabledAlpha);
                }
                bool clicked = UiSkin.Button(button, _buttonTexts[i], config.ShopButtonFontSize);
                GUI.color = savedColor;
                GUI.contentColor = savedContent;
                if (clicked) cash.RequestBuy(i);

                UiSkin.Label(new Rect(button.x, button.yMax, button.width, descHeight), _descTexts[i], config.ShopDescFontSize,
                    TextAnchor.UpperCenter, config.ShopDescColor);
                y += buttonHeight + descHeight + gap;
            }

            if (defenceCount == 0) return;
            UiSkin.Label(new Rect(panel.x + pad, y, panel.width - 2f * pad, sectionTitle), config.ShopDefenceTitle,
                config.ShopDefenceTitleFontSize, TextAnchor.MiddleCenter, config.UiTextColor, FontStyle.Bold);
            y += sectionTitle;
            float defenceButtonHeight = config.ShopDefenceButtonHeight * s;
            for (int i = 0; i < defenceCount; i++)
            {
                var button = new Rect(panel.x + pad, y, panel.width - 2f * pad, defenceButtonHeight);
                bool ready = cash.Balance >= defences.PriceOf(i) && defences.FreeSlotCount() > 0;
                var savedColor = GUI.color;
                var savedContent = GUI.contentColor;
                if (!ready)
                {
                    GUI.color = new Color(savedColor.r, savedColor.g, savedColor.b, savedColor.a * config.ShopDisabledAlpha);
                    GUI.contentColor = new Color(savedContent.r, savedContent.g, savedContent.b, savedContent.a * config.ShopDisabledAlpha);
                }
                bool clicked = UiSkin.Button(button, _defenceButtonTexts[i], config.ShopButtonFontSize);
                GUI.color = savedColor;
                GUI.contentColor = savedContent;
                if (clicked) defences.BeginPlacement(i); // a refusal comes back as a toast
                UiSkin.Label(new Rect(button.x, button.yMax, button.width, descHeight), At(config.DefenceDescriptions, i), config.ShopDescFontSize,
                    TextAnchor.UpperCenter, config.ShopDescColor);
                y += defenceButtonHeight + descHeight + gap;
            }
        }

        private static void DrawToast(TeamCash cash, GameConfig config)
        {
            string text = cash.ToastText;
            if (text == null) return;
            float s = UiSkin.Scale;
            float height = config.ShopToastFontSize * 1.6f * s;
            UiSkin.Label(new Rect(0f, config.ShopToastTop * s, Screen.width, height), text, config.ShopToastFontSize,
                TextAnchor.MiddleCenter, cash.ToastIsError ? config.ShopToastErrorColor : config.ShopToastColor, FontStyle.Bold);
        }

        // Button and description texts, built once per config (not per frame).
        private void RebuildTextIfNeeded(GameConfig config)
        {
            if (_builtFor == config) return;
            _builtFor = config;
            int count = CashRules.ItemCount;
            _buttonTexts = new string[count];
            _descTexts = new string[count];
            _defenceButtonTexts = new string[DefenceRules.KindCount];
            for (int i = 0; i < count; i++)
            {
                string name = At(config.ShopNames, i);
                int price = i < (config.ShopPrices?.Length ?? 0) ? config.ShopPrices[i] : 0;
                _buttonTexts[i] = Format(config.ShopButtonFormat, name, price);
                _descTexts[i] = Format(At(config.ShopDescriptions, i), AmountOf(config, i));
            }
            for (int i = 0; i < DefenceRules.KindCount; i++)
            {
                int price = i < (config.DefencePrices?.Length ?? 0) ? config.DefencePrices[i] : 0;
                _defenceButtonTexts[i] = Format(config.ShopButtonFormat, At(config.DefenceNames, i), price);
            }
        }

        // The number each item's description shows: repair percent, extra wall health, revive percent, turret seconds.
        private static int AmountOf(GameConfig config, int item)
        {
            switch ((ShopItem)item)
            {
                case ShopItem.RepairWall: return Mathf.RoundToInt(config.ShopRepairFraction * 100f);
                case ShopItem.WallMaxHealth: return config.ShopWallMaxHealthAdd;
                case ShopItem.RevivePotion: return Mathf.RoundToInt(config.ShopReviveHealthFraction * 100f);
                case ShopItem.Turret: return Mathf.RoundToInt(config.TurretDurationSeconds);
                default: return 0;
            }
        }

        private static string At(string[] texts, int index) =>
            texts != null && index >= 0 && index < texts.Length ? texts[index] : string.Empty;

        private static string Format(string format, params object[] args)
        {
            try { return string.Format(format, args); }
            catch (System.FormatException) { return format; }
        }
    }
}
