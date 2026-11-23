using LastWave.Config;
using LastWave.Network;
using UnityEngine;

namespace LastWave.Defences
{
    /// <summary>The four slot defences of story 049, in the order of the <see cref="GameConfig"/> defence arrays.</summary>
    public enum DefenceKind : byte
    {
        /// <summary>Auto-fires at the nearest enemy in range with the players' bullet.</summary>
        Turret = 0,
        /// <summary>Blocks enemy movement; enemies must destroy it.</summary>
        Barricade = 1,
        /// <summary>Single use: explodes when an enemy steps on it.</summary>
        Mine = 2,
        /// <summary>Heals players standing close.</summary>
        HealStation = 3,
    }

    /// <summary>The server's answer to a place or sell request.</summary>
    public enum DefenceResult : byte
    {
        /// <summary>Bought and placed.</summary>
        Placed = 0,
        /// <summary>Sold and paid back.</summary>
        Sold = 1,
        /// <summary>No rest right now, or the game is over.</summary>
        Closed = 2,
        /// <summary>The team has less cash than the price.</summary>
        NotEnoughCash = 3,
        /// <summary>The slot already holds a defence.</summary>
        SlotTaken = 4,
        /// <summary>Unknown kind or slot, or nothing to sell there.</summary>
        Invalid = 5,
    }

    /// <summary>Plain slot-defence rules with no scene or network dependency (testable later).</summary>
    public static class DefenceRules
    {
        /// <summary>Number of defence kinds.</summary>
        public const int KindCount = 4;

        /// <summary>True when <paramref name="kind"/> is a <see cref="DefenceKind"/> value.</summary>
        /// <param name="kind">Kind index.</param>
        public static bool IsValidKind(int kind) => kind >= 0 && kind < KindCount;

        /// <summary>True for the kinds enemies stop at and attack (turret, barricade).</summary>
        /// <param name="kind">The kind.</param>
        public static bool IsBlocking(DefenceKind kind) => kind == DefenceKind.Turret || kind == DefenceKind.Barricade;

        /// <summary>The verdict on a place request, checked in this order: invalid, closed, slot taken, not enough cash, placed.</summary>
        /// <param name="kind">Requested kind index.</param>
        /// <param name="slot">Requested slot index.</param>
        /// <param name="slotCount">Slots on the current map.</param>
        /// <param name="resting">The rest between levels is on.</param>
        /// <param name="gameOver">The game has ended.</param>
        /// <param name="slotFree">The slot holds nothing.</param>
        /// <param name="cash">The team's cash.</param>
        /// <param name="price">The kind's price.</param>
        public static DefenceResult CheckPlace(int kind, int slot, int slotCount, bool resting, bool gameOver, bool slotFree, int cash, int price)
        {
            if (!IsValidKind(kind) || slot < 0 || slot >= slotCount) return DefenceResult.Invalid;
            if (gameOver || !resting) return DefenceResult.Closed;
            if (!slotFree) return DefenceResult.SlotTaken;
            return cash < price ? DefenceResult.NotEnoughCash : DefenceResult.Placed;
        }

        /// <summary>Cash paid back for selling: the price times <paramref name="fraction"/>, rounded down.</summary>
        /// <param name="price">What it cost.</param>
        /// <param name="fraction">Share paid back, 0 to 1.</param>
        public static int Refund(int price, float fraction) => Mathf.Max(0, Mathf.FloorToInt(price * Mathf.Clamp01(fraction)));

        /// <summary>Number of slots on the map the run is on now.</summary>
        /// <param name="config">The game config.</param>
        public static int SlotCount(GameConfig config)
        {
            var offsets = MatchSetup.CurrentMap(config).SlotOffsets;
            return offsets != null ? offsets.Length : 0;
        }

        /// <summary>World position of a slot on the map the run is on now: the wall's front face plus the map's offset for that slot index.</summary>
        /// <param name="config">The game config.</param>
        /// <param name="slot">Slot index.</param>
        public static Vector2 SlotPosition(GameConfig config, int slot)
        {
            var offsets = MatchSetup.CurrentMap(config).SlotOffsets;
            if (offsets == null || slot < 0 || slot >= offsets.Length) return new Vector2(config.WallFrontWorldX, 0f);
            return new Vector2(config.WallFrontWorldX + offsets[slot].x, offsets[slot].y);
        }
    }
}
