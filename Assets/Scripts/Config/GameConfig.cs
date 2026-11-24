using UnityEngine;

namespace LastWave.Config
{
    /// <summary>Map edges an enemy can spawn on. Combine values to spawn from several edges at once.</summary>
    [System.Flags]
    public enum SpawnEdges
    {
        /// <summary>No edge set; treated as all four edges.</summary>
        None = 0,
        /// <summary>The top edge of the map.</summary>
        Top = 1,
        /// <summary>The bottom edge of the map.</summary>
        Bottom = 2,
        /// <summary>The left edge of the map.</summary>
        Left = 4,
        /// <summary>The right edge of the map.</summary>
        Right = 8,
    }

    /// <summary>How the map picture is fitted to the camera view (story 015, <see cref="GameConfig.MapFit"/>).</summary>
    public enum MapFitMode
    {
        /// <summary>Width and height scaled separately so the whole picture fills the view exactly (no bars, no crop; the picture is stretched).</summary>
        Stretch = 0,
        /// <summary>One scale (the larger ratio) so the picture covers the view without distortion; the overflow is cropped.</summary>
        Cover = 1,
    }

    /// <summary>One row of the wave table in <see cref="GameConfig.Waves"/>.</summary>
    [System.Serializable]
    public sealed class WaveDefinition
    {
        /// <summary>Enemies in the wave.</summary>
        [Min(1)] public int Count = 1;

        /// <summary>Enemy walking speed in world units per second.</summary>
        [Min(0f)] public float Speed = 1.5f;

        /// <summary>Enemy health in points.</summary>
        [Min(1)] public int Health = 20;

        /// <summary>Edges the enemies spawn on; they are shared out evenly.</summary>
        public SpawnEdges Edges = SpawnEdges.Top;

        /// <summary>Seconds between two enemies of this wave appearing.</summary>
        [Min(0f)] public float SpawnInterval = 1f;

        /// <summary>
        /// Story 031: special enemies that join this wave on top of <see cref="Count"/>, mixed in among the normal ones. Their
        /// numbers come from the chosen map's <see cref="MapDefinition.Specials"/>; a kind the map has no entry for is skipped.
        /// </summary>
        public SpecialSpawn[] Specials = new SpecialSpawn[0];
    }

    /// <summary>Story 031: how many enemies of one special kind a wave adds (see <see cref="WaveDefinition.Specials"/>).</summary>
    [System.Serializable]
    public sealed class SpecialSpawn
    {
        /// <summary>The special kind (Charger, Spitter, Bomber or Brute).</summary>
        public EnemyKind Kind = EnemyKind.Charger;

        /// <summary>How many of this kind the wave adds (multiplied by the difficulty's count multiplier).</summary>
        [Min(0)] public int Count = 1;
    }

    /// <summary>
    /// Story 031: one special enemy kind of one map: its sheet, look and numbers (design/game-brief.md Feature 31). One flat row;
    /// each kind reads only its own group of fields. Health and speed get the difficulty multipliers like normal enemies.
    /// </summary>
    [System.Serializable]
    public sealed class SpecialEnemyDefinition
    {
        /// <summary>The special kind this row describes.</summary>
        public EnemyKind Kind = EnemyKind.Charger;

        /// <summary>Sheet (6 x 4 cells of 256 px: idle, walk, attack, death). Must be Read/Write (LastWaveSetup fills and sets it).</summary>
        public Texture2D Sheet;

        /// <summary>Look and hitbox numbers of the sheet.</summary>
        public EnemyLookDefinition Look = new EnemyLookDefinition();

        /// <summary>Walking speed in world units per second.</summary>
        [Min(0f)] public float Speed = 1.5f;

        /// <summary>Health in points.</summary>
        [Min(1)] public int Health = 20;

        /// <summary>Damage per hit to a standing player it touches (Spitter: damage of one acid glob; Bomber: damage at the centre of the blast).</summary>
        [Min(0)] public int PlayerDamage = 8;

        /// <summary>Damage per hit to the base (Spitter: acid glob; Bomber: damage at the centre of the blast).</summary>
        [Min(0)] public int BaseDamage = 5;

        // ---- Charger ----

        /// <summary>Charger: how far, in world units, a player it rams is shoved back along its heading.</summary>
        [Min(0f)] public float KnockbackDistance = 2.5f;

        /// <summary>Charger: speed of that shove in world units per second.</summary>
        [Min(0.1f)] public float KnockbackSpeed = 9f;

        /// <summary>Charger: seconds it stands stunned after ramming a player.</summary>
        [Min(0f)] public float StunSeconds = 1.2f;

        // ---- Spitter ----

        /// <summary>Spitter: distance it stops at from its target (player centre, or the base's edge), in world units.</summary>
        [Min(0f)] public float StopDistance = 5f;

        /// <summary>Spitter: a standing player within this distance is its target; otherwise it targets the base.</summary>
        [Min(0f)] public float PlayerRange = 6f;

        /// <summary>Spitter: seconds between two acid globs.</summary>
        [Min(0.1f)] public float SpitInterval = 2.5f;

        /// <summary>Spitter: acid glob speed in world units per second (slow, so a player can dodge).</summary>
        [Min(0.1f)] public float AcidSpeed = 4f;

        // ---- Bomber ----

        /// <summary>Bomber: blast radius in world units, measured to the nearest point of each hitbox.</summary>
        [Min(0.1f)] public float ExplosionRadius = 2.5f;

        /// <summary>Bomber: share of the damage dealt at the very edge of the radius; damage falls linearly from 1 at the centre to this. 1 = no falloff.</summary>
        [Range(0f, 1f)] public float EdgeDamageFraction = 0.3f;

        /// <summary>Bomber: damage at the centre of the blast to every OTHER enemy in the radius (same falloff).</summary>
        [Min(0)] public int EnemyDamage = 30;

        // ---- Brute ----

        /// <summary>Brute: multiplier on bullet damage for a hit from the front (the base side). 1 = no armour.</summary>
        [Range(0f, 1f)] public float FrontDamageFactor = 0.25f;
    }

    /// <summary>
    /// How one enemy kind is drawn and what its hitbox is (story 014), at size 1; the boss <c>Size</c> multiplies
    /// everything on top (the whole object is scaled). Measured from the sheet in <c>Art/Enemies/Map1</c>.
    /// </summary>
    [System.Serializable]
    public sealed class EnemyLookDefinition
    {
        /// <summary>
        /// Pixels per world unit of the sheet at size 1. The body is about <c>bodyPixels / PixelsPerUnit</c> units wide,
        /// so every kind is about 1 unit wide at size 1 and a mini-boss (size 2) and boss (size 3) come out 2x and 3x.
        /// </summary>
        [Min(1f)] public float PixelsPerUnit = 170f;

        /// <summary>
        /// Empty pixels between the creature's feet and the bottom of its 256 px cell (the sprite pivot is the cell
        /// bottom). The sprite is lowered by this much so the feet sit on the bottom edge of the hitbox.
        /// </summary>
        [Min(0f)] public float FeetGapPixels = 43f;

        /// <summary>
        /// Body size in world units at size 1 (the old box hitbox). Since story 015 the hitbox is a polygon traced from the
        /// sprite, so this no longer sizes a collider: Y still places the sprite (the feet sit Y/2 below the enemy centre),
        /// and X is used only by the fallback base stop distance when the base has no usable collider.
        /// </summary>
        public Vector2 ColliderSize = new Vector2(0.9f, 0.65f);

        /// <summary>
        /// Animation speed multiplier for this kind (1 = the shared enemy fps). Below 1 plays every clip slower, so the
        /// big mini-boss and boss move heavily instead of skittering like the small crawlers.
        /// </summary>
        [Min(0.05f)] public float AnimationSpeed = 1f;
    }

    /// <summary>What an <see cref="Enemies.Enemy"/> is. Boss kinds get a health bar everyone sees (story 006).</summary>
    public enum EnemyKind : byte
    {
        /// <summary>An ordinary wave enemy: no bar.</summary>
        Normal = 0,
        /// <summary>A mini-boss. It does not end anything when it dies.</summary>
        MiniBoss = 1,
        /// <summary>The boss. Its death is the team's win (the rest of its wave is despawned).</summary>
        Boss = 2,
        /// <summary>Story 031: fast and fragile; shoves a player it rams, then stands stunned. No health bar.</summary>
        Charger = 3,
        /// <summary>Story 031: stops at a distance and spits slow acid globs. No health bar.</summary>
        Spitter = 4,
        /// <summary>Story 031: explodes at the base, on a player, or where it is shot dead. No health bar.</summary>
        Bomber = 5,
        /// <summary>Story 031: slow and tough; bullets from the front do reduced damage. No health bar.</summary>
        Brute = 6,
    }

    /// <summary>Story 031: groups of <see cref="EnemyKind"/> values.</summary>
    public static class EnemyKinds
    {
        /// <summary>True for the mini-boss and the boss: the kinds with the big shared health bar.</summary>
        public static bool IsBoss(this EnemyKind kind) => kind == EnemyKind.MiniBoss || kind == EnemyKind.Boss;

        /// <summary>True for the four special kinds (Charger, Spitter, Bomber, Brute): normal-sized, no bar.</summary>
        public static bool IsSpecial(this EnemyKind kind) => kind >= EnemyKind.Charger;
    }

    /// <summary>
    /// One boss entry in <see cref="GameConfig.Bosses"/>: an extra enemy that spawns alongside the normal
    /// enemies of one wave. The wave row still defines the normal enemies, which act as its escorts.
    /// </summary>
    [System.Serializable]
    public sealed class BossDefinition
    {
        /// <summary>1-based wave this boss joins.</summary>
        [Min(1)] public int Wave = 5;

        /// <summary><see cref="EnemyKind.MiniBoss"/> or <see cref="EnemyKind.Boss"/> (only the Boss ends the game).</summary>
        public EnemyKind Kind = EnemyKind.MiniBoss;

        /// <summary>Size as a multiple of a normal enemy (1 = same size).</summary>
        [Min(0.1f)] public float Size = 2f;

        /// <summary>Health in points.</summary>
        [Min(1)] public int Health = 300;

        /// <summary>Walking speed in world units per second.</summary>
        [Min(0f)] public float Speed = 1.2f;

        /// <summary>Damage per hit to a standing player it touches (whole points).</summary>
        [Min(0)] public int PlayerDamage = 20;

        /// <summary>Damage per hit to the base while it stands there (whole points).</summary>
        [Min(0)] public int BaseDamage = 25;

        /// <summary>Edge it spawns on, in the middle of that edge. If several are set the first (Top, Bottom, Left, Right) is used; None counts as Top.</summary>
        public SpawnEdges Edge = SpawnEdges.Top;
    }

    /// <summary>
    /// Story 026: one difficulty level. Every multiplier is applied to the chosen wave set when a match starts; 1 changes
    /// nothing, so Medium (all 1) plays exactly the table as written.
    /// </summary>
    [System.Serializable]
    public sealed class DifficultyDefinition
    {
        /// <summary>Name shown to players (story 027), e.g. "Medium".</summary>
        public string DisplayName = "Medium";

        /// <summary>Multiplies enemy health (bosses and mini-bosses too).</summary>
        [Min(0.05f)] public float HealthMultiplier = 1f;

        /// <summary>Multiplies the enemy count of every wave (bosses are single enemies and are not counted).</summary>
        [Min(0.05f)] public float CountMultiplier = 1f;

        /// <summary>Multiplies enemy walking speed (bosses and mini-bosses too).</summary>
        [Min(0.05f)] public float SpeedMultiplier = 1f;

        /// <summary>Multiplies the seconds between two spawns (above 1 = slower spawning).</summary>
        [Min(0.05f)] public float SpawnIntervalMultiplier = 1f;
    }

    /// <summary>
    /// Story 026: everything that belongs to one map: its pictures, the measured numbers that depend on those pictures, its
    /// Free Play wave set. A new map is a new entry in <see cref="GameConfig.Maps"/> plus art; either drag the
    /// textures in or put them at the paths <c>LastWaveSetup</c> fills empty references from
    /// (<c>Art/Maps/&lt;BackgroundName&gt;.png</c>, <c>Art/Base/&lt;ArtFolder&gt;/base-intact|damaged|destroyed.png</c>,
    /// <c>Art/Enemies/&lt;ArtFolder&gt;/basic|miniboss|boss.png</c>) and run <c>Last Wave &gt; Build Scenes and Prefabs</c>.
    /// </summary>
    [System.Serializable]
    public sealed class MapDefinition
    {
        /// <summary>Name shown to players, e.g. "Jungle Outpost".</summary>
        public string DisplayName = "Map 1";

        /// <summary>Folder name under <c>Assets/Art/Base</c> and <c>Assets/Art/Enemies</c> that setup fills empty references from, e.g. "Map1".</summary>
        public string ArtFolder = "Map1";

        /// <summary>File name (no extension) under <c>Assets/Art/Maps</c> that setup fills the background from, e.g. "map1".</summary>
        public string BackgroundName = "map1";

        /// <summary>Map picture (<c>Art/Maps/map1.png</c>), drawn behind everything.</summary>
        public Texture2D Background;

        /// <summary>
        /// Story 047: seamless tile (<c>Art/Maps/&lt;BackgroundName&gt;-middle.png</c>) repeated side by side across the whole map width,
        /// every second one mirrored. Empty: <see cref="Background"/> is tiled the same way until a middle piece is supplied.
        /// </summary>
        public Texture2D MiddleTile;

        /// <summary>Story 047: this map's width in old screens; 0 or less uses <see cref="GameConfig.MapWidthMultiplier"/>.</summary>
        [Min(0f)] public float WidthMultiplier = 0f;

        /// <summary>Base picture while healthy. Must be Read/Write (LastWaveSetup sets it): the hitbox is traced from it.</summary>
        public Texture2D BaseIntact;

        /// <summary>Base picture while damaged. Must be Read/Write.</summary>
        public Texture2D BaseDamaged;

        /// <summary>Base picture once destroyed. Must be Read/Write.</summary>
        public Texture2D BaseDestroyed;

        /// <summary>Sheet of a normal enemy (6 x 4 cells: idle, walk, attack, death rows). Must be Read/Write.</summary>
        public Texture2D EnemyNormalSheet;

        /// <summary>Sheet of this map's mini-boss. Must be Read/Write.</summary>
        public Texture2D EnemyMiniBossSheet;

        /// <summary>Sheet of this map's boss. Must be Read/Write.</summary>
        public Texture2D EnemyBossSheet;

        /// <summary>How the map picture fits the camera view (see <see cref="MapFitMode"/>).</summary>
        public MapFitMode Fit = MapFitMode.Stretch;

        /// <summary>Height of the rock band along the TOP of this picture, as a fraction of its height: the top wall's inner edge sits this far below the picture's top.</summary>
        [Range(0f, 0.5f)] public float TopBandFraction = 0.094f;

        /// <summary>Height of the rock band along the BOTTOM of this picture, as a fraction of its height.</summary>
        [Range(0f, 0.5f)] public float BottomBandFraction = 0.11f;

        /// <summary>Thickness of each solid map wall in world units.</summary>
        [Min(0.1f)] public float WallThickness = 2f;

        /// <summary>Width in image pixels of the intact base outline. With <see cref="GameConfig.BaseWorldWidth"/> it sets the pixels per unit shared by the three base images.</summary>
        [Min(1f)] public float BaseOutlinePixelWidth = 1215f;

        /// <summary>Row of the lowest outline pixel counted from the image TOP, per state (x intact, y damaged, z destroyed). It becomes the sprite pivot.</summary>
        public Vector3 BaseOutlineBottomPixels = new Vector3(1074f, 1074f, 1074f);

        /// <summary>Column of the horizontal middle of the outline counted from the image LEFT, per state (x intact, y damaged, z destroyed).</summary>
        public Vector3 BaseOutlineCenterPixels = new Vector3(626f, 626f, 627f);

        /// <summary>Per state: the image row (from the top) where the base's hitbox stops; the foundation patch below it stays walkable.</summary>
        public Vector3 BaseHitboxBottomPixels = new Vector3(985f, 985f, 1010f);

        /// <summary>
        /// Story 049: the six slots in front of the wall where bought defences stand, as offsets from the wall's front face
        /// (<see cref="GameConfig.WallFrontWorldX"/>, y 0): x just right of the wall, y spread over its height. Slot index i is the same
        /// slot on every map; on a map change defences keep their index and move to the new map's position.
        /// </summary>
        public Vector2[] SlotOffsets =
        {
            new Vector2(1.6f, -3.75f), new Vector2(1.6f, -2.25f), new Vector2(1.6f, -0.75f),
            new Vector2(1.6f, 0.75f), new Vector2(1.6f, 2.25f), new Vector2(1.6f, 3.75f),
        };

        /// <summary>Look and hitbox of a normal enemy of this map.</summary>
        public EnemyLookDefinition NormalLook = new EnemyLookDefinition { PixelsPerUnit = 170f, FeetGapPixels = 43f, ColliderSize = new Vector2(0.9f, 0.65f) };

        /// <summary>Look and hitbox of this map's mini-boss.</summary>
        public EnemyLookDefinition MiniBossLook = new EnemyLookDefinition { PixelsPerUnit = 184f, FeetGapPixels = 24f, ColliderSize = new Vector2(0.9f, 0.95f), AnimationSpeed = 0.6f };

        /// <summary>Look and hitbox of this map's boss.</summary>
        public EnemyLookDefinition BossLook = new EnemyLookDefinition { PixelsPerUnit = 208f, FeetGapPixels = 25f, ColliderSize = new Vector2(0.9f, 0.92f), AnimationSpeed = 0.45f };

        /// <summary>Free Play wave set of this map (one row per wave). Empty: <see cref="GameConfig.Waves"/> is used.</summary>
        public WaveDefinition[] FreePlayWaves = new WaveDefinition[0];

        /// <summary>Free Play mini-boss and boss entries of this map. Empty: <see cref="GameConfig.Bosses"/> is used (only when <see cref="FreePlayWaves"/> is empty too).</summary>
        public BossDefinition[] FreePlayBosses = new BossDefinition[0];

        /// <summary>Story 031: the special enemy kinds of this map (sheet, look, numbers). Empty: the map spawns none (a wave's special entries are skipped).</summary>
        public SpecialEnemyDefinition[] Specials = new SpecialEnemyDefinition[0];

        /// <summary>The look and hitbox for an enemy kind on this map.</summary>
        /// <param name="kind">Enemy kind.</param>
        public EnemyLookDefinition GetEnemyLook(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.MiniBoss: return MiniBossLook;
                case EnemyKind.Boss: return BossLook;
                default:
                    var special = GetSpecial(kind);
                    return special != null ? special.Look : NormalLook;
            }
        }

        /// <summary>The enemy sheet for a kind on this map; null when none is set.</summary>
        /// <param name="kind">Enemy kind.</param>
        public Texture2D GetEnemySheet(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.MiniBoss: return EnemyMiniBossSheet;
                case EnemyKind.Boss: return EnemyBossSheet;
                default:
                    var special = GetSpecial(kind);
                    return special != null ? special.Sheet : EnemyNormalSheet;
            }
        }

        /// <summary>Story 031: the row of a special kind on this map; null for a non-special kind or one this map has no row for.</summary>
        /// <param name="kind">Enemy kind.</param>
        public SpecialEnemyDefinition GetSpecial(EnemyKind kind)
        {
            if (Specials == null || !kind.IsSpecial()) return null;
            for (int i = 0; i < Specials.Length; i++)
            {
                if (Specials[i] != null && Specials[i].Kind == kind) return Specials[i];
            }
            return null;
        }

        /// <summary>The base picture for a state (0 intact, 1 damaged, 2 destroyed); null when none is set.</summary>
        /// <param name="state">State index.</param>
        public Texture2D GetBaseTexture(int state)
        {
            return state == 0 ? BaseIntact : state == 1 ? BaseDamaged : BaseDestroyed;
        }
    }

    /// <summary>What a wave-rest upgrade card improves (story 012). Values are packed one byte each into a network variable: keep fewer than 8 kinds.</summary>
    public enum UpgradeKind : byte
    {
        /// <summary>Bullet damage multiplier.</summary>
        Damage = 0,
        /// <summary>Fire rate: the interval between shots is divided by the multiplier.</summary>
        FireRate = 1,
        /// <summary>Walking speed multiplier.</summary>
        MoveSpeed = 2,
        /// <summary>Flat extra max health.</summary>
        MaxHealth = 3,
        /// <summary>Base repair rate multiplier.</summary>
        RepairSpeed = 4,
        /// <summary>Revive speed multiplier (the player doing the reviving).</summary>
        ReviveSpeed = 5,
    }

    /// <summary>One upgrade card in <see cref="GameConfig.Upgrades"/>. Each level adds <see cref="Value"/> (levels stack linearly).</summary>
    [System.Serializable]
    public sealed class UpgradeDefinition
    {
        /// <summary>What it improves.</summary>
        public UpgradeKind Kind = UpgradeKind.Damage;

        /// <summary>Name on the card, e.g. "Damage". Also used (lower case) in the value line, e.g. "+20% damage".</summary>
        public string DisplayName = "Damage";

        /// <summary>Gain per level: a fraction (0.2 = +20%) when <see cref="IsPercent"/>, otherwise a flat amount (25 = +25).</summary>
        public float Value = 0.2f;

        /// <summary>True when <see cref="Value"/> is a fraction shown as a percent; false for a flat amount.</summary>
        public bool IsPercent = true;
    }

    /// <summary>Story 043: one row of <see cref="GameConfig.DropChances"/>: the drop weights of one enemy kind. The three add up to the chance of any drop.</summary>
    [System.Serializable]
    public sealed class DropChanceDefinition
    {
        /// <summary>The enemy kind this row is for.</summary>
        public EnemyKind Kind = EnemyKind.Normal;

        /// <summary>Weight (chance) of a medkit, 0 to 1.</summary>
        [Range(0f, 1f)] public float Medkit = 0.04f;

        /// <summary>Weight (chance) of a power box, 0 to 1.</summary>
        [Range(0f, 1f)] public float Power = 0.02f;

        /// <summary>Weight (chance) of a repair part, 0 to 1.</summary>
        [Range(0f, 1f)] public float Repair = 0.02f;
    }

    /// <summary>
    /// Story 020 (<c>design/game-brief.md</c> Feature 20): one "character", a full set of player pictures in one colour.
    /// Every set must line up with the white set (same sheet sizes, cells, shoulder and muzzle pixels), so only the
    /// pictures change. A new set is data only: add an entry to <see cref="GameConfig.Characters"/> and either drag the
    /// three textures in, or put them at <c>Assets/Art/Player/&lt;ArtFolder&gt;/player-body-&lt;ArtFolder&gt;.png</c>
    /// (and <c>player-arms-rifle-</c>, <c>player-b-</c>) and run <c>Last Wave &gt; Build Scenes and Prefabs</c>, which fills
    /// empty references from those paths. Prepared for a later character-select screen (out of scope).
    /// </summary>
    [System.Serializable]
    public sealed class CharacterDefinition
    {
        /// <summary>Name shown to players, e.g. "Olive".</summary>
        public string DisplayName = "Olive";

        /// <summary>Folder and file suffix under <c>Assets/Art/Player/</c> that LastWaveSetup fills empty references from, e.g. "olive".</summary>
        public string ArtFolder = "olive";

        /// <summary>Body sheet: idle, walk, hurt (no arms), repair/revive. Same layout as <c>player-body.png</c>.</summary>
        public Texture2D BodySheet;

        /// <summary>Arm + rifle piece that turns at the shoulder. Same layout as <c>player-arms-rifle.png</c>.</summary>
        public Texture2D ArmTexture;

        /// <summary>Sheet B: down, death, get up. Same layout as <c>player-b.png</c>.</summary>
        public Texture2D SheetB;

        /// <summary>Creates a set with no textures yet (LastWaveSetup fills them from <paramref name="artFolder"/>).</summary>
        public CharacterDefinition(string displayName, string artFolder)
        {
            DisplayName = displayName;
            ArtFolder = artFolder;
        }

        /// <summary>For Unity serialization.</summary>
        public CharacterDefinition() { }
    }

    /// <summary>
    /// Story 038 (<c>design/game-brief.md</c> Feature 38): the role a character colour gives its player. One entry per
    /// <see cref="GameConfig.Characters"/> entry, same order (<see cref="GameConfig.Roles"/>). A multiplier of 1 or a rate of 0 means "no effect".
    /// </summary>
    [System.Serializable]
    public sealed class RoleDefinition
    {
        /// <summary>Role name shown on the character select screen, e.g. "Medic".</summary>
        public string RoleName = "";

        /// <summary>Short description shown under the role name.</summary>
        public string Description = "";

        /// <summary>Multiplier on the speed of reviving a friend; stacks with the revive speed upgrade.</summary>
        [Min(0.1f)] public float ReviveSpeedMultiplier = 1f;

        /// <summary>Health per second given to other standing players within <see cref="HealRadius"/>. 0 = no aura.</summary>
        [Min(0f)] public float HealPerSecond = 0f;

        /// <summary>Radius of the heal aura in world units, measured from the role owner.</summary>
        [Min(0f)] public float HealRadius = 0f;

        /// <summary>True when the aura also heals its owner.</summary>
        public bool HealsSelf = false;

        /// <summary>Multiplier on the repair rate (wall and slot defences); stacks with the repair speed upgrade.</summary>
        [Min(0.1f)] public float RepairSpeedMultiplier = 1f;

        /// <summary>Multiplier on bullet damage; stacks with the damage upgrade.</summary>
        [Min(0.1f)] public float BulletDamageMultiplier = 1f;

        /// <summary>Multiplier on max health; stacks with the max health upgrade (applied to the total).</summary>
        [Min(0.1f)] public float MaxHealthMultiplier = 1f;

        /// <summary>True when enemies prefer this player as their chase target (within <see cref="GameConfig.TauntRange"/>).</summary>
        public bool Taunts = false;

        /// <summary>Creates a role with the given texts and no effects (set the fields you need).</summary>
        public RoleDefinition(string roleName, string description)
        {
            RoleName = roleName;
            Description = description;
        }

        /// <summary>For Unity serialization.</summary>
        public RoleDefinition() { }
    }

    /// <summary>
    /// Every tunable value for the room and the placeholder player, in one asset.
    /// The asset lives at <c>Assets/Resources/GameConfig.asset</c> and is created by
    /// <c>LastWave.EditorTools.LastWaveSetup.Run</c>.
    /// </summary>
    /// <example>
    /// <code>
    /// int max = GameConfig.Instance.MaxPlayers;
    /// SceneManager.LoadScene(GameConfig.Instance.MenuSceneName);
    /// </code>
    /// </example>
    [CreateAssetMenu(menuName = "Last Wave/Game Config", fileName = "GameConfig")]
    public sealed class GameConfig : ScriptableObject
    {
        /// <summary>Path of the asset under a <c>Resources</c> folder, without extension.</summary>
        public const string ResourcePath = "GameConfig";

        /// <summary>Most players a room accepts, host included (brief: 2-4).</summary>
        [Min(1)] public int MaxPlayers = 4;

        /// <summary>Placeholder walking speed in world units per second.</summary>
        [Min(0f)] public float MoveSpeed = 5f;

        /// <summary>Distance between players' spawn points on the X axis, in world units.</summary>
        [Min(0f)] public float SpawnSpacing = 1.5f;

        /// <summary>
        /// One colour per player slot. Red is kept for enemies and blue for the base (brief, Look).
        /// Story 020: no longer tints the player sprite (each slot has its own picture set, <see cref="Characters"/>);
        /// nothing reads it now. Kept for small per-player markers.
        /// </summary>
        public Color[] PlayerColors =
        {
            new Color(0.25f, 0.85f, 0.35f), // green
            new Color(1.00f, 0.85f, 0.20f), // yellow
            new Color(0.70f, 0.40f, 1.00f), // purple
            new Color(1.00f, 0.55f, 0.15f), // orange
        };

        // ---- Story 002: shooting, health ----
        // Defaults below are the values used when an older GameConfig.asset lacks these fields
        // (Unity keeps C# field initialisers for fields missing from the serialized asset).

        /// <summary>Health every player starts with (server writes it; whole points).</summary>
        [Min(1)] public int MaxPlayerHealth = 100;

        /// <summary>Seconds a standing player must go without taking damage before health starts to regenerate (story 011, guessed: 4).</summary>
        [Min(0f)] public float HealthRegenDelaySeconds = 4f;

        /// <summary>Health regenerated per second once the wait is over, up to max health (story 011, guessed: 5; fractions are kept, so it need not be a whole number).</summary>
        [Min(0f)] public float HealthRegenPerSecond = 5f;

        /// <summary>When true, every standing player is healed to full the moment a wave rest starts (story 011, guessed: true).</summary>
        public bool FullHealOnWaveCleared = true;

        /// <summary>Seconds between two shots from one player (server enforces it).</summary>
        [Min(0.01f)] public float FireInterval = 0.25f;

        /// <summary>
        /// Slack the server grants on <see cref="FireInterval"/>, as a fraction of it, so network jitter
        /// that bunches two requests together does not drop a legitimate shot. Average rate stays capped.
        /// </summary>
        [Range(0f, 1f)] public float FireIntervalTolerance = 0.5f;

        /// <summary>Bullet speed in world units per second.</summary>
        [Min(0f)] public float BulletSpeed = 14f;

        /// <summary>Damage one bullet deals (story 003 applies it to enemies).</summary>
        [Min(0)] public int BulletDamage = 10;

        /// <summary>Seconds before a bullet despawns on its own.</summary>
        [Min(0.01f)] public float BulletLifetime = 1.5f;

        /// <summary>
        /// Distance from the player centre, along the aim direction, where a bullet appeared. Unused since story 019:
        /// bullets start at the rifle's muzzle (<see cref="PlayerArmMuzzlePixel"/>).
        /// </summary>
        [Min(0f)] public float BulletSpawnOffset = 0.7f;

        /// <summary>Colour of the small marker on a player that shows the aim direction.</summary>
        public Color AimMarkerColor = new Color(0.1f, 0.1f, 0.1f);

        /// <summary>Health bar size (width, height). Story 017: reference pixels (see <see cref="UiReferenceHeight"/>), framed by <see cref="HudPlayerBarTexture"/>.</summary>
        public Vector2 HealthBarSize = new Vector2(110f, 22f);

        /// <summary>How far above the player centre the health bar sits, in world units.</summary>
        public float HealthBarOffsetY = 0.9f;

        /// <summary>Health bar fill colour.</summary>
        public Color HealthBarFillColor = new Color(0.25f, 0.9f, 0.3f);

        /// <summary>Health bar background colour.</summary>
        public Color HealthBarBackColor = new Color(0f, 0f, 0f, 0.7f);

        /// <summary>
        /// DEBUG: on the host, pressing this key deals <see cref="BulletDamage"/> to the host's own player,
        /// so the server-side damage path can be seen on every machine before enemies exist (story 003).
        /// </summary>
        public UnityEngine.InputSystem.Key DebugDamageKey = UnityEngine.InputSystem.Key.K;

        // ---- Story 003: enemy waves ----
        // Like the story-002 block, these defaults apply when an older GameConfig.asset lacks the fields.

        /// <summary>Seconds from the game scene starting to wave 1 (brief: about 20).</summary>
        [Min(0f)] public float FirstWaveDelaySeconds = 20f;

        /// <summary>Seconds of rest after a wave is cleared, before the next one (story 012 raised it from 10 to 15 so the upgrade cards can be read; own call).</summary>
        [Min(0f)] public float WaveRestSeconds = 15f;

        // ---- Story 050: one run of levels across all maps (design/game-brief.md Feature 50) ----

        /// <summary>Story 050: levels (one wave each) played on each map before the map changes (brief: 10). A map's wave table row for a level is (level - 1) % this, counted from row 1.</summary>
        [Min(1)] public int LevelsPerMap = 10;

        /// <summary>Story 050: levels in one run: <see cref="LevelsPerMap"/> times the number of <see cref="Maps"/> (30 with three maps). The run is won when the boss of the last one dies. Every "last wave" check uses this, never a wave table length.</summary>
        public int TotalLevels => LevelsPerMap * Mathf.Max(1, Maps != null ? Maps.Length : 1);

        /// <summary>Story 050: index into <see cref="Maps"/> a 1-based level is played on: (level - 1) / <see cref="LevelsPerMap"/>, clamped to the last map.</summary>
        /// <param name="level">1-based level number.</param>
        public int MapIndexForLevel(int level)
        {
            int maps = Mathf.Max(1, Maps != null ? Maps.Length : 1);
            return Mathf.Clamp((Mathf.Max(1, level) - 1) / Mathf.Max(1, LevelsPerMap), 0, maps - 1);
        }

        /// <summary>Story 050: enemy strength added per map passed: the wave counts and health of map n (0-based) are multiplied by 1 + this x n, on top of the difficulty. 0 = every map's table as written.</summary>
        [Min(0f)] public float MapStrengthStep = 0.5f;

        /// <summary>Story 050: the strength multiplier of a map (0-based index): 1 + <see cref="MapStrengthStep"/> x index.</summary>
        /// <param name="map">Map index.</param>
        public float MapStrength(int map) => 1f + MapStrengthStep * Mathf.Max(0, map);

        /// <summary>
        /// Story 050: difficulty keeps climbing across maps. From the first level of map 2 on, a level's enemy count, enemy health
        /// and count of each special kind are at least the previous level's times (1 + this); the table row (with
        /// <see cref="MapStrength"/>) wins when it is higher. Map 1 plays its table as written. 0 = never easier than the level before.
        /// </summary>
        [Min(0f)] public float LevelCarryGrowth = 0.03f;

        // ---- Story 037: helping together (design/game-brief.md Feature 37) ----

        /// <summary>
        /// Story 037: how much faster a group repairs the wall and revives a friend than one player, by the number of players
        /// doing the same job at the same time: entry 0 is 1 player (1), entry 1 is 2 players, and so on; more players than
        /// entries use the last entry. A value of 1.7 for 2 players means the pair is 1.7 times as fast as one player (each
        /// does 0.85 of a full effort). Empty = every helper adds a full effort.
        /// </summary>
        public float[] GroupHelpMultipliers = { 1f, 1.7f, 2.3f, 2.8f };

        /// <summary>Story 037: the multiplier on one player's repair or revive speed when <paramref name="helpers"/> players do the same job together: the group multiplier divided by the number of helpers (1 for one helper).</summary>
        /// <param name="helpers">Players doing the same job at once (this player included).</param>
        public float GroupHelpShare(int helpers)
        {
            if (helpers <= 1) return 1f;
            if (GroupHelpMultipliers == null || GroupHelpMultipliers.Length == 0) return 1f;
            float group = Mathf.Max(0f, GroupHelpMultipliers[Mathf.Clamp(helpers - 1, 0, GroupHelpMultipliers.Length - 1)]);
            return group / helpers;
        }

        // ---- Story 036: difficulty follows the number of players (design/game-brief.md Feature 36) ----

        /// <summary>
        /// Story 036: multiplier on every level's enemy count (and on each special kind's count) by players in the room: entry 0 is
        /// 1 player, entry 1 is 2 players, and so on; more players than entries use the last entry. Used on top of the difficulty and
        /// the map strength. Empty = 1 for everyone.
        /// </summary>
        public float[] PlayerCountCountMultipliers = { 1f, 1.6f, 2.2f, 2.8f };

        /// <summary>
        /// Story 036: multiplier on enemy health (specials, mini bosses and bosses too) by players in the room, indexed like
        /// <see cref="PlayerCountCountMultipliers"/>. A boss is one enemy, so only this one applies to it. Empty = 1 for everyone.
        /// </summary>
        public float[] PlayerCountHealthMultipliers = { 1f, 1.3f, 1.6f, 1.9f };

        /// <summary>Story 036: the enemy count multiplier for <paramref name="players"/> players (at least 1 player).</summary>
        /// <param name="players">Players in the room.</param>
        public float PlayerCountCountMultiplier(int players) => PlayerCountMultiplierFrom(PlayerCountCountMultipliers, players);

        /// <summary>Story 036: the enemy health multiplier for <paramref name="players"/> players (at least 1 player).</summary>
        /// <param name="players">Players in the room.</param>
        public float PlayerCountHealthMultiplier(int players) => PlayerCountMultiplierFrom(PlayerCountHealthMultipliers, players);

        private static float PlayerCountMultiplierFrom(float[] table, int players)
        {
            if (table == null || table.Length == 0) return 1f;
            return Mathf.Max(0f, table[Mathf.Clamp(players - 1, 0, table.Length - 1)]);
        }

        /// <summary>Story 050: seconds of the map-change pause after the last boss of a map and its normal rest: the next map's name is shown, then the map switches.</summary>
        [Min(0f)] public float MapChangeSeconds = 5f;

        /// <summary>Story 050: seconds the map name stays on screen over the new map after the switch, before the next level starts.</summary>
        [Min(0f)] public float MapChangeHoldSeconds = 2f;

        /// <summary>Story 050: fraction of the wall's maximum health restored at a map change (0.5 = half).</summary>
        [Range(0f, 1f)] public float WallHealOnMapChange = 0.5f;

        /// <summary>Story 050: centred message at a map change; {0} is the map number from 1, {1} the map's name.</summary>
        public string MapChangeFormat = "Map {0}: {1}";

        /// <summary>Story 050: font size of the map-change message, in reference pixels.</summary>
        [Min(8)] public int MapChangeFontSize = 64;

        /// <summary>Story 050: colour of the map-change message.</summary>
        public Color MapChangeColor = new Color(1f, 0.82f, 0.25f, 1f);

        /// <summary>Story 050: wave plate text; {0} is the current level, {1} <see cref="TotalLevels"/>.</summary>
        public string LevelLabelFormat = "Level {0} / {1}";

        /// <summary>
        /// Half width and half height of the play area, in world units; enemies spawn on its edges (right edge: y from
        /// -Y to +Y). Story 015: Y is 4.2 so enemies spawn and walk in the grass lane between the map walls (top wall at
        /// y 4.87, bottom wall at -4.68 for the 12-unit view): 4.68 minus a normal enemy's half body and a small margin.
        /// </summary>
        public Vector2 MapHalfExtents = new Vector2(10f, 4.2f);

        // ---- Story 047: wide map, following camera, minimap (design/game-brief.md Feature 47) ----

        /// <summary>Story 047: world width of the old one-screen map (16:9 view, 12 units high). The map is this times <see cref="MapWidthMultiplier"/> wide.</summary>
        [Min(1f)] public float MapScreenWidth = 21.333f;

        /// <summary>Story 047: how many old screens wide every map is (a map can override it with <see cref="MapDefinition.WidthMultiplier"/>).</summary>
        [Min(1f)] public float MapWidthMultiplier = 2.5f;

        /// <summary>Story 047: world X of the map's left edge (the old left screen edge); the map runs right from here.</summary>
        public float MapLeftEdgeX = -10.667f;

        /// <summary>Story 047: enemies spawn this far inside the map's right edge (and the other edges), in world units; the old spawn sat 0.667 inside the screen edge.</summary>
        [Min(0f)] public float MapSpawnInsetX = 0.667f;

        /// <summary>Story 047: seconds the camera takes to catch up with the local player (SmoothDamp smooth time); 0 = locked to the player.</summary>
        [Min(0f)] public float CameraSmoothSeconds = 0.25f;

        /// <summary>Story 047: world width of a map with the given multiplier override (0 or less on the map = <see cref="MapWidthMultiplier"/>).</summary>
        /// <param name="map">The map, or null for the default width.</param>
        public float MapWidth(MapDefinition map)
        {
            float multiplier = map != null && map.WidthMultiplier > 0f ? map.WidthMultiplier : MapWidthMultiplier;
            return MapScreenWidth * multiplier;
        }

        /// <summary>Story 047: world X of the map's right edge.</summary>
        /// <param name="map">The map.</param>
        public float MapRightEdgeX(MapDefinition map) => MapLeftEdgeX + MapWidth(map);

        /// <summary>Story 047: minimap strip top-left, in reference pixels from the screen's top-left (clear of the centred wave label and boss bars and the top-right room strip).</summary>
        public Vector2 MinimapPosition = new Vector2(16f, 16f);

        /// <summary>Story 047: minimap strip size in reference pixels. The width shrinks on a narrow screen so it never reaches the wave label.</summary>
        public Vector2 MinimapSize = new Vector2(760f, 48f);

        /// <summary>Story 047: minimap background colour.</summary>
        public Color MinimapBackColor = new Color(0f, 0f, 0f, 0.55f);

        /// <summary>Story 047: minimap border colour.</summary>
        public Color MinimapBorderColor = new Color(0.85f, 0.85f, 0.85f, 0.9f);

        /// <summary>Story 047: minimap border thickness in reference pixels.</summary>
        [Min(0f)] public float MinimapBorderThickness = 2f;

        /// <summary>Story 047: colour of the base marker on the minimap (blue, as the base bar).</summary>
        public Color MinimapBaseColor = new Color(0.35f, 0.65f, 1f);

        /// <summary>Story 047: base marker size (width, height) in reference pixels.</summary>
        public Vector2 MinimapBaseSize = new Vector2(8f, 24f);

        /// <summary>Story 047: dot side of a player, in reference pixels. The colour is that slot's <see cref="PlayerColors"/> entry.</summary>
        [Min(1f)] public float MinimapPlayerDotSize = 10f;

        /// <summary>Story 047: a downed or dead player's dot is drawn with this alpha.</summary>
        [Range(0f, 1f)] public float MinimapDownedPlayerAlpha = 0.45f;

        /// <summary>Story 047: dot side of an ordinary enemy, in reference pixels.</summary>
        [Min(1f)] public float MinimapEnemyDotSize = 4f;

        /// <summary>Story 047: enemy dot colour (red).</summary>
        public Color MinimapEnemyColor = new Color(0.95f, 0.15f, 0.15f);

        /// <summary>Story 047: dot side of a mini-boss or boss, in reference pixels.</summary>
        [Min(1f)] public float MinimapBossDotSize = 10f;

        /// <summary>Story 047: boss and mini-boss dot colour.</summary>
        public Color MinimapBossColor = new Color(1f, 0.1f, 0.1f);

        /// <summary>Story 047: colour of the frame showing what the camera sees.</summary>
        public Color MinimapViewFrameColor = new Color(1f, 1f, 1f, 0.95f);

        /// <summary>Story 047: view frame line thickness in reference pixels.</summary>
        [Min(0f)] public float MinimapViewFrameThickness = 2f;

        /// <summary>
        /// Gap, in world units, between an enemy's hitbox and the base's hitbox where the enemy stops and hits the base.
        /// Story 015: measured with Collider2D.Distance between the two polygon hitboxes. Only when the base has no usable
        /// collider does the old centre-distance fallback apply: half <see cref="BaseColliderSize"/>.x plus half the enemy's
        /// ColliderSize.x x Size plus this gap.
        /// </summary>
        [Min(0f)] public float EnemyStopDistance = 0.05f;

        /// <summary>
        /// Gap, in world units, between an enemy's hitbox and the base's hitbox within which the enemy hits the base.
        /// Longer than <see cref="EnemyStopDistance"/>, so an enemy stopped at the base edge, or held a little back by
        /// the enemies around it, is always in reach.
        /// </summary>
        [Min(0f)] public float EnemyBaseHitReach = 0.25f;

        /// <summary>A normal enemy starts chasing the nearest standing player within this distance, in world units (story 010, guessed: 4).</summary>
        [Min(0f)] public float EnemySightRange = 4f;

        /// <summary>A chasing enemy gives up and returns to the base when its player is farther than this, in world units. Keep it above <see cref="EnemySightRange"/> (guessed: 7).</summary>
        [Min(0f)] public float EnemyGiveUpRange = 7f;

        /// <summary>When true, a mini-boss and the boss also chase players; when false they go for the base only (guessed: false).</summary>
        public bool MiniBossAndBossChasePlayers = false;

        /// <summary>Colour of the placeholder base marker. Since story 015 the base shows images and this is no longer used by the scene (kept only because WaveManager still reads it for an optional marker).</summary>
        public Color BaseColor = new Color(0.2f, 0.45f, 1f);

        /// <summary>Font size of the "Level n / total" label. Story 017: reference pixels, drawn on <see cref="HudWavePlateTexture"/>.</summary>
        [Min(8)] public int WaveLabelFontSize = 28;

        /// <summary>
        /// One row per wave, in order (brief: 10 per map, see <see cref="LevelsPerMap"/>). Story 026: this is the default
        /// wave set, used by every map whose <see cref="MapDefinition.FreePlayWaves"/> is empty (all three by default),
        /// together with <see cref="Bosses"/>. Story 050: a map's row for a level is (level - 1) % <see cref="LevelsPerMap"/>.
        /// Every wave spawns on the right edge (lane layout, story 008); later waves are faster and bigger.
        /// Bullet damage is 10, so Health 20 is two hits.
        /// </summary>
        public WaveDefinition[] Waves =
        {
            new WaveDefinition { Count = 4,  Speed = 1.5f, Health = 20, Edges = SpawnEdges.Right,                                                 SpawnInterval = 1.0f },
            new WaveDefinition { Count = 6,  Speed = 1.6f, Health = 20, Edges = SpawnEdges.Right, SpawnInterval = 1.0f, Specials = Specials(3, 0, 0, 0) },
            new WaveDefinition { Count = 10, Speed = 1.8f, Health = 20, Edges = SpawnEdges.Right, SpawnInterval = 0.8f, Specials = Specials(4, 0, 0, 0) },
            new WaveDefinition { Count = 12, Speed = 1.9f, Health = 30, Edges = SpawnEdges.Right, SpawnInterval = 0.8f, Specials = Specials(4, 3, 0, 0) },
            new WaveDefinition { Count = 15, Speed = 2.1f, Health = 30, Edges = SpawnEdges.Right, SpawnInterval = 0.7f, Specials = Specials(4, 3, 0, 0) },
            new WaveDefinition { Count = 18, Speed = 2.3f, Health = 30, Edges = SpawnEdges.Right, SpawnInterval = 0.6f, Specials = Specials(4, 4, 3, 0) },
            new WaveDefinition { Count = 22, Speed = 2.5f, Health = 40, Edges = SpawnEdges.Right, SpawnInterval = 0.5f, Specials = Specials(5, 4, 4, 0) },
            new WaveDefinition { Count = 26, Speed = 2.7f, Health = 40, Edges = SpawnEdges.Right, SpawnInterval = 0.5f, Specials = Specials(5, 4, 4, 2) },
            new WaveDefinition { Count = 30, Speed = 2.9f, Health = 50, Edges = SpawnEdges.Right, SpawnInterval = 0.4f, Specials = Specials(6, 5, 5, 3) },
            new WaveDefinition { Count = 36, Speed = 3.1f, Health = 50, Edges = SpawnEdges.Right, SpawnInterval = 0.4f, Specials = Specials(6, 5, 5, 4) },
        };

        // Story 031: the special entries of one default wave row (Charger, Spitter, Bomber, Brute counts; zero counts are left out).
        // Charger from wave 2, Spitter from 4, Bomber from 6, Brute from 8. Counts are first guesses.
        private static SpecialSpawn[] Specials(int chargers, int spitters, int bombers, int brutes)
        {
            var list = new System.Collections.Generic.List<SpecialSpawn>(4);
            if (chargers > 0) list.Add(new SpecialSpawn { Kind = EnemyKind.Charger, Count = chargers });
            if (spitters > 0) list.Add(new SpecialSpawn { Kind = EnemyKind.Spitter, Count = spitters });
            if (bombers > 0) list.Add(new SpecialSpawn { Kind = EnemyKind.Bomber, Count = bombers });
            if (brutes > 0) list.Add(new SpecialSpawn { Kind = EnemyKind.Brute, Count = brutes });
            return list.ToArray();
        }

        // ---- Story 004: base health and repair ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields.
        // All numbers are first guesses for the designer to tune (brief gives none).

        /// <summary>Base health at the start (whole points).</summary>
        [Min(1)] public int BaseMaxHealth = 500;

        /// <summary>Damage one enemy deals to the base per hit (whole points).</summary>
        [Min(0)] public int EnemyBaseDamage = 5;

        /// <summary>Seconds between two hits from the same enemy while it stands at the base. The first hit comes this long after it arrives.</summary>
        [Min(0.05f)] public float EnemyBaseHitInterval = 1.5f;

        /// <summary>Base health restored per second to each player who is repairing (server applies it).</summary>
        [Min(0f)] public float RepairPerSecond = 15f;

        /// <summary>A player must be within this distance of the base centre to repair it, in world units.</summary>
        [Min(0f)] public float RepairRange = 3f;

        /// <summary>Key the player holds to repair the base.</summary>
        public UnityEngine.InputSystem.Key RepairKey = UnityEngine.InputSystem.Key.E;

        /// <summary>Base health bar size (width, height). Story 017: reference pixels, framed by <see cref="HudBaseBarTexture"/>.</summary>
        public Vector2 BaseBarSize = new Vector2(260f, 34f);

        /// <summary>How far above the base centre (<see cref="BasePosition"/>) the bar sits, in world units. Story 015: raised to clear the taller base image (top is about 1.7 above the centre).</summary>
        public float BaseBarOffsetY = 2.0f;

        // ---- Story 015: base images and map background ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields.

        /// <summary>
        /// The base image is intact while health is ABOVE this fraction of <see cref="BaseMaxHealth"/>; from this
        /// fraction down to just above 0 it shows the damaged image; at 0 the destroyed image (default 0.5).
        /// </summary>
        [Range(0f, 1f)] public float BaseDamagedThreshold = 0.5f;

        /// <summary>How wide the base is drawn in the game, in world units (outline width of the intact image; default 3).</summary>
        [Min(0.1f)] public float BaseWorldWidth = 3.2f;

        // Story 026: the base outline pixel numbers (width, bottom row, centre column, hitbox cut row) are measured from each
        // map's base images, so they moved to MapDefinition (BaseOutlinePixelWidth, BaseOutlineBottomPixels,
        // BaseOutlineCenterPixels, BaseHitboxBottomPixels).

        /// <summary>Where the base's ground line (outline bottom) sits, in world units relative to <see cref="BasePosition"/> (default -0.75: the bottom of the old 1.5 unit square).</summary>
        public float BaseGroundOffsetY = -0.75f;

        /// <summary>
        /// Approximate base body size in world units (the old box hitbox). Since story 015 the base hitbox is a polygon
        /// traced from each base image, so this sizes no collider; only X is used, by the enemy's fallback stop distance
        /// when the base has no usable collider.
        /// </summary>
        public Vector2 BaseColliderSize = new Vector2(2.9f, 2.3f);

        // ---- Story 048: city wall at the far left, replacing the base (Brief MVP feature 48) ----

        /// <summary>Story 048: world height of one wall segment picture (the wall is a vertical stack of them). Width follows the picture's aspect.</summary>
        [Min(0.5f)] public float WallSegmentHeight = 4f;

        /// <summary>Story 048: minimum overlap between stacked segments, in world units (hides the double steel beam at the seam). The stack is spread evenly so it fills the playfield exactly, so the real overlap is this or a little more.</summary>
        [Min(0f)] public float WallSegmentOverlap = 0.12f;

        /// <summary>Story 048: world X of the wall's front face (the right edge of the drawn wall, traced from the picture's alpha), measured from <see cref="MapLeftEdgeX"/>.</summary>
        [Min(0f)] public float WallFrontX = 2.4f;

        /// <summary>Story 048: how deep the wall's solid box is, in world units, running left from the front face.</summary>
        [Min(0.1f)] public float WallColliderDepth = 2.4f;

        /// <summary>Story 048: sorting order of the wall segments: under players, enemies and their drop shadows (ShadowSortingOrder), above the map.</summary>
        public int WallSortingOrder = -3;

        /// <summary>Story 048: true = the wall runs the whole map picture height (to the top and bottom screen edges); false = only the walkable playfield between the rock bands.</summary>
        public bool WallFullHeight = true;

        /// <summary>Story 048: true = the middle segment uses the gate picture; false = every segment is the plain wall (the user's 2026-11-23 wall has no gate).</summary>
        public bool WallUseGate = false;

        /// <summary>Story 048: the wall shows the damaged look at or below this fraction of <see cref="BaseMaxHealth"/> (above it: normal/gate segments).</summary>
        [Range(0f, 1f)] public float WallDamagedThreshold = 0.66f;

        /// <summary>Story 048: the wall shows the destroyed look at or below this fraction of <see cref="BaseMaxHealth"/>.</summary>
        [Range(0f, 1f)] public float WallDestroyedThreshold = 0.33f;

        /// <summary>Story 048: a picture pixel counts as wall (for tracing the front face) when its alpha is above this.</summary>
        [Range(0f, 1f)] public float WallAlphaThreshold = 0.5f;

        /// <summary>Story 048: wall health bar top-left, in reference pixels from the screen's top-left (under the minimap).</summary>
        public Vector2 WallBarPosition = new Vector2(16f, 76f);

        /// <summary>Story 048: world X of the wall's front face for the given map (players spawn and repair relative to it).</summary>
        public float WallFrontWorldX => MapLeftEdgeX + WallFrontX;

        /// <summary>Sorting order of the map background sprite. Keep it below every other sprite (the base is -1, characters 0).</summary>
        public int MapSortingOrder = -100;

        // Story 026: how the picture fits the view, the rock band fractions and the wall thickness depend on each map's
        // picture, so they moved to MapDefinition (Fit, TopBandFraction, BottomBandFraction, WallThickness).

        /// <summary>
        /// Outline simplification for the base hitbox polygons (Ramer-Douglas-Peucker tolerance, world units): an outline
        /// point closer than this to the simplified line is dropped. Larger = fewer points, rougher fit.
        /// </summary>
        [Min(0.001f)] public float BaseHitboxTolerance = 0.06f;

        /// <summary>
        /// Outline simplification for the player hitbox polygon (world units). Raise it if the player snags on the walls or
        /// the base (fewer points = smoother sliding).
        /// </summary>
        [Min(0.001f)] public float PlayerHitboxTolerance = 0.06f;

        /// <summary>Outline simplification for the enemy hitbox polygons (world units at size 1; a boss's polygon is scaled with it).</summary>
        [Min(0.001f)] public float EnemyHitboxTolerance = 0.05f;

        /// <summary>Outline islands smaller than this area (square world units, at size 1) are dropped from a hitbox: loose specks of art are not solid.</summary>
        [Min(0f)] public float HitboxMinPathArea = 0.02f;

        /// <summary>Base health bar fill colour.</summary>
        public Color BaseBarFillColor = new Color(0.35f, 0.65f, 1f);

        // ---- Story 005: downed, revive, death, respawn, enemy contact damage ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields.
        // Every number is a first guess for the designer to tune, except the 10-20% revive range (brief).

        /// <summary>Seconds a friend must hold the revive key (same key as repair) next to a downed player (guessed: 3).</summary>
        [Min(0.1f)] public float ReviveHoldSeconds = 3f;

        /// <summary>A reviver must be within this distance of the downed player, centre to centre, in world units (guessed: 2).</summary>
        [Min(0f)] public float ReviveRange = 2f;

        /// <summary>
        /// Fraction of max health a revived player stands up with. The brief says 10-20%: the game clamps this
        /// to 0.10-0.20 whatever is written here (default 0.15).
        /// </summary>
        [Range(0.10f, 0.20f)] public float ReviveHealthFraction = 0.15f;

        /// <summary>Seconds a downed player waits for a revive before dying (guessed: 15).</summary>
        [Min(0.1f)] public float DownedTimeoutSeconds = 15f;

        /// <summary>Fraction of max health a dead player respawns with at the end of a wave (guessed: 1 = full).</summary>
        [Range(0f, 1f)] public float RespawnHealthFraction = 1f;

        // ---- Story 009: base on the left, players spawn near it ----

        /// <summary>
        /// Centre of the base in world units (brief feature 9): inside the left map edge, vertically centred.
        /// The scene's Base object is placed here by LastWaveSetup; read it from here, never hardcode it.
        /// </summary>
        public Vector2 BasePosition = new Vector2(-8.5f, 0f);

        /// <summary>
        /// Where players start, and where a dead player respawns and everyone returns after Restart, relative to
        /// the wall's front face (<see cref="WallFrontWorldX"/>, y 0), in world units (just to the right of the wall). Players are spread
        /// along Y by <see cref="SpawnSpacing"/> by slot so they do not stack (the lane is horizontal).
        /// </summary>
        public Vector2 PlayerSpawnOffset = new Vector2(2f, 0f);

        /// <summary>
        /// The one spawn formula (story 009, story 048: the wall's front face at y 0 + <see cref="PlayerSpawnOffset"/> + vertical spread by
        /// slot (client id modulo <see cref="MaxPlayers"/>), centred on the spawn point. Used for start, respawn and Restart.
        /// </summary>
        /// <param name="ownerClientId">Network client id of the player's owner.</param>
        public Vector2 PlayerSpawnPosition(ulong ownerClientId)
        {
            int slot = PlayerSlot(ownerClientId);
            float centre = (MaxPlayers - 1) * 0.5f;
            return new Vector2(WallFrontWorldX, 0f) + PlayerSpawnOffset + Vector2.up * ((slot - centre) * SpawnSpacing);
        }

        /// <summary>The player slot, 0 to <see cref="MaxPlayers"/> - 1: client id modulo MaxPlayers (story 009). Same on every machine.</summary>
        /// <param name="ownerClientId">Network client id of the player's owner.</param>
        public int PlayerSlot(ulong ownerClientId)
        {
            return (int)(ownerClientId % (ulong)Mathf.Max(1, MaxPlayers));
        }

        /// <summary>
        /// Story 020: the picture set a player's slot uses (slot modulo the number of sets), or null when
        /// <see cref="Characters"/> is empty (the white set is used then).
        /// </summary>
        /// <param name="ownerClientId">Network client id of the player's owner.</param>
        public CharacterDefinition CharacterForClient(ulong ownerClientId)
        {
            if (Characters == null || Characters.Length == 0) return null;
            return Characters[PlayerSlot(ownerClientId) % Characters.Length];
        }

        /// <summary>
        /// Story 020: renderer colour multiplied onto a downed player's (coloured) sprite, a mild darken so the downed
        /// state reads without recolouring the character. White = no change. Guessed for the designer to tune.
        /// </summary>
        public Color DownedTint = new Color(0.7f, 0.7f, 0.7f, 1f);

        /// <summary>
        /// Story 020: one picture set per player slot, in slot order (slot 1 Olive, 2 Desert, 3 Slate, 4 Graphite).
        /// A slot past the end wraps around. A set with any texture missing falls back to the white set with a warning.
        /// </summary>
        public CharacterDefinition[] Characters =
        {
            new CharacterDefinition("Olive", "olive"),
            new CharacterDefinition("Desert", "desert"),
            new CharacterDefinition("Slate", "slate"),
            new CharacterDefinition("Graphite", "graphite"),
        };

        /// <summary>
        /// Story 038: the role of each character colour, same order as <see cref="Characters"/> (Olive Medic, Desert Mechanic,
        /// Slate Gunner, Graphite Guardian). The role follows the player's CONFIRMED character; without one there is no role.
        /// </summary>
        public RoleDefinition[] Roles =
        {
            new RoleDefinition("Medic", "Revives faster and slowly heals friends nearby.") { ReviveSpeedMultiplier = 1.5f, HealPerSecond = 3f, HealRadius = 2.5f },
            new RoleDefinition("Mechanic", "Repairs the wall and defences faster.") { RepairSpeedMultiplier = 1.5f },
            new RoleDefinition("Gunner", "Bullets hit harder.") { BulletDamageMultiplier = 1.4f },
            new RoleDefinition("Guardian", "Thick health. Enemies go for him first.") { MaxHealthMultiplier = 1.5f, Taunts = true },
        };

        /// <summary>Story 038: how close (world units) a taunting role must be to an enemy for the enemy to prefer it over other players. May be larger than the sight range.</summary>
        [Min(0f)] public float TauntRange = 5f;

        /// <summary>Story 038: the role of character <paramref name="characterIndex"/>, or null for none / out of range.</summary>
        /// <param name="characterIndex">Index into <see cref="Characters"/>; negative = none.</param>
        public RoleDefinition RoleFor(int characterIndex)
        {
            if (Roles == null || characterIndex < 0 || characterIndex >= Roles.Length) return null;
            return Roles[characterIndex];
        }

        /// <summary>Story 038: height in reference pixels of the role text block under each character card.</summary>
        [Min(0f)] public float CharacterRoleHeight = 120f;

        /// <summary>Story 038: gap in reference pixels between a card and its role text.</summary>
        [Min(0f)] public float CharacterRoleGap = 6f;

        /// <summary>Story 038: font size of the role name on the select screen.</summary>
        [Min(8)] public int CharacterRoleNameFontSize = 22;

        /// <summary>Story 038: font size of the role description on the select screen.</summary>
        [Min(8)] public int CharacterRoleDescriptionFontSize = 17;

        /// <summary>Story 038: colour of the role name on the select screen.</summary>
        public Color CharacterRoleNameColor = new Color(1f, 0.85f, 0.4f, 1f);

        /// <summary>Story 023: top-left of the character-select title in reference pixels (see <see cref="UiReferenceHeight"/>); the cards sit under it, to the right of the lobby panel.</summary>
        public Vector2 CharacterSelectPosition = new Vector2(580f, 290f);

        /// <summary>Story 023: size of one character card in reference pixels (same proportions as the upgrade card, whose frame it reuses).</summary>
        public Vector2 CharacterSelectCardSize = new Vector2(180f, 276f);

        /// <summary>Story 023: gap between cards, in reference pixels.</summary>
        [Min(0f)] public float CharacterSelectCardGap = 16f;

        /// <summary>Story 023: height of the title row above the cards, in reference pixels.</summary>
        [Min(0f)] public float CharacterSelectTitleHeight = 44f;

        /// <summary>Story 023: font size of the title, in reference pixels.</summary>
        [Min(8)] public int CharacterSelectTitleFontSize = 28;

        /// <summary>Story 023: font size of a card's name line, in reference pixels.</summary>
        [Min(8)] public int CharacterSelectNameFontSize = 22;

        /// <summary>Story 023: font size of a card's status line (Free, You, Player N), in reference pixels.</summary>
        [Min(8)] public int CharacterSelectStatusFontSize = 18;

        /// <summary>Story 023: title above the cards.</summary>
        public string CharacterSelectTitleText = "Choose your character";

        /// <summary>Story 023: status line of a free card.</summary>
        public string CharacterFreeLabel = "Free";

        /// <summary>Story 023: status line of the card the local player chose (gold frame).</summary>
        public string CharacterMineLabel = "You";

        /// <summary>Story 023: status line of a card another player chose; {0} is that player's slot number, from 1 (e.g. "Player 2").</summary>
        public string CharacterTakenLabelFormat = "Player {0}";

        /// <summary>Story 023: colour laid over a card another player has taken, to dim it.</summary>
        public Color CharacterTakenDimColor = new Color(0f, 0f, 0f, 0.6f);

        /// <summary>Story 023 AC 6: message on a player's panel after another player confirmed the character they had selected, until they pick again.</summary>
        public string CharacterTakenAwayText = "Your character was taken, choose again";

        /// <summary>Story 023 AC 5: status line of a card whose owner is ready; {0} is that player's slot number, from 1.</summary>
        public string CharacterReadyLabelFormat = "Player {0} - Ready";

        /// <summary>Story 023 AC 5: status line of the local player's card once they are ready.</summary>
        public string CharacterMineReadyLabel = "You - Ready";

        /// <summary>Story 023 AC 5: colour of a ready status line on a card.</summary>
        public Color CharacterReadyColor = new Color(0.45f, 1f, 0.5f, 1f);

        /// <summary>Story 023 AC 5: a non-host player's Ready button (greyed until they have picked).</summary>
        public string LobbyReadyButtonText = "Ready";

        /// <summary>Story 023 AC 5: the same button once ready, to undo it.</summary>
        public string LobbyNotReadyButtonText = "Not ready";

        /// <summary>Story 023 AC 5: shown to a ready non-host player under the button (and to a client before the selection syncs).</summary>
        public string LobbyWaitingForHostText = "Waiting for the host to start...";

        /// <summary>Story 023 AC 6: the host's hint in place of Start game while the host has not confirmed a character.</summary>
        public string LobbyHostChooseText = "Confirm your character to start";

        /// <summary>Story 023 AC 6: the host's confirm button (the host's Ready; greyed until the host has picked).</summary>
        public string LobbyConfirmButtonText = "Confirm character";

        /// <summary>Story 023 AC 6: the host's button once confirmed, to unlock the character again.</summary>
        public string LobbyCancelConfirmButtonText = "Cancel";

        /// <summary>Story 023 AC 6: a card selected by two players; {0} and {1} are the names ("You" or "Player N").</summary>
        public string CharacterTwoNamesFormat = "{0}, {1}";

        /// <summary>Story 023 AC 6: a card selected by more than two players; {0} is the count.</summary>
        public string CharacterManyPlayersFormat = "{0} players";

        /// <summary>Story 023 AC 5: the host's hint in place of Start game while other players are not ready; {0} ready, {1} other players.</summary>
        public string LobbyWaitingForPlayersFormat = "Waiting for players: {0}/{1} ready";

        /// <summary>Fill colour of a downed player's bar, which shows the time left before death instead of health.</summary>
        public Color DownedBarColor = new Color(0.95f, 0.95f, 0.95f);

        /// <summary>Colour of the thin revive-progress bar under a downed player's bar.</summary>
        public Color ReviveBarColor = new Color(0.2f, 0.9f, 0.85f);

        /// <summary>Damage one enemy deals to a standing player per hit (guessed: 8).</summary>
        [Min(0)] public int EnemyPlayerDamage = 8;

        /// <summary>Seconds between two hits from the same enemy on the same player while touching. The first hit comes this long after contact starts (guessed: 1).</summary>
        [Min(0.05f)] public float EnemyPlayerHitInterval = 1f;

        /// <summary>
        /// An enemy counts as touching a player when the gap between their colliders is at most this, in world units.
        /// Solid colliders push each other apart and rest a hair away from each other, so 0 would miss real contact.
        /// </summary>
        [Min(0f)] public float EnemyContactRange = 0.05f;

        /// <summary>
        /// Story 034: the gap, in world units, an enemy keeps from any enemy closer to the base than itself. Enemies never
        /// walk through each other: the one behind stops or slides along the one in front at this gap (guessed: 0.05).
        /// </summary>
        [Min(0f)] public float EnemySeparationGap = 0.05f;

        /// <summary>
        /// Story 034: sideways speed, in world units per second, of an enemy held up by the enemy in front of it, so it
        /// goes round to find free space at the base instead of waiting for ever (guessed: 0.8).
        /// </summary>
        [Min(0f)] public float EnemySidestepSpeed = 0.8f;

        /// <summary>
        /// Story 034: an enemy sidesteps only when the sideways pulls of the enemies holding it up add up to more than this
        /// (each pull has length 1; when left and right pulls nearly cancel it waits instead of darting off) (guessed: 0.5).
        /// </summary>
        [Min(0f)] public float EnemySidestepMinPull = 0.5f;

        /// <summary>
        /// Story 034: an enemy does not sidestep when another enemy within <see cref="EnemySeparationGap"/> lies in the
        /// sidestep direction: cosine of the angle between the two above which that side counts as taken (0.5 = within 60 degrees) (guessed: 0.5).
        /// </summary>
        [Range(-1f, 1f)] public float EnemySidestepClearCos = 0.5f;

        // ---- Story 006: mini-boss and boss ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields.
        // Every number is a first guess for the designer to tune (the brief only says bigger, tougher, with escorts).

        /// <summary>
        /// Extra enemies that join a wave, one per wave (the first entry for a wave is used). The wave row
        /// still gives the normal enemies, which are the escorts. When a <see cref="EnemyKind.Boss"/> dies its level ends at once
        /// (the rest of that wave is despawned); the team wins when that is the last level of the run (story 050).
        /// Wave numbers count within a map. Defaults: a mini-boss in wave 5 and the boss in wave 10 (bullet damage is 10, so 300 health is 30 hits).
        /// </summary>
        public BossDefinition[] Bosses =
        {
            new BossDefinition { Wave = 5,  Kind = EnemyKind.MiniBoss, Size = 2f, Health = 300,  Speed = 0.8f, PlayerDamage = 20, BaseDamage = 25, Edge = SpawnEdges.Right },
            new BossDefinition { Wave = 10, Kind = EnemyKind.Boss,     Size = 3f, Health = 1000, Speed = 0.7f, PlayerDamage = 35, BaseDamage = 50, Edge = SpawnEdges.Right },
        };

        // ---- Story 026: maps, Free Play and difficulty (design/game-brief.md Features 26-28) ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields; LastWaveSetup then
        // writes them into the asset and fills the empty texture references from each map's ArtFolder / BackgroundName.

        /// <summary>
        /// The maps, in order (brief: 3). Story 050: one run plays them in this order, <see cref="LevelsPerMap"/> levels each. Each holds its pictures, its measured look numbers, its wave set.
        /// Map 1 carries exactly the numbers the game used before story 026. Adding a map is data only: a new entry plus art.
        /// </summary>
        public MapDefinition[] Maps = DefaultMaps();

        /// <summary>
        /// Difficulty levels (brief: Easy, Medium, Hard). Medium is all 1, which is the wave tables as written (the game as it
        /// was before story 026). Easy and Hard numbers are first guesses for the designer to tune.
        /// </summary>
        public DifficultyDefinition[] Difficulties =
        {
            new DifficultyDefinition { DisplayName = "Easy",   HealthMultiplier = 0.75f, CountMultiplier = 0.75f, SpeedMultiplier = 0.85f, SpawnIntervalMultiplier = 1.15f },
            new DifficultyDefinition { DisplayName = "Medium", HealthMultiplier = 1f,    CountMultiplier = 1f,    SpeedMultiplier = 1f,    SpawnIntervalMultiplier = 1f },
            new DifficultyDefinition { DisplayName = "Hard",   HealthMultiplier = 1.35f, CountMultiplier = 1.35f, SpeedMultiplier = 1.15f, SpawnIntervalMultiplier = 0.85f },
        };

        /// <summary>Index into <see cref="Difficulties"/> used when nothing is chosen (Medium).</summary>
        [Min(0)] public int DefaultDifficultyIndex = 1;

        // The three default maps. Map 1 is the pre-026 game; maps 2 and 3 use numbers measured from their art
        // (LastWaveSetup.MeasureMapArt).
        private static MapDefinition[] DefaultMaps()
        {
            return new[]
            {
                new MapDefinition
                {
                    DisplayName = "Jungle Outpost", ArtFolder = "Map1", BackgroundName = "map1",
                    Specials = DefaultMap1Specials(),
                },
                new MapDefinition
                {
                    DisplayName = "Frozen Pass", ArtFolder = "Map2", BackgroundName = "map2",
                    TopBandFraction = 0.094f, BottomBandFraction = 0.116f,
                    BaseOutlinePixelWidth = 1217f,
                    BaseOutlineBottomPixels = new Vector3(1075f, 1075f, 1073f),
                    BaseOutlineCenterPixels = new Vector3(627f, 626f, 626f),
                    BaseHitboxBottomPixels = new Vector3(985f, 985f, 1010f),
                    NormalLook = new EnemyLookDefinition { PixelsPerUnit = 185f, FeetGapPixels = 46f, ColliderSize = new Vector2(0.9f, 0.6f) },
                    MiniBossLook = new EnemyLookDefinition { PixelsPerUnit = 200f, FeetGapPixels = 21f, ColliderSize = new Vector2(0.9f, 0.92f), AnimationSpeed = 0.6f },
                    BossLook = new EnemyLookDefinition { PixelsPerUnit = 228f, FeetGapPixels = 42f, ColliderSize = new Vector2(0.9f, 0.65f), AnimationSpeed = 0.45f },
                },
                new MapDefinition
                {
                    DisplayName = "Ember Wastes", ArtFolder = "Map3", BackgroundName = "map3",
                    TopBandFraction = 0.098f, BottomBandFraction = 0.116f,
                    BaseOutlinePixelWidth = 1218f,
                    BaseOutlineBottomPixels = new Vector3(1074f, 1074f, 1075f),
                    BaseOutlineCenterPixels = new Vector3(626f, 627f, 627f),
                    BaseHitboxBottomPixels = new Vector3(985f, 985f, 1010f),
                    NormalLook = new EnemyLookDefinition { PixelsPerUnit = 200f, FeetGapPixels = 54f, ColliderSize = new Vector2(0.9f, 0.53f) },
                    MiniBossLook = new EnemyLookDefinition { PixelsPerUnit = 178f, FeetGapPixels = 29f, ColliderSize = new Vector2(0.9f, 1.03f), AnimationSpeed = 0.6f },
                    BossLook = new EnemyLookDefinition { PixelsPerUnit = 230f, FeetGapPixels = 26f, ColliderSize = new Vector2(0.9f, 0.82f), AnimationSpeed = 0.45f },
                },
            };
        }

        // Story 031: map 1's four special enemies. All numbers are first guesses for the designer to tune. Look numbers are
        // measured from the sheets (feet gap = empty pixels under the feet in a 256 px cell; about 1 unit wide at size 1).
        private static SpecialEnemyDefinition[] DefaultMap1Specials()
        {
            return new[]
            {
                new SpecialEnemyDefinition
                {
                    Kind = EnemyKind.Charger, Speed = 4.2f, Health = 15, PlayerDamage = 6, BaseDamage = 4,
                    KnockbackDistance = 2.5f, KnockbackSpeed = 9f, StunSeconds = 1.2f,
                    Look = new EnemyLookDefinition { PixelsPerUnit = 200f, FeetGapPixels = 30f, ColliderSize = new Vector2(0.9f, 0.85f) },
                },
                new SpecialEnemyDefinition
                {
                    Kind = EnemyKind.Spitter, Speed = 1.4f, Health = 15, PlayerDamage = 10, BaseDamage = 8,
                    StopDistance = 5f, PlayerRange = 6f, SpitInterval = 2.5f, AcidSpeed = 4f,
                    Look = new EnemyLookDefinition { PixelsPerUnit = 190f, FeetGapPixels = 30f, ColliderSize = new Vector2(0.9f, 0.95f) },
                },
                new SpecialEnemyDefinition
                {
                    Kind = EnemyKind.Bomber, Speed = 1.2f, Health = 25, PlayerDamage = 25, BaseDamage = 40,
                    ExplosionRadius = 2.5f, EdgeDamageFraction = 0.3f, EnemyDamage = 30,
                    Look = new EnemyLookDefinition { PixelsPerUnit = 160f, FeetGapPixels = 28f, ColliderSize = new Vector2(0.9f, 0.85f) },
                },
                new SpecialEnemyDefinition
                {
                    Kind = EnemyKind.Brute, Speed = 0.9f, Health = 150, PlayerDamage = 15, BaseDamage = 12,
                    FrontDamageFactor = 0.25f,
                    Look = new EnemyLookDefinition { PixelsPerUnit = 190f, FeetGapPixels = 32f, ColliderSize = new Vector2(0.9f, 0.95f), AnimationSpeed = 0.7f },
                },
            };
        }

        /// <summary>Name shown on the health bar of a <see cref="EnemyKind.MiniBoss"/>.</summary>
        public string MiniBossLabel = "Mini-boss";

        /// <summary>Name shown on the health bar of the <see cref="EnemyKind.Boss"/>.</summary>
        public string BossLabel = "Boss";

        /// <summary>Boss health bar size (width, height). Story 017: reference pixels, framed by <see cref="HudBossBarTexture"/>.</summary>
        public Vector2 BossBarSize = new Vector2(600f, 44f);

        /// <summary>Boss health bar fill colour.</summary>
        public Color BossBarFillColor = new Color(0.9f, 0.2f, 0.2f);

        /// <summary>Boss health bar background colour.</summary>
        public Color BossBarBackColor = new Color(0f, 0f, 0f, 0.7f);

        /// <summary>Font size of the boss name and health text above the bar. Story 017: reference pixels.</summary>
        [Min(8)] public int BossBarFontSize = 20;

        // ---- Story 007: win/lose screens, restart, room strip ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields.
        // Texts are plain English like the rest of the UI. Every size, colour and time is a first guess.

        /// <summary>Cause line on the lose screen when the base reached 0 health.</summary>
        public string LoseBaseText = "The city wall was destroyed";

        /// <summary>Cause line on the lose screen when every player is dead.</summary>
        public string LoseEveryoneText = "Everyone is down";

        /// <summary>Host-only button that starts a new game in the same room.</summary>
        public string RestartButtonText = "Restart";

        /// <summary>Button that leaves the room and returns to the menu (everyone).</summary>
        public string BackToMenuButtonText = "Back to menu";

        /// <summary>Shown instead of the Restart button to everyone but the host.</summary>
        public string WaitingForHostText = "Waiting for the host to restart...";

        /// <summary>Colour of the full-screen overlay behind the end screen (alpha = how much the game is dimmed).</summary>
        public Color EndDimColor = new Color(0f, 0f, 0f, 0.75f);

        /// <summary>Colour of the cause line, the waiting text and the busy text.</summary>
        public Color EndTextColor = Color.white;

        /// <summary>Font size of the cause line under the banner. Story 018: reference pixels (see <see cref="UiReferenceHeight"/>).</summary>
        [Min(8)] public int EndCauseFontSize = 34;

        /// <summary>Font size of the waiting and busy text. Story 018: reference pixels.</summary>
        [Min(8)] public int EndInfoFontSize = 26;

        /// <summary>Font size of the end screen buttons (UiSkin art buttons). Story 018: reference pixels.</summary>
        [Min(8)] public int EndButtonFontSize = 28;

        /// <summary>Size of each end screen button (width, height). Story 018: reference pixels, same height as the menu buttons.</summary>
        public Vector2 EndButtonSize = new Vector2(360f, 72f);

        /// <summary>Vertical gap between the end screen's banner, cause line and buttons. Story 018: reference pixels.</summary>
        [Min(0f)] public float EndSpacing = 18f;

        /// <summary>Story 018: banner shown on a win (Art/UI/banner-VICTORY.png), trimmed to its opaque pixels at runtime. Must be Read/Write (LastWaveSetup sets it).</summary>
        public Texture2D EndWinBannerTexture;

        /// <summary>Story 018: banner shown on a loss (Art/UI/banner-DEFEAT.png), trimmed like the win banner. Must be Read/Write.</summary>
        public Texture2D EndLoseBannerTexture;

        /// <summary>Story 018: height of the end banner in reference pixels; its width follows the trimmed picture's aspect. The banner, cause line and buttons are stacked and centred on the screen.</summary>
        [Min(1f)] public float EndBannerHeight = 420f;

        // ---- Story 041: match summary table and awards on the end screen. Sizes are reference pixels; every value is a first guess. ----

        /// <summary>Story 041: first column header (player name).</summary>
        public string SummaryPlayerHeader = "Player";

        /// <summary>Story 041: column header, enemies killed.</summary>
        public string SummaryKillsHeader = "Kills";

        /// <summary>Story 041: column header, damage dealt to enemies.</summary>
        public string SummaryDamageHeader = "Damage";

        /// <summary>Story 041: column header, wall health restored.</summary>
        public string SummaryRepairedHeader = "Repaired";

        /// <summary>Story 041: column header, friends revived.</summary>
        public string SummaryRevivesHeader = "Revives";

        /// <summary>Story 041: column header, times downed.</summary>
        public string SummaryDownsHeader = "Downs";

        /// <summary>Story 041: row name when no character is known; {0} = player number (slot + 1).</summary>
        public string PlayerNameFormat = "Player {0}";

        /// <summary>Story 041: row name with the character; {0} = player number (slot + 1), {1} = character name.</summary>
        public string PlayerNameWithCharacterFormat = "Player {0} ({1})";

        /// <summary>Story 041: award for the most revives.</summary>
        public string AwardLifesaverText = "Lifesaver";

        /// <summary>Story 041: award for the most wall health repaired.</summary>
        public string AwardMechanicText = "Mechanic";

        /// <summary>Story 041: award for the most kills.</summary>
        public string AwardHunterText = "Hunter";

        /// <summary>Story 041: one award line; {0} = award name, {1} = the leader(s), comma separated on a tie.</summary>
        public string AwardLineFormat = "{0}: {1}";

        /// <summary>Story 041: an award is given only when the best value in its category is at least this (and above 0).</summary>
        [Min(1)] public int AwardMinimumValue = 1;

        /// <summary>Story 041: width of the summary table.</summary>
        [Min(100f)] public float EndTableWidth = 920f;

        /// <summary>Story 041: width of the name column; the five number columns share the rest equally.</summary>
        [Min(50f)] public float EndTableNameWidth = 320f;

        /// <summary>Story 041: height of the header row and of each player row.</summary>
        [Min(8f)] public float EndTableRowHeight = 36f;

        /// <summary>Story 041: extra offset of the table and awards (x, y), added to their place in the stack under the banner.</summary>
        public Vector2 EndTableOffset = Vector2.zero;

        /// <summary>Story 041: font size of the table.</summary>
        [Min(8)] public int EndTableFontSize = 22;

        /// <summary>Story 041: font size of the award lines.</summary>
        [Min(8)] public int EndAwardFontSize = 24;

        /// <summary>Story 041: height of each award line.</summary>
        [Min(8f)] public float EndAwardLineHeight = 32f;

        /// <summary>Story 041: colour of the header row text.</summary>
        public Color EndTableHeaderColor = new Color(1f, 0.85f, 0.4f, 1f);

        /// <summary>Story 041: colour of the numbers.</summary>
        public Color EndTableNumberColor = Color.white;

        /// <summary>Story 041: background of the header row.</summary>
        public Color EndTableHeaderBackColor = new Color(1f, 1f, 1f, 0.18f);

        /// <summary>Story 041: background of every player row.</summary>
        public Color EndTableRowBackColor = new Color(0f, 0f, 0f, 0.45f);

        /// <summary>Story 041: colour of the award lines.</summary>
        public Color EndAwardColor = new Color(1f, 0.85f, 0.4f, 1f);

        /// <summary>Story 041: the stack (banner, table, awards, buttons) is shrunk to fit this fraction of the screen height when it would be taller.</summary>
        [Range(0.5f, 1f)] public float EndMaxStackFraction = 0.96f;

        /// <summary>
        /// Gap between the room strip and the screen corner given by <see cref="RoomStripAnchor"/>, in reference pixels (story 017)
        /// (x from the left or right edge, y from the top or bottom edge).
        /// </summary>
        public Vector2 RoomStripPosition = new Vector2(16f, 16f);

        /// <summary>Size of the room strip in the Game scene (width, height). Story 017: reference pixels, on the <see cref="HudRoomPlateTexture"/> plate.</summary>
        public Vector2 RoomStripSize = new Vector2(400f, 46f);

        /// <summary>
        /// Screen corner the room strip sits in, as a fraction of the screen (0,0 = top-left, 1,0 = top-right). Story 016
        /// moved it to the top-right (1,0) so it no longer covers the base at the far left; the wave label and boss bars
        /// hold the top centre.
        /// </summary>
        public Vector2 RoomStripAnchor = new Vector2(1f, 0f);

        /// <summary>Font size of the room strip. Story 017: reference pixels.</summary>
        [Min(8)] public int RoomStripFontSize = 20;

        /// <summary>Word before the join code on the room strip.</summary>
        public string RoomStripCodeLabel = "Room";

        /// <summary>Word before the player count on the room strip.</summary>
        public string RoomStripPlayersLabel = "Players";

        // ---- Story 012: upgrade cards between waves ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields.
        // Every number is a first guess for the designer to tune.

        /// <summary>The upgrade set. Each rest, every player is dealt <see cref="UpgradeChoicesPerRest"/> distinct kinds from it (a kind listed twice counts once).</summary>
        public UpgradeDefinition[] Upgrades =
        {
            new UpgradeDefinition { Kind = UpgradeKind.Damage,      DisplayName = "Damage",       Value = 0.20f, IsPercent = true },
            new UpgradeDefinition { Kind = UpgradeKind.FireRate,    DisplayName = "Fire rate",    Value = 0.15f, IsPercent = true },
            new UpgradeDefinition { Kind = UpgradeKind.MoveSpeed,   DisplayName = "Move speed",   Value = 0.10f, IsPercent = true },
            new UpgradeDefinition { Kind = UpgradeKind.MaxHealth,   DisplayName = "Max health",   Value = 25f,   IsPercent = false },
            new UpgradeDefinition { Kind = UpgradeKind.RepairSpeed, DisplayName = "Repair speed", Value = 0.30f, IsPercent = true },
            new UpgradeDefinition { Kind = UpgradeKind.ReviveSpeed, DisplayName = "Revive speed", Value = 0.30f, IsPercent = true },
        };

        /// <summary>Cards each player is dealt per rest (brief: 3; at most 8).</summary>
        [Range(1, 8)] public int UpgradeChoicesPerRest = 3;

        /// <summary>Hint above the cards.</summary>
        public string UpgradeHintText = "Pick an upgrade (1/2/3)";

        /// <summary>Size of one card (width, height). Story 018: reference pixels; keep the trimmed frame's aspect (about 970 x 1488).</summary>
        public Vector2 UpgradeCardSize = new Vector2(240f, 368f);

        /// <summary>Gap between two cards. Story 018: reference pixels.</summary>
        [Min(0f)] public float UpgradeCardGap = 24f;

        /// <summary>Distance from the bottom of the screen to the bottom of the cards. Story 018: reference pixels.</summary>
        [Min(0f)] public float UpgradeCardBottomMargin = 60f;

        /// <summary>Font size of the card name, in the frame's text panel. Story 018: reference pixels.</summary>
        [Min(8)] public int UpgradeNameFontSize = 24;

        /// <summary>Font size of the card value line, under the name. Story 018: reference pixels.</summary>
        [Min(8)] public int UpgradeValueFontSize = 20;

        /// <summary>Font size of the key number in the icon window's top-left corner. Story 018: reference pixels.</summary>
        [Min(8)] public int UpgradeKeyFontSize = 22;

        /// <summary>Font size of the hint. Story 018: reference pixels.</summary>
        [Min(8)] public int UpgradeHintFontSize = 26;

        /// <summary>Colour of the card name and the hint.</summary>
        public Color UpgradeNameColor = Color.white;

        /// <summary>Colour of the card value line and key number.</summary>
        public Color UpgradeValueColor = new Color(0.55f, 1f, 0.6f, 1f);

        // Story 018: card art. The frames are trimmed together to their opaque pixels at runtime; the rectangles below
        // are fractions of the trimmed frame (x, y from its top-left; width, height), measured from the 1024 x 1536
        // source (opaque area about x 27-996, y 24-1511; magenta icon hole about x 198-825, y 148-772; text panel
        // about x 100-920, y 852-1434).

        /// <summary>Story 018: card frame (Art/UI/Upgrades/frame-blue.png). Its icon window is a transparent hole. Must be Read/Write (LastWaveSetup sets it).</summary>
        public Texture2D UpgradeFrameTexture;

        /// <summary>Story 018: card frame drawn instead of <see cref="UpgradeFrameTexture"/> while the mouse is over the card (Art/UI/Upgrades/frame-gold.png). Must be Read/Write.</summary>
        public Texture2D UpgradeFrameHoverTexture;

        /// <summary>Story 018: the upgrade icon sheet (Art/UI/Upgrades/icon-upgrade.png), cut into <see cref="UpgradeIconGrid"/> cells in <see cref="UpgradeKind"/> order. Must be Read/Write.</summary>
        public Texture2D UpgradeIconsTexture;

        /// <summary>Story 018: columns and rows of the upgrade icon sheet (3 x 2 cells of 512 px: Damage, FireRate, MoveSpeed / MaxHealth, RepairSpeed, ReviveSpeed).</summary>
        public Vector2Int UpgradeIconGrid = new Vector2Int(3, 2);

        /// <summary>Story 018: the frame's icon window as fractions of the card. Filled with <see cref="UpgradeIconBackColor"/> before the frame is drawn over it, so it is a few pixels larger than the hole and its edges sit under the frame's line.</summary>
        public Rect UpgradeIconWindow = new Rect(0.172f, 0.081f, 0.655f, 0.425f);

        /// <summary>Story 018: the space left around the icon inside <see cref="UpgradeIconWindow"/>, as a fraction of the window's width and height on each side.</summary>
        [Range(0f, 0.4f)] public float UpgradeIconPadding = 0.12f;

        /// <summary>Story 018: fill behind the icon, so the window never shows the game behind the card.</summary>
        public Color UpgradeIconBackColor = new Color(0.05f, 0.07f, 0.10f, 1f);

        /// <summary>Story 018: where the name and value text go, as fractions of the card: the frame's lower panel, inset from its edges. The name takes the top <see cref="UpgradeNameShare"/>, the value the rest.</summary>
        public Rect UpgradeTextPanel = new Rect(0.09f, 0.567f, 0.82f, 0.37f);

        /// <summary>Story 018: share of <see cref="UpgradeTextPanel"/>'s height given to the name (the value line wraps in the rest).</summary>
        [Range(0.1f, 0.9f)] public float UpgradeNameShare = 0.4f;

        // ---- Story 013: player art and animation ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields.
        // Every number is a first guess for the designer to tune.

        /// <summary>Width and height of one cell in the player sprite sheets, in pixels (the sheets are 6 x 4 cells).</summary>
        [Min(1)] public int PlayerSheetCellPixels = 256;

        /// <summary>
        /// Pixels per world unit for the player sprites: sets how big the soldier is drawn. The soldier is about
        /// 190 pixels tall in its cell, so 190 makes it about 1 unit tall, the size of the old square body.
        /// The collider does not change with this.
        /// </summary>
        [Min(1f)] public float PlayerSpritePixelsPerUnit = 190f;

        /// <summary>
        /// Vertical offset of the sprite's cell bottom from the player centre, in world units. The sprite pivot is the
        /// bottom of the cell and the soldier's feet sit 16 px above it, so -0.5 - 16/190 = -0.584 puts the feet 0.5 below
        /// the player centre (where the old 1-unit box ended). The polygon hitbox (story 015) follows the sprite, so it moves with this.
        /// </summary>
        public float PlayerSpriteOffsetY = -0.584f;

        // ---- Drop shadows (soft ovals under players and enemies) ----

        /// <summary>Darkness of the drop shadow at its centre, 0 (none) to 1 (black). It fades to nothing at the edge.</summary>
        [Range(0f, 1f)] public float ShadowAlpha = 0.45f;

        /// <summary>Shadow height as a fraction of its width: a flat oval, as seen from the map's high side angle.</summary>
        [Range(0.05f, 1f)] public float ShadowHeightRatio = 0.3f;

        /// <summary>Sorting order of the shadows: below the base (-1) and the characters (0), above the map (-100).</summary>
        public int ShadowSortingOrder = -2;

        /// <summary>Player shadow width in world units (the soldier's body is about 0.75 wide).</summary>
        [Min(0f)] public float PlayerShadowWidth = 1.1f;

        /// <summary>Local Y of the player's feet, where the shadow is centred (the feet sit half a unit below the player's centre).</summary>
        public float PlayerShadowFeetY = -0.56f;

        /// <summary>Enemy shadow width as a multiple of its kind's ColliderSize.x (it scales with Size for the bosses).</summary>
        [Min(0f)] public float EnemyShadowWidthScale = 1.1f;

        /// <summary>Frames per second of the idle loop.</summary>
        [Min(0f)] public float PlayerIdleFps = 6f;

        /// <summary>Frames per second of the walk loop (while the player's position is changing).</summary>
        [Min(0f)] public float PlayerWalkFps = 12f;

        /// <summary>Frames per second of the repair/revive loop (while holding E with something to repair or revive).</summary>
        [Min(0f)] public float PlayerRepairFps = 8f;

        /// <summary>Frames per second of the falling, lying, death and getting-up animations.</summary>
        [Min(0f)] public float PlayerDownFps = 8f;

        /// <summary>Seconds the shoot animation lasts after each shot; the whole row is played in this time. About the fire interval keeps it continuous while firing.</summary>
        [Min(0.01f)] public float PlayerShootSeconds = 0.3f;

        /// <summary>Seconds the hurt flinch lasts after losing health while still standing; the whole row is played in this time.</summary>
        [Min(0.01f)] public float PlayerHurtSeconds = 0.3f;

        /// <summary>First frame (0-based) of the lying pose in the downed row. After the fall plays once, frames from here to the last loop.</summary>
        [Min(0)] public int PlayerDownedLoopStartFrame = 4;

        /// <summary>
        /// First frame (0-based) of the death row that is played. A player only ever dies from Downed (lying on the
        /// ground), and the original death row started from a standing pose (then 4 skipped it). The redrawn row starts
        /// from the downed pose, so 0 plays it all.
        /// </summary>
        [Min(0)] public int PlayerDeathStartFrame = 0;

        /// <summary>
        /// Pixel nudge (in sheet pixels, facing right) applied while the death row plays, so it lines up with the
        /// downed pose: in player-b.png the death row sits 12 px further right and 18 px higher than row 2 frame 6.
        /// </summary>
        public Vector2 PlayerDeathRowOffsetPixels = new Vector2(-12f, -18f);

        /// <summary>Seconds the last death frame stays visible before the body is hidden (a dead player is out of play until the wave ends).</summary>
        [Min(0f)] public float PlayerDeadHoldSeconds = 1.5f;

        /// <summary>A player counts as walking when its position changes faster than this, in world units per second.</summary>
        [Min(0f)] public float PlayerWalkSpeedThreshold = 0.3f;

        /// <summary>Seconds the walk animation continues after movement stops, so network smoothing does not make it flicker.</summary>
        [Min(0f)] public float PlayerWalkStopDelaySeconds = 0.12f;

        /// <summary>The aim must be at least this far sideways (the X of the unit aim direction, 0 to 1) before the soldier turns around.</summary>
        [Range(0f, 1f)] public float PlayerFacingDeadZone = 0.1f;

        // ---- Story 019: separate arm + rifle rotating at the shoulder (design/game-brief.md Feature 19, "แบบ A") ----
        // Pixel positions are measured from the art, top-left origin like the art is described. The rest are first
        // guesses for the designer to tune. Older GameConfig.asset files take these defaults.

        /// <summary>
        /// The body's shoulder joint in a player-body.png cell, in pixels from the cell's top-left, facing right.
        /// The arm's shoulder pivot is placed here (mirrored when facing left), so the shoulder caps overlap.
        /// </summary>
        public Vector2 PlayerBodyShoulderPixel = new Vector2(103f, 122f);

        /// <summary>
        /// Extra shoulder nudge per body row (0 idle, 1 walk, 2 hit), in body pixels, facing right, added to
        /// <see cref="PlayerBodyShoulderPixel"/>. Missing rows count as zero.
        /// </summary>
        public Vector2[] PlayerBodyShoulderRowOffsetPixels = { Vector2.zero, Vector2.zero, Vector2.zero };

        /// <summary>The shoulder pivot of the arm piece in player-arms-rifle.png, in pixels from the image's top-left. The arm rotates around it.</summary>
        public Vector2 PlayerArmShoulderPixel = new Vector2(612f, 632f);

        /// <summary>The muzzle tip in player-arms-rifle.png, in pixels from the image's top-left. Bullets and the muzzle flash start here.</summary>
        public Vector2 PlayerArmMuzzlePixel = new Vector2(787f, 637f);

        /// <summary>Pixels per world unit of the arm piece: the arm art is drawn larger than the body sheet, so this is above <see cref="PlayerSpritePixelsPerUnit"/>.</summary>
        [Min(1f)] public float PlayerArmPixelsPerUnit = 300f;

        /// <summary>The arm turns at most this many degrees up or down from horizontal. Aiming further still fires toward the mouse; the arm holds at the limit.</summary>
        [Range(0f, 90f)] public float PlayerArmClampDegrees = 60f;

        /// <summary>The arm draws this many sorting orders above the body (the muzzle flash one more): in front of the body, under the HUD.</summary>
        public int PlayerArmSortingOffset = 1;

        /// <summary>Frames of muzzle-flash.png played per shot, in reading order (the 2 x 2 grid's 4th cell holds only sparks).</summary>
        [Range(1, 4)] public int PlayerMuzzleFlashFrames = 3;

        /// <summary>Frames per second of the muzzle flash.</summary>
        [Min(0.01f)] public float PlayerMuzzleFlashFps = 30f;

        /// <summary>Pixels per world unit of muzzle-flash.png (627 px cells): sets how big the flash is drawn.</summary>
        [Min(1f)] public float PlayerMuzzleFlashPixelsPerUnit = 1600f;

        /// <summary>Extra scale on the muzzle flash, on top of its pixels per unit.</summary>
        [Min(0f)] public float PlayerMuzzleFlashScale = 1f;

        /// <summary>The owner sends its aim angle rounded to this many degrees (a 16-bit value); remote players smooth toward it.</summary>
        [Min(0.01f)] public float PlayerAimSyncStepDegrees = 0.5f;

        /// <summary>How fast a remote player's arm catches up with the synced aim angle (exponential rate per second; higher = snappier).</summary>
        [Min(0f)] public float PlayerAimRemoteSmoothing = 20f;

        // ---- Story 014: enemy art, bullet art and hit spark ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields.
        // Sheet numbers are measured from the art; the rest are first guesses for the designer to tune.

        /// <summary>Width and height of one cell in the enemy sheets, in pixels (the sheets are 6 x 4 cells: idle, walk, attack, death rows).</summary>
        [Min(1)] public int EnemySheetCellPixels = 256;

        // Story 026: the per-kind enemy looks (pixels per unit, feet gap, collider size, animation speed) are measured from each
        // map's sheets, so they moved to MapDefinition (NormalLook, MiniBossLook, BossLook).

        /// <summary>Frames per second of the enemy idle loop.</summary>
        [Min(0f)] public float EnemyIdleFps = 6f;

        /// <summary>Frames per second of the enemy walk loop.</summary>
        [Min(0f)] public float EnemyWalkFps = 10f;

        /// <summary>
        /// Seconds the attack animation lasts from the moment an enemy's hit lands on a player or the base; the whole
        /// row is played in this time. Keep it below the hit intervals so the pose returns to walk or idle between hits.
        /// </summary>
        [Min(0.01f)] public float EnemyAttackSeconds = 0.5f;

        /// <summary>Frames per second of the death animation (the row is played once).</summary>
        [Min(0f)] public float EnemyDeathFps = 10f;

        /// <summary>Seconds the last death frame stays on screen before the body disappears.</summary>
        [Min(0f)] public float EnemyDeathHoldSeconds = 0.5f;

        /// <summary>An enemy counts as walking when its position changes faster than this, in world units per second.</summary>
        [Min(0f)] public float EnemyWalkSpeedThreshold = 0.3f;

        /// <summary>Seconds the walk animation continues after movement stops, so physics steps and network smoothing do not make it flicker.</summary>
        [Min(0f)] public float EnemyWalkStopDelaySeconds = 0.12f;

        /// <summary>An enemy turns to face left or right only when it moves sideways faster than this, in world units per second; otherwise it keeps its facing.</summary>
        [Min(0f)] public float EnemyFacingMinSpeed = 0.1f;

        /// <summary>The way a new enemy faces before it has moved: true = left (towards the base, which is on the left).</summary>
        public bool EnemyStartsFacingLeft = true;

        /// <summary>Pixels per world unit of bullet.png (1254 px square, the bullet is 476 x 80 px in its middle): 1000 makes the bullet about 0.48 units long.</summary>
        [Min(1f)] public float BulletSpritePixelsPerUnit = 1000f;

        /// <summary>Cell columns in bullet-impact.png (the 4 spark frames are in the top row; the image is 1254 px, so cells are 313.5 px).</summary>
        [Min(1)] public int ImpactSheetColumns = 4;

        /// <summary>Cell rows in bullet-impact.png (only the top row has frames).</summary>
        [Min(1)] public int ImpactSheetRows = 4;

        /// <summary>Spark frames played, taken from the left of the top row.</summary>
        [Min(1)] public int ImpactFrameCount = 4;

        /// <summary>Pixels per world unit of the spark cells: 300 makes a cell about 1 unit, the bright burst about 0.5.</summary>
        [Min(1f)] public float ImpactPixelsPerUnit = 300f;

        /// <summary>Frames per second of the spark; 16 plays the 4 frames in a quarter of a second.</summary>
        [Min(0.1f)] public float ImpactFps = 16f;

        // ---- Story 016: menu art, shared button and panel skin (UiSkin) ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields.
        // Sizes and positions are reference pixels: pixels on a screen UiReferenceHeight tall, scaled with the screen
        // height, so the layout keeps its proportions at any resolution. Every number is a first guess to tune.

        /// <summary>Full-screen picture behind the room menu while not in a room (Art/UI/menu-background.png). Set by LastWaveSetup.</summary>
        public Texture2D MenuBackgroundTexture;

        /// <summary>Game name logo above the menu buttons (Art/UI/logo-name.png; its empty margins are trimmed at load). Set by LastWaveSetup.</summary>
        public Texture2D MenuLogoTexture;

        /// <summary>Button picture, normal state (Art/UI/button.png). Must be Read/Write (LastWaveSetup sets it) so its margins can be trimmed.</summary>
        public Texture2D UiButtonTexture;

        /// <summary>Button picture while the mouse is over it (Art/UI/button-hover-state.png). Same size as <see cref="UiButtonTexture"/>.</summary>
        public Texture2D UiButtonHoverTexture;

        /// <summary>Button picture while it is held down (Art/UI/button-pressed-state.png). Same size as <see cref="UiButtonTexture"/>.</summary>
        public Texture2D UiButtonPressedTexture;

        /// <summary>Panel picture behind the menu rows (Art/UI/dialog-panel.png). Must be Read/Write (LastWaveSetup sets it).</summary>
        public Texture2D UiPanelTexture;

        /// <summary>Screen height, in pixels, at which the reference-pixel sizes below are drawn 1:1 (1080). A 720 px screen draws them at 2/3.</summary>
        [Min(1f)] public float UiReferenceHeight = 1080f;

        /// <summary>Where the logo is drawn, in reference pixels from the top-left (x, y, width, height). The logo keeps its aspect inside this box.</summary>
        public Rect MenuLogoRect = new Rect(60f, 110f, 500f, 150f);

        /// <summary>Top-left corner of the menu panel, in reference pixels. Left of the base in the menu picture, under the logo.</summary>
        public Vector2 MenuPanelPosition = new Vector2(80f, 300f);

        /// <summary>Menu panel width in reference pixels. Its height follows the rows it holds.</summary>
        [Min(1f)] public float MenuPanelWidth = 460f;

        /// <summary>Space between the panel edge and its rows, in reference pixels (x left and right, y top and bottom); keeps the rows inside the panel frame.</summary>
        public Vector2 MenuPanelPadding = new Vector2(48f, 46f);

        /// <summary>Height of a menu button, in reference pixels.</summary>
        [Min(1f)] public float MenuButtonHeight = 72f;

        /// <summary>Height of the room code field, in reference pixels.</summary>
        [Min(1f)] public float MenuFieldHeight = 52f;

        /// <summary>Smallest height of a text row, in reference pixels (longer text wraps and the row grows).</summary>
        [Min(1f)] public float MenuLabelHeight = 32f;

        /// <summary>Vertical gap between two menu rows, in reference pixels.</summary>
        [Min(0f)] public float MenuRowSpacing = 14f;

        /// <summary>Font size of menu button text, in reference pixels.</summary>
        [Min(8)] public int MenuButtonFontSize = 28;

        /// <summary>Font size of menu text rows (room code hint, players, messages), in reference pixels.</summary>
        [Min(8)] public int MenuLabelFontSize = 22;

        /// <summary>Font size inside the room code field, in reference pixels.</summary>
        [Min(8)] public int MenuFieldFontSize = 26;

        /// <summary>Colour of the error/status message under the menu rows.</summary>
        public Color MenuMessageColor = new Color(1f, 0.6f, 0.6f, 1f);

        // ---- Story 022: Main Menu, room page and How to Play (Network/RoomMenu). All three use the menu panel above. ----

        /// <summary>Story 022: Main Menu button that opens the room page (Create / Join).</summary>
        public string MainMenuPlayText = "Play";

        /// <summary>Story 022: Main Menu button that opens the How to Play page.</summary>
        public string MainMenuHowToPlayText = "How to Play";

        /// <summary>Story 022: Main Menu button that opens the Setting screen.</summary>
        public string MainMenuSettingText = "Setting";

        /// <summary>Story 022: Main Menu button that closes the game.</summary>
        public string MainMenuQuitText = "Quit";

        /// <summary>Story 022: last button on the room and How to Play pages; returns to the Main Menu.</summary>
        public string MenuBackText = "Back";

        // ---- Story 025: online timeout ----

        /// <summary>Story 025: message when Create room / Join room cannot reach the online service in time, or the network is down.</summary>
        public string OnlineUnreachableText = "Could not reach the online service. Check your internet and try again.";

        /// <summary>Story 025: message when Create room or Join room is pressed while a timed-out online attempt is still being cleaned up.</summary>
        public string OnlineCleanupText = "Cleaning up the last online attempt... Try again in a moment.";

        /// <summary>Story 025: seconds the online sign-in, and then the session create or join, may each take before giving up.</summary>
        [Min(1f)] public float OnlineTimeoutSeconds = 15f;

        // ---- Story 027, story 050: Free Play screen (difficulty only). All positions are in reference pixels (see UiReferenceHeight). ----
        // The pages use the menu panel (MenuPanelPosition, MenuPanelPadding, MenuButtonHeight, MenuRowSpacing) like the other menu pages.

        /// <summary>Story 027: width of the Free Play page's panel (wider than <see cref="MenuPanelWidth"/> so the three difficulty buttons sit side by side).</summary>
        [Min(1f)] public float FreePlayPanelWidth = 880f;

        /// <summary>Story 027: heading above the difficulty buttons.</summary>
        public string FreePlayDifficultyTitleText = "Choose a difficulty";

        /// <summary>Story 027: font size of the difficulty buttons, in reference pixels.</summary>
        [Min(8)] public int FreePlayChoiceFontSize = 24;

        /// <summary>Story 027: colour of the outline drawn round the chosen difficulty.</summary>
        public Color FreePlaySelectedColor = new Color(1f, 0.82f, 0.25f, 1f);

        /// <summary>Story 027: thickness of that outline, in reference pixels.</summary>
        [Min(1f)] public float FreePlaySelectedThickness = 5f;

        /// <summary>Story 027: gap between two buttons in a row of choices, in reference pixels.</summary>
        [Min(0f)] public float FreePlayChoiceGap = 14f;

        /// <summary>Story 027: button that creates an online room with the chosen difficulty.</summary>
        public string FreePlayCreateRoomText = "Create room";

        /// <summary>Story 027: button that opens the join page (a friend joins with the host's difficulty).</summary>
        public string FreePlayJoinRoomText = "Join room";

        /// <summary>Story 027: join page, line above the code field.</summary>
        public string JoinCodeLabelText = "Room code:";

        /// <summary>Story 027: join page, line telling the joiner who picks the difficulty.</summary>
        public string JoinHostChoosesText = "The host chooses the difficulty.";

        /// <summary>Story 027: join page, the button that joins with the typed code.</summary>
        public string JoinButtonText = "Join";

        /// <summary>Story 027: lobby line showing the host's choice; {0} is the difficulty name.</summary>
        public string LobbyMatchFormat = "Difficulty: {0}";

        /// <summary>Story 022: How to Play panel width in reference pixels (wider than <see cref="MenuPanelWidth"/> so each line fits on one row). Its height follows the lines.</summary>
        [Min(1f)] public float HowToPlayPanelWidth = 720f;

        /// <summary>Story 022: title at the top of the How to Play panel.</summary>
        public string HowToPlayTitleText = "How to Play";

        /// <summary>Story 022: How to Play lines, one row each, top to bottom (a long line wraps and its row grows). Story 026: <c>{0}</c> in a line is replaced by <see cref="TotalLevels"/>.</summary>
        public string[] HowToPlayLines =
        {
            "WASD: move",
            "Mouse: aim",
            "Left click: shoot",
            "Hold E near the base: repair it",
            "Hold E near a downed friend: revive them",
            "ESC: pause",
            "Goal: survive all {0} levels and defeat the final boss",
        };

        /// <summary>Story 022: font size of the How to Play title, in reference pixels.</summary>
        [Min(8)] public int HowToPlayTitleFontSize = 38;

        /// <summary>Story 022: font size of the How to Play lines, in reference pixels.</summary>
        [Min(8)] public int HowToPlayFontSize = 28;

        /// <summary>
        /// Reference pixels per pixel of the trimmed button picture. Sets how big the 9-slice corners are drawn: the
        /// trimmed button is about 1230 x 300 px, so 0.3 draws it about 370 x 90 at its natural size.
        /// </summary>
        [Min(0.01f)] public float UiButtonArtScale = 0.3f;

        /// <summary>Reference pixels per pixel of the trimmed panel picture (about 1190 px square), so the frame and rivets keep a sensible size.</summary>
        [Min(0.01f)] public float UiPanelArtScale = 0.35f;

        /// <summary>9-slice border of the trimmed button picture, in its pixels (x left, y right, z top, w bottom): the rounded ends are never stretched.</summary>
        public Vector4 UiButtonBorder = new Vector4(80f, 80f, 70f, 70f);

        /// <summary>9-slice border of the trimmed panel picture, in its pixels (x left, y right, z top, w bottom): the frame and corner rivets are never stretched.</summary>
        public Vector4 UiPanelBorder = new Vector4(110f, 110f, 110f, 110f);

        /// <summary>Colour of button text and menu text: light, to read on the dark button and panel art.</summary>
        public Color UiTextColor = Color.white;

        /// <summary>Colour of the shadow drawn under button and menu text.</summary>
        public Color UiTextShadowColor = new Color(0f, 0f, 0f, 0.85f);

        /// <summary>Offset of the text shadow, in reference pixels (right, down).</summary>
        public Vector2 UiTextShadowOffset = new Vector2(2f, 2f);

        // ---- Story 017: HUD frames, plates and icons (UiSkin.Frame / Bar / Icon) ----
        // Frame pictures are trimmed to their opaque pixels at runtime, scaled to the bar height and 9-sliced across the
        // width. Borders and fill insets are in trimmed-picture pixels (x left, y right, z top, w bottom), measured by eye
        // from the art (player and base frames about 1180 x 125 with a 12 px line; boss about 1225 x 158; wave plate about
        // 1180 x 243; room plate about 1310 x 155). Fill insets sit a little inside the frame line so the line covers the
        // fill's edge. Other sizes are reference pixels. Every number is a first guess to tune.

        /// <summary>Frame of the bar above each player (Art/UI/player-health-bar.png). Must be Read/Write (LastWaveSetup sets it).</summary>
        public Texture2D HudPlayerBarTexture;

        /// <summary>Frame of the base bar, with the shield at its left end (Art/UI/base-health-bar.png). Must be Read/Write.</summary>
        public Texture2D HudBaseBarTexture;

        /// <summary>Frame of a mini-boss or boss bar, spiked with a skull at its left end (Art/UI/boss-health-bar.png). Must be Read/Write.</summary>
        public Texture2D HudBossBarTexture;

        /// <summary>Dark plate behind the "Wave n / total" label (Art/UI/wave.png; the story calls it wave-counter.png). Must be Read/Write.</summary>
        public Texture2D HudWavePlateTexture;

        /// <summary>Plate behind the room code and player count in the Game scene (Art/UI/room-info.png). Must be Read/Write.</summary>
        public Texture2D HudRoomPlateTexture;

        /// <summary>The HUD icon sheet (Art/UI/hud-icons.png), cut into <see cref="HudIconGrid"/> cells in <c>UiSkin.HudIcon</c> order. Must be Read/Write.</summary>
        public Texture2D HudIconsTexture;

        /// <summary>Columns and rows of equal cells the icon sheet is divided into; each icon is trimmed to its opaque pixels within its cell (the sheet is 4 x 4 cells of about 313 px, top two rows used).</summary>
        public Vector2Int HudIconGrid = new Vector2Int(4, 4);

        /// <summary>9-slice border of the player bar frame.</summary>
        public Vector4 HudPlayerBarBorder = new Vector4(16f, 16f, 16f, 16f);

        /// <summary>Inner (fill) area of the player bar frame, as insets from its edges.</summary>
        public Vector4 HudPlayerBarFillInset = new Vector4(9f, 9f, 9f, 9f);

        /// <summary>9-slice border of the base bar frame; the left one holds the shield.</summary>
        public Vector4 HudBaseBarBorder = new Vector4(92f, 16f, 16f, 16f);

        /// <summary>Inner (fill) area of the base bar frame; the fill starts right of the shield.</summary>
        public Vector4 HudBaseBarFillInset = new Vector4(84f, 9f, 9f, 9f);

        /// <summary>9-slice border of the boss bar frame; the left one holds the skull, the others the spikes.</summary>
        public Vector4 HudBossBarBorder = new Vector4(80f, 40f, 38f, 38f);

        /// <summary>Inner (fill) area of the boss bar frame; the fill starts right of the skull.</summary>
        public Vector4 HudBossBarFillInset = new Vector4(74f, 28f, 28f, 30f);

        /// <summary>9-slice border of the wave plate: the chamfered corners and the red line at the bottom.</summary>
        public Vector4 HudWavePlateBorder = new Vector4(40f, 40f, 32f, 48f);

        /// <summary>9-slice border of the room plate: its rounded corners.</summary>
        public Vector4 HudRoomPlateBorder = new Vector4(34f, 34f, 34f, 34f);

        /// <summary>Size of the wave plate at the top centre, in reference pixels (width, height).</summary>
        public Vector2 HudWavePlateSize = new Vector2(320f, 64f);

        /// <summary>Gap between the top of the screen and the wave plate, in reference pixels.</summary>
        [Min(0f)] public float HudWavePlateTop = 12f;

        /// <summary>How far the wave text is lifted from the plate's centre, in reference pixels, so it sits above the red line.</summary>
        public float HudWaveTextLift = 4f;

        /// <summary>Gap between the wave plate and the first boss bar's text, and between two boss bars, in reference pixels.</summary>
        [Min(0f)] public float HudBossBarSpacing = 6f;

        /// <summary>Space between the room plate's left edge and its text, in reference pixels.</summary>
        [Min(0f)] public float HudRoomTextPadding = 24f;

        /// <summary>Side of a HUD icon over a player, in reference pixels.</summary>
        [Min(1f)] public float HudIconSize = 36f;

        /// <summary>Gap between a player's bar and the icon above it (E, wrench, hand, skull), in reference pixels.</summary>
        [Min(0f)] public float HudIconAboveGap = 4f;

        /// <summary>Gap between a player's bar and the icon left of it (hourglass while down, regen while healing), in reference pixels.</summary>
        [Min(0f)] public float HudIconSideGap = 4f;

        /// <summary>
        /// Seconds the regen icon stays up after the last small health rise. Regen runs on the server only, so every
        /// machine infers it from the synced health: a rise of at most (regen per second x this) + 1 points while standing,
        /// from above 0 (revive and respawn start at 0), and below max health.
        /// </summary>
        [Min(0.05f)] public float HudRegenIconHoldSeconds = 0.6f;

        /// <summary>Side of the crosshair drawn at the mouse during play (the OS cursor is hidden), in reference pixels.</summary>
        [Min(1f)] public float CrosshairSize = 40f;

        /// <summary>IMGUI depth of the crosshair: lower draws on top. Below the end screen (-1000) and the upgrade cards (-100).</summary>
        public int CrosshairGuiDepth = -2000;

        // ---- Story 021: Setting screen (UI/SettingsPanel), shared by the Main Menu (022) and the pause menu (024) ----
        // Like the earlier blocks, these defaults apply when an older GameConfig.asset lacks the fields. Sizes are
        // reference pixels (see UiReferenceHeight); the panel is centred on the screen. Every number is a first guess.

        /// <summary>Story 021: volumes used the first time the game runs, before anything is saved (x master, y music, z effects; 0 to 1).</summary>
        public Vector3 SettingsDefaultVolumes = new Vector3(0.8f, 0.7f, 0.8f);

        /// <summary>Story 021: the mode "Fullscreen: On" applies. FullScreenWindow is borderless at the chosen resolution; ExclusiveFullScreen changes the display mode.</summary>
        public FullScreenMode SettingsFullscreenMode = FullScreenMode.FullScreenWindow;

        /// <summary>Story 021: when true the master volume also sets <c>AudioListener.volume</c>, so any sound added later follows it without code.</summary>
        public bool SettingsMasterDrivesAudioListener = true;

        /// <summary>Story 021: size of the Setting panel (width, height), centred on the screen.</summary>
        public Vector2 SettingsPanelSize = new Vector2(780f, 720f);

        /// <summary>Story 021: space between the panel edge and its rows (x left and right, y top and bottom); keeps the rows inside the panel frame.</summary>
        public Vector2 SettingsPanelPadding = new Vector2(70f, 60f);

        /// <summary>Story 021: height of the title row.</summary>
        [Min(1f)] public float SettingsTitleHeight = 56f;

        /// <summary>Story 021: height of one setting row (fullscreen, resolution, each volume).</summary>
        [Min(1f)] public float SettingsRowHeight = 64f;

        /// <summary>Story 021: vertical gap between two rows.</summary>
        [Min(0f)] public float SettingsRowSpacing = 18f;

        /// <summary>Story 021: width of the label column on the left of each row; the control takes the rest.</summary>
        [Min(1f)] public float SettingsLabelWidth = 250f;

        /// <summary>Story 021: size of the fullscreen On/Off button (width, height). With checkbox art the box is the height square.</summary>
        public Vector2 SettingsToggleSize = new Vector2(160f, 64f);

        /// <summary>Story 021: side of the square resolution arrow buttons.</summary>
        [Min(1f)] public float SettingsArrowSize = 64f;

        /// <summary>Story 021: height of a volume slider track, centred in its row.</summary>
        [Min(1f)] public float SettingsSliderHeight = 30f;

        /// <summary>Story 021: width of the percentage text right of each slider.</summary>
        [Min(0f)] public float SettingsValueWidth = 90f;

        /// <summary>Story 021: size of the Apply and Back buttons (width, height).</summary>
        public Vector2 SettingsButtonSize = new Vector2(250f, 72f);

        /// <summary>Story 021: gap between the Apply and Back buttons.</summary>
        [Min(0f)] public float SettingsButtonGap = 36f;

        /// <summary>Story 021: font size of the title.</summary>
        [Min(8)] public int SettingsTitleFontSize = 40;

        /// <summary>Story 021: font size of row labels, the resolution text and the percentages.</summary>
        [Min(8)] public int SettingsLabelFontSize = 26;

        /// <summary>Story 021: font size of the button text (On/Off, arrows, Apply, Back).</summary>
        [Min(8)] public int SettingsButtonFontSize = 28;

        /// <summary>Story 021: overlay drawn over the whole screen behind the panel (alpha = how much is dimmed).</summary>
        public Color SettingsDimColor = new Color(0f, 0f, 0f, 0.6f);

        /// <summary>Story 021: IMGUI depth of the Setting screen: lower draws on top. Above the crosshair (-2000) and the end screen (-1000).</summary>
        public int SettingsGuiDepth = -3000;

        /// <summary>Story 021: title of the Setting screen.</summary>
        public string SettingsTitleText = "Setting";

        /// <summary>Story 021: label of the fullscreen row.</summary>
        public string SettingsFullscreenLabel = "Fullscreen";

        /// <summary>Story 021: label of the resolution row.</summary>
        public string SettingsResolutionLabel = "Resolution";

        /// <summary>Story 021: label of the master volume row.</summary>
        public string SettingsMasterLabel = "Master volume";

        /// <summary>Story 021: label of the music volume row.</summary>
        public string SettingsMusicLabel = "Music";

        /// <summary>Story 021: label of the sound effects volume row.</summary>
        public string SettingsSfxLabel = "Effects";

        /// <summary>Story 021: fullscreen toggle text when on.</summary>
        public string SettingsOnText = "On";

        /// <summary>Story 021: fullscreen toggle text when off (windowed).</summary>
        public string SettingsOffText = "Off";

        /// <summary>Story 021: button that saves and applies the settings (the panel stays open).</summary>
        public string SettingsApplyText = "Apply";

        /// <summary>Story 021: button that closes the panel, dropping changes not yet applied.</summary>
        public string SettingsBackText = "Back";

        /// <summary>Story 024: IMGUI depth of the pause menu: lower draws on top. Above the end screen (-1000) and below the Setting screen (-3000).</summary>
        public int PauseGuiDepth = -1500;

        /// <summary>Story 024: overlay drawn over the whole screen behind the pause menu.</summary>
        public Color PauseDimColor = new Color(0f, 0f, 0f, 0.5f);

        /// <summary>Story 024: pause menu panel size in reference pixels (centred on the screen).</summary>
        public Vector2 PausePanelSize = new Vector2(520f, 540f);

        /// <summary>Story 024: space between the panel edge and its content, in reference pixels (x sides, y top and bottom).</summary>
        public Vector2 PausePanelPadding = new Vector2(48f, 40f);

        /// <summary>Story 024: the line at the top of the pause menu.</summary>
        public string PauseNoticeText = "The game keeps running";

        /// <summary>Story 024: font size of the notice line.</summary>
        [Min(8)] public int PauseNoticeFontSize = 26;

        /// <summary>Story 024: height of the notice line, in reference pixels.</summary>
        public float PauseNoticeHeight = 50f;

        /// <summary>Story 024: size of each pause menu button, in reference pixels.</summary>
        public Vector2 PauseButtonSize = new Vector2(360f, 72f);

        /// <summary>Story 024: vertical gap between pause menu items, in reference pixels.</summary>
        public float PauseButtonGap = 24f;

        /// <summary>Story 024: Resume button text.</summary>
        public string PauseResumeText = "Resume";

        /// <summary>Story 024: Setting button text.</summary>
        public string PauseSettingText = "Setting";

        /// <summary>Story 024: Quit button text.</summary>
        public string PauseQuitText = "Quit";

        /// <summary>Story 024: Main Menu button text.</summary>
        public string PauseMainMenuText = "Main Menu";

        /// <summary>Story 024: confirm dialog panel size in reference pixels (centred on the screen).</summary>
        public Vector2 PauseConfirmPanelSize = new Vector2(640f, 320f);

        /// <summary>Story 024: font size of the confirm dialog question (and the leaving text).</summary>
        [Min(8)] public int PauseConfirmFontSize = 30;

        /// <summary>Story 024: size of the Yes and No buttons, in reference pixels.</summary>
        public Vector2 PauseConfirmButtonSize = new Vector2(200f, 72f);

        /// <summary>Story 024: horizontal gap between Yes and No, in reference pixels.</summary>
        public float PauseConfirmButtonGap = 36f;

        /// <summary>Story 024: question asked before leaving for the main menu.</summary>
        public string PauseConfirmMainMenuText = "Leave the room and return to the main menu?";

        /// <summary>Story 024: question asked before quitting the game.</summary>
        public string PauseConfirmQuitText = "Quit the game?";

        /// <summary>Story 024: Yes button text of the confirm dialog.</summary>
        public string PauseYesText = "Yes";

        /// <summary>Story 024: No button text of the confirm dialog.</summary>
        public string PauseNoText = "No";

        /// <summary>Story 024: longest wait, in seconds, for leaving the room to finish before the game quits anyway.</summary>
        [Min(0f)] public float PauseQuitLeaveTimeoutSeconds = 5f;

        // Story 021: optional art for the Setting controls. Leave a slot empty to use the fallback named on it; set it
        // (LastWaveSetup fills it from Art/UI/ when the file exists) and the new picture is used with no code change.
        // Every picture is trimmed to its opaque pixels at runtime, so it must be Read/Write (LastWaveSetup sets it).

        /// <summary>Story 021: slider track frame (Art/UI/slider-track.png). Empty: <see cref="HudPlayerBarTexture"/> with its border and fill inset.</summary>
        public Texture2D UiSliderTrackTexture;

        /// <summary>Story 021: 9-slice border of <see cref="UiSliderTrackTexture"/>, in its trimmed pixels (x left, y right, z top, w bottom).</summary>
        public Vector4 UiSliderTrackBorder = new Vector4(16f, 16f, 16f, 16f);

        /// <summary>Story 021: fill area of <see cref="UiSliderTrackTexture"/>, as insets from its edges in trimmed pixels.</summary>
        public Vector4 UiSliderTrackFillInset = new Vector4(9f, 9f, 9f, 9f);

        /// <summary>Story 021: slider knob (Art/UI/slider-knob.png), drawn keeping its aspect in <see cref="SettingsSliderKnobSize"/>. Empty: a plain light block with a dark edge.</summary>
        public Texture2D UiSliderKnobTexture;

        /// <summary>Story 021: checkbox when off (Art/UI/checkbox-off.png). Empty (or <see cref="UiCheckboxOnTexture"/> empty): an art button reading On/Off.</summary>
        public Texture2D UiCheckboxOffTexture;

        /// <summary>Story 021: checkbox when on (Art/UI/checkbox-on.png).</summary>
        public Texture2D UiCheckboxOnTexture;

        /// <summary>Story 021: resolution "previous" arrow (Art/UI/arrow-left.png). Empty: an art button reading "&lt;".</summary>
        public Texture2D UiArrowLeftTexture;

        /// <summary>Story 021: resolution "next" arrow (Art/UI/arrow-right.png). Empty: an art button reading "&gt;".</summary>
        public Texture2D UiArrowRightTexture;

        /// <summary>Story 021: size of the slider knob (width, height); taller than the track so it is easy to grab.</summary>
        public Vector2 SettingsSliderKnobSize = new Vector2(22f, 48f);

        /// <summary>Story 021: fallback knob colour (inside) and its edge colour.</summary>
        public Color SettingsSliderKnobColor = new Color(0.92f, 0.92f, 0.88f, 1f);

        /// <summary>Story 021: fallback knob edge colour.</summary>
        public Color SettingsSliderKnobEdgeColor = new Color(0.08f, 0.08f, 0.08f, 1f);

        /// <summary>Story 021: fallback knob edge thickness.</summary>
        [Min(0f)] public float SettingsSliderKnobEdge = 3f;

        /// <summary>Story 021: slider fill colour (the chosen share).</summary>
        public Color SettingsSliderFillColor = new Color(0.85f, 0.65f, 0.25f, 1f);

        /// <summary>Story 021: slider colour of the empty share.</summary>
        public Color SettingsSliderBackColor = new Color(0f, 0f, 0f, 0.7f);

        /// <summary>Story 021: tint multiplied on an art-only button (checkbox, arrow) while the mouse is NOT over it; on hover it is drawn untinted, so it lights up.</summary>
        public Color UiImageButtonIdleTint = new Color(0.82f, 0.82f, 0.82f, 1f);

        /// <summary>The look and hitbox for an enemy kind on the map of the current match (story 026; map 1 when no match is chosen).</summary>
        /// <param name="kind">Enemy kind.</param>
        public EnemyLookDefinition GetEnemyLook(EnemyKind kind)
        {
            return Network.MatchSetup.CurrentMap(this).GetEnemyLook(kind);
        }

        /// <summary>Story 031: the special-enemy row for a kind on the map of the current match; null when the map has none.</summary>
        /// <param name="kind">Enemy kind.</param>
        public SpecialEnemyDefinition GetSpecial(EnemyKind kind)
        {
            return Network.MatchSetup.CurrentMap(this).GetSpecial(kind);
        }

        /// <summary>Story 031: pixels per world unit of the acid glob picture (1254 px image, glob about 0.65 unit long at 1000).</summary>
        [Min(1f)] public float AcidPixelsPerUnit = 1000f;

        /// <summary>Story 031: radius of the acid glob's trigger circle, in world units (what must touch a player or the base).</summary>
        [Min(0.01f)] public float AcidHitRadius = 0.2f;

        /// <summary>Story 031: seconds an acid glob flies before it disappears if it hits nothing.</summary>
        [Min(0.1f)] public float AcidLifetime = 4f;

        /// <summary>Story 031: the acid starts this far in front of the spitter along the line to its target, in world units (its mouth).</summary>
        [Min(0f)] public float AcidSpawnOffset = 0.6f;

        /// <summary>Story 031: a Spitter fires only when the target is closer than its stop distance plus this slack, in world units.</summary>
        [Min(0f)] public float SpitterFireSlack = 0.5f;

        /// <summary>
        /// DEBUG: seconds after the Game scene starts before <c>--force-outcome</c> takes effect, so every
        /// scene object has started. Only used when that command-line argument is given.
        /// </summary>
        [Min(0f)] public float DebugForceOutcomeDelaySeconds = 1f;

        /// <summary>Scene with the room menu. Build index 0.</summary>
        public string MenuSceneName = "Menu";

        /// <summary>Scene the host loads for everyone when pressing Start.</summary>
        public string GameSceneName = "Game";

        // ---- Story 042: team cash and the team shop (Brief MVP feature 42). Every number and text is a first guess. ----

        /// <summary>Story 042: team cash paid when a Normal enemy is killed.</summary>
        [Min(0)] public int CashKillNormal = 5;

        /// <summary>Story 042: team cash paid when a Charger is killed.</summary>
        [Min(0)] public int CashKillCharger = 10;

        /// <summary>Story 042: team cash paid when a Spitter is killed.</summary>
        [Min(0)] public int CashKillSpitter = 10;

        /// <summary>Story 042: team cash paid when a Bomber is killed (not when it blows itself up).</summary>
        [Min(0)] public int CashKillBomber = 12;

        /// <summary>Story 042: team cash paid when a Brute is killed.</summary>
        [Min(0)] public int CashKillBrute = 20;

        /// <summary>Story 042: team cash paid when a mini-boss is killed.</summary>
        [Min(0)] public int CashKillMiniBoss = 100;

        /// <summary>Story 042: team cash paid when the boss is killed.</summary>
        [Min(0)] public int CashKillBoss = 250;

        /// <summary>Story 042: the kill reward for an enemy kind, from the <c>CashKill...</c> fields.</summary>
        /// <param name="kind">The enemy kind that died.</param>
        public int CashForKind(EnemyKind kind)
        {
            switch (kind)
            {
                case EnemyKind.Charger: return CashKillCharger;
                case EnemyKind.Spitter: return CashKillSpitter;
                case EnemyKind.Bomber: return CashKillBomber;
                case EnemyKind.Brute: return CashKillBrute;
                case EnemyKind.MiniBoss: return CashKillMiniBoss;
                case EnemyKind.Boss: return CashKillBoss;
                default: return CashKillNormal;
            }
        }

        /// <summary>Story 042: the cash plate's gap from the screen's top-right corner (x from the right, y from the top), reference pixels. Sits right under the room strip.</summary>
        public Vector2 CashPlatePosition = new Vector2(16f, 70f);

        /// <summary>Story 042: size of the cash plate (width, height), reference pixels; drawn on <see cref="HudRoomPlateTexture"/>.</summary>
        public Vector2 CashPlateSize = new Vector2(400f, 46f);

        /// <summary>Story 042: font size of the cash plate text, reference pixels.</summary>
        [Min(8)] public int CashFontSize = 24;

        /// <summary>Story 042: colour of the cash plate text.</summary>
        public Color CashTextColor = new Color(1f, 0.82f, 0.25f, 1f);

        /// <summary>Story 042: cash plate text; {0} is the label, {1} the team's cash.</summary>
        public string CashFormat = "{0}: {1}";

        /// <summary>Story 042: the word before the amount on the cash plate.</summary>
        public string CashLabel = "Cash";

        /// <summary>Story 042: price of each shop item in team cash, in item order: repair wall, reinforce wall, revival potion, turret.</summary>
        public int[] ShopPrices = { 60, 120, 90, 80 };

        /// <summary>Story 042: button name of each shop item, same order as <see cref="ShopPrices"/>.</summary>
        public string[] ShopNames = { "Repair wall", "Reinforce wall", "Revival potion", "Turret" };

        /// <summary>Story 042: one line under each button; {0} is the item's amount (repair percent, extra wall health, revive percent, turret seconds).</summary>
        public string[] ShopDescriptions =
        {
            "Instantly restores {0}% of the wall's health",
            "+{0} maximum wall health",
            "Instantly revives fallen allies ({0}% health)",
            "Shoots the nearest enemy for {0} seconds",
        };

        /// <summary>Story 042: toast when an item cannot be used now, same order as <see cref="ShopPrices"/>.</summary>
        public string[] ShopUnusableTexts =
        {
            "The wall does not need repairs",
            "The wall cannot be reinforced further",
            "Nobody needs reviving",
            "No room for another turret",
        };

        /// <summary>Story 042: share of the wall's maximum health the repair item restores (0.5 = half).</summary>
        [Range(0f, 1f)] public float ShopRepairFraction = 0.5f;

        /// <summary>Story 042: maximum health the reinforce item adds to the wall.</summary>
        [Min(1)] public int ShopWallMaxHealthAdd = 100;

        /// <summary>Story 042: the wall's maximum health can be raised by the shop up to this value (the item is unusable at it).</summary>
        [Min(1)] public int ShopWallMaxHealthCap = 1000;

        /// <summary>Story 042: share of max health the revival potion gives a revived player (1 = full).</summary>
        [Range(0.01f, 1f)] public float ShopReviveHealthFraction = 1f;

        /// <summary>Story 042: seconds a bought turret exists.</summary>
        [Min(1f)] public float TurretDurationSeconds = 30f;

        /// <summary>Story 042: damage of one turret shot (through the same path as a player's bullet).</summary>
        [Min(1)] public int TurretDamage = 8;

        /// <summary>Story 042: shots per second of one turret.</summary>
        [Min(0.1f)] public float TurretShotsPerSecond = 3f;

        /// <summary>Story 042: world units a turret reaches.</summary>
        [Min(0.5f)] public float TurretRange = 6f;

        /// <summary>Story 042: most turrets at once; the item is unusable while this many exist.</summary>
        [Range(1, 8)] public int TurretMaxActive = 4;

        /// <summary>Story 042: world units in front of the wall's front face a turret stands.</summary>
        public float TurretOffsetX = 1f;

        /// <summary>Story 042: world units between two turrets' rows (they line up on the wall, centred on y 0).</summary>
        [Min(0.1f)] public float TurretSpacingY = 2f;

        /// <summary>Story 042: size of the turret's square, world units.</summary>
        public Vector2 TurretSize = new Vector2(0.6f, 0.6f);

        /// <summary>Story 042: colour of the turret's square (placeholder look).</summary>
        public Color TurretColor = new Color(0.95f, 0.75f, 0.2f, 1f);

        /// <summary>Story 042: sorting order of a turret and its tracer.</summary>
        public int TurretSortingOrder = 1;

        /// <summary>Story 042: seconds a turret's tracer line stays on screen.</summary>
        [Min(0.01f)] public float TurretTracerSeconds = 0.08f;

        /// <summary>Story 042: thickness of the tracer line, world units.</summary>
        [Min(0.01f)] public float TurretTracerWidth = 0.06f;

        /// <summary>Story 042: colour of the tracer line.</summary>
        public Color TurretTracerColor = new Color(1f, 0.95f, 0.5f, 1f);

        /// <summary>Story 042: the shop panel's title.</summary>
        public string ShopTitle = "Team shop";

        /// <summary>Story 042: text on a shop button; {0} is the item name, {1} its price.</summary>
        public string ShopButtonFormat = "{0}  -  {1}";

        /// <summary>Story 042: toast after a purchase; {0} is the item name.</summary>
        public string ShopBoughtFormat = "Bought: {0}";

        /// <summary>Story 042: toast when the team cannot afford the item.</summary>
        public string ShopNotEnoughCashText = "Not enough cash";

        /// <summary>Story 042: toast when the shop is closed (no rest right now, or the game is over).</summary>
        public string ShopClosedText = "The shop is closed";

        /// <summary>Story 042: the shop panel's gap from the screen's top (reference pixels); it sits at the right edge under the cash plate, clear of the upgrade cards.</summary>
        [Min(0f)] public float ShopPanelTop = 130f;

        /// <summary>Story 042: gap between the shop panel and the screen's right edge, reference pixels.</summary>
        [Min(0f)] public float ShopPanelRightMargin = 16f;

        /// <summary>Story 042: width of the shop panel, reference pixels.</summary>
        [Min(100f)] public float ShopPanelWidth = 400f;

        /// <summary>Story 042: space between the panel's edge and its contents, reference pixels.</summary>
        [Min(0f)] public float ShopPanelPadding = 36f;

        /// <summary>Story 042: height of one shop button, reference pixels.</summary>
        [Min(16f)] public float ShopButtonHeight = 64f;

        /// <summary>Story 042: gap between two shop rows, reference pixels.</summary>
        [Min(0f)] public float ShopRowGap = 8f;

        /// <summary>Story 042: font size of the shop title, reference pixels.</summary>
        [Min(8)] public int ShopTitleFontSize = 28;

        /// <summary>Story 042: font size of a shop button, reference pixels.</summary>
        [Min(8)] public int ShopButtonFontSize = 22;

        /// <summary>Story 042: font size of the line under a shop button, reference pixels.</summary>
        [Min(8)] public int ShopDescFontSize = 16;

        /// <summary>Story 042: colour of the line under a shop button.</summary>
        public Color ShopDescColor = new Color(0.85f, 0.85f, 0.8f, 1f);

        /// <summary>Story 042: opacity of a shop row the team cannot afford or cannot use (it is greyed, but still clickable for the reason toast).</summary>
        [Range(0f, 1f)] public float ShopDisabledAlpha = 0.45f;

        /// <summary>Story 042: seconds a shop toast stays up.</summary>
        [Min(0.1f)] public float ShopToastSeconds = 2.5f;

        /// <summary>Story 042: distance from the top of the screen to the toast, reference pixels.</summary>
        [Min(0f)] public float ShopToastTop = 300f;

        /// <summary>Story 042: font size of the toast, reference pixels.</summary>
        [Min(8)] public int ShopToastFontSize = 30;

        /// <summary>Story 042: toast colour after a purchase.</summary>
        public Color ShopToastColor = new Color(0.55f, 1f, 0.55f, 1f);

        /// <summary>Story 042: toast colour for a refused purchase.</summary>
        public Color ShopToastErrorColor = new Color(1f, 0.5f, 0.45f, 1f);

        // ---- Story 049: slot defences (design/game-brief.md Feature 49). Arrays are in DefenceKind order: turret, barricade, mine, heal station ----

        /// <summary>Story 049: price of each slot defence in team cash (turret, barricade, mine, heal station).</summary>
        public int[] DefencePrices = { 100, 60, 40, 80 };

        /// <summary>Story 049: shop name of each slot defence.</summary>
        public string[] DefenceNames = { "Slot turret", "Barricade", "Mine", "Heal station" };

        /// <summary>Story 049: one line under each slot defence's shop button.</summary>
        public string[] DefenceDescriptions =
        {
            "Shoots the nearest enemy in range",
            "Blocks enemies until they break it",
            "Explodes when an enemy steps on it (once)",
            "Heals players standing close",
        };

        /// <summary>Story 049: health of each defence; 0 = cannot be hurt (mine and heal station are not targets).</summary>
        public int[] DefenceHealth = { 120, 200, 0, 0 };

        /// <summary>Story 049: world width of each defence's whole (square) picture: x turret base, y barricade, z mine, w heal station.</summary>
        public Vector4 DefenceImageSizes = new Vector4(1.7f, 1.7f, 1.3f, 1.5f);

        /// <summary>Story 049: pivot (0-1 in the picture) of each defence picture: the bottom of the drawn art, at the slot.</summary>
        public Vector2[] DefencePivots = { new Vector2(0.5f, 0.03f), new Vector2(0.5f, 0.04f), new Vector2(0.5f, 0.36f), new Vector2(0.5f, 0.035f) };

        /// <summary>Story 049: hitbox of each defence in world units (sits on the slot, bottom at the slot). Enemies stop at the turret and barricade box; players and bullets pass through (triggers).</summary>
        public Vector2[] DefenceColliderSizes = { new Vector2(1.2f, 0.7f), new Vector2(0.9f, 1.2f), new Vector2(0.7f, 0.5f), new Vector2(0.9f, 0.8f) };

        /// <summary>Story 049: sorting order of defences (above the wall and shadows, below characters).</summary>
        public int DefenceSortingOrder = -1;

        /// <summary>Story 049: sorting order of the empty-slot markers.</summary>
        public int SlotMarkerSortingOrder = -2;

        /// <summary>Story 049: world width of the turret gun's whole picture.</summary>
        [Min(0.1f)] public float DefenceGunImageSize = 1.3f;

        /// <summary>Story 049: where the gun's turning point sits above the turret's slot point, world units.</summary>
        public Vector2 DefenceGunOffset = new Vector2(0f, 0.65f);

        /// <summary>Story 049: degrees per second the gun turns to a new target.</summary>
        [Min(1f)] public float DefenceGunTurnSpeed = 900f;

        /// <summary>Story 049: distance from the gun's turning point to where its bullets appear, world units.</summary>
        [Min(0f)] public float DefenceMuzzleDistance = 0.7f;

        /// <summary>Story 049: damage of one slot-turret bullet (the same Bullet as a player's).</summary>
        [Min(1)] public int SlotTurretDamage = 10;

        /// <summary>Story 049: shots per second of a slot turret.</summary>
        [Min(0.1f)] public float SlotTurretShotsPerSecond = 2.5f;

        /// <summary>Story 049: world units a slot turret reaches (to the enemy's centre).</summary>
        [Min(0.5f)] public float SlotTurretRange = 7f;

        /// <summary>Story 049: a mine goes off when an enemy's centre is within this distance of it.</summary>
        [Min(0.1f)] public float MineTriggerRadius = 0.9f;

        /// <summary>Story 049: radius of a mine's blast, world units.</summary>
        [Min(0.1f)] public float MineBlastRadius = 2.2f;

        /// <summary>Story 049: damage of a mine's blast at its centre.</summary>
        [Min(1)] public int MineBlastDamage = 60;

        /// <summary>Story 049: share of the blast damage dealt at the blast's edge (falls off linearly from the centre).</summary>
        [Range(0f, 1f)] public float MineEdgeDamageFraction = 0.4f;

        /// <summary>Story 049: a heal station heals standing players within this distance of it, world units.</summary>
        [Min(0.1f)] public float HealStationRange = 2.5f;

        /// <summary>Story 049: health per second a heal station gives each player in range.</summary>
        [Min(0.1f)] public float HealStationPerSecond = 8f;

        /// <summary>Story 049: world size of one cell of the heal effect sheet (4 x 4 cells), looped while a player is in range.</summary>
        [Min(0.1f)] public float HealFxSize = 5f;

        /// <summary>Story 049: frames per second of the heal effect.</summary>
        [Min(1f)] public float HealFxFps = 12f;

        /// <summary>Story 049: frames of the heal effect sheet that are played (the last cells are nearly empty).</summary>
        [Range(1, 16)] public int HealFxFrames = 15;

        /// <summary>Story 049: world size of one cell of the explosion sheet (4 x 4 cells).</summary>
        [Min(0.1f)] public float ExplosionFxSize = 4.5f;

        /// <summary>Story 049: frames per second of the explosion effect.</summary>
        [Min(1f)] public float ExplosionFxFps = 18f;

        /// <summary>Story 049: frames of the explosion sheet that are played.</summary>
        [Range(1, 16)] public int ExplosionFxFrames = 15;

        /// <summary>Story 049: size of the puff when a turret or barricade is destroyed, as a share of <see cref="ExplosionFxSize"/>.</summary>
        [Range(0.1f, 2f)] public float DefenceDestroyFxScale = 0.5f;

        /// <summary>Story 049: repair speed on a defence as a multiple of the player's wall repair rate (hold E).</summary>
        [Min(0.1f)] public float DefenceRepairFactor = 1f;

        /// <summary>Story 049: share of the price paid back when a defence is sold during the rest.</summary>
        [Range(0f, 1f)] public float DefenceSellFraction = 0.5f;

        /// <summary>Story 049: world diameter of an empty-slot marker.</summary>
        [Min(0.1f)] public float SlotMarkerSize = 0.7f;

        /// <summary>Story 049: colour of an empty-slot marker.</summary>
        public Color SlotMarkerColor = new Color(1f, 1f, 1f, 0.45f);

        /// <summary>Story 049: marker colour while a defence is being placed (every free slot).</summary>
        public Color SlotMarkerHighlightColor = new Color(0.55f, 1f, 0.55f, 0.9f);

        /// <summary>Story 049: marker colour of the free slot under the mouse while placing.</summary>
        public Color SlotMarkerHoverColor = new Color(1f, 0.9f, 0.3f, 1f);

        /// <summary>Story 049: marker scale while a defence is being placed.</summary>
        [Min(1f)] public float SlotMarkerHighlightScale = 1.25f;

        /// <summary>Story 049: the mouse picks a free slot within this world distance of it.</summary>
        [Min(0.1f)] public float SlotPickRadius = 0.8f;

        /// <summary>Story 049: the mouse picks a placed defence within this world distance of its hitbox (to sell it).</summary>
        [Min(0f)] public float DefencePickPadding = 0.25f;

        /// <summary>Story 049: health bar of a damaged defence (width, height), reference pixels.</summary>
        public Vector2 DefenceBarSize = new Vector2(80f, 16f);

        /// <summary>Story 049: how far above a defence's slot point its health bar sits, world units.</summary>
        public float DefenceBarOffsetY = 1.3f;

        /// <summary>Story 049: heading of the defence part of the team shop panel.</summary>
        public string ShopDefenceTitle = "Slot defences";

        /// <summary>Story 049: font size of that heading, reference pixels.</summary>
        [Min(8)] public int ShopDefenceTitleFontSize = 20;

        /// <summary>Story 049: height of a slot-defence shop button, reference pixels.</summary>
        [Min(16f)] public float ShopDefenceButtonHeight = 48f;

        /// <summary>Story 049: the hint while a defence is being placed; {0} is its name.</summary>
        public string PlaceHintFormat = "Place {0}: click a free slot  (Esc or right click: cancel)";

        /// <summary>Story 049: font size of the placing hint, reference pixels.</summary>
        [Min(8)] public int PlaceHintFontSize = 26;

        /// <summary>Story 049: distance from the top of the screen to the placing hint, reference pixels.</summary>
        [Min(0f)] public float PlaceHintTop = 250f;

        /// <summary>Story 049: colour of the placing hint.</summary>
        public Color PlaceHintColor = new Color(1f, 0.92f, 0.5f, 1f);

        /// <summary>Story 049: toast after a defence is placed; {0} is its name.</summary>
        public string DefencePlacedFormat = "Placed: {0}";

        /// <summary>Story 049: toast after a defence is sold; {0} is its name, {1} the cash paid back.</summary>
        public string DefenceSoldFormat = "Sold: {0} (+{1})";

        /// <summary>Story 049: toast when the chosen slot already holds a defence.</summary>
        public string DefenceSlotTakenText = "That slot is taken";

        /// <summary>Story 049: toast when every slot is taken (the shop button does nothing).</summary>
        public string DefenceNoFreeSlotText = "No free slot";

        /// <summary>Story 049: toast for a request the server cannot make sense of.</summary>
        public string DefenceInvalidText = "Cannot do that";

        /// <summary>Story 049: text on the Sell button over a selected defence; {0} is the cash it pays back.</summary>
        public string SellButtonFormat = "Sell +{0}";

        /// <summary>Story 049: size of the Sell button, reference pixels.</summary>
        public Vector2 SellButtonSize = new Vector2(150f, 44f);

        /// <summary>Story 049: font size of the Sell button, reference pixels.</summary>
        [Min(8)] public int SellButtonFontSize = 20;

        /// <summary>Story 049: how far above the defence's slot point the Sell button's lower edge sits, world units (above the health bar).</summary>
        public float SellButtonOffsetY = 1.6f;

        // ---- Story 039: arrows and icons for downed allies ----

        /// <summary>Side of the arrow at the screen edge that points to an off-screen downed ally, in reference pixels.</summary>
        [Min(1f)] public float DownedArrowSize = 40f;

        /// <summary>Distance the screen-edge arrows keep from the screen edges, in reference pixels (left, top, right, bottom). The top clears the minimap and wave plate, the bottom the upgrade cards.</summary>
        public Vector4 DownedArrowEdgeMargin = new Vector4(24f, 110f, 24f, 150f);

        /// <summary>Show the distance to the ally beside the arrow.</summary>
        public bool DownedArrowShowDistance = true;

        /// <summary>World units that count as one displayed metre.</summary>
        [Min(0.01f)] public float DownedArrowUnitsPerMetre = 1f;

        /// <summary>Format of the distance text; {0} is the whole number of metres.</summary>
        public string DownedArrowDistanceFormat = "{0} m";

        /// <summary>Font size of the distance text, in reference pixels.</summary>
        [Min(1)] public int DownedArrowDistanceFontSize = 20;

        /// <summary>Width of the distance text box, in reference pixels.</summary>
        [Min(1f)] public float DownedArrowTextWidth = 100f;

        /// <summary>Colour of the distance text.</summary>
        public Color DownedArrowTextColor = Color.white;

        /// <summary>Size of the time-left bar under the arrow or icon, in reference pixels.</summary>
        public Vector2 DownedArrowBarSize = new Vector2(56f, 8f);

        /// <summary>Gap between the arrow, the text and the bar, in reference pixels.</summary>
        [Min(0f)] public float DownedArrowGap = 2f;

        /// <summary>Colour behind the time-left bar.</summary>
        public Color DownedArrowBarBackColor = new Color(0f, 0f, 0f, 0.7f);

        /// <summary>Colour of the time-left bar while there is plenty of time.</summary>
        public Color DownedArrowBarFillColor = new Color(1f, 0.85f, 0.2f, 1f);

        /// <summary>Colour of the time-left bar when the time left is below <see cref="DownedArrowBarLowFraction"/>.</summary>
        public Color DownedArrowBarLowColor = new Color(0.95f, 0.15f, 0.15f, 1f);

        /// <summary>Fraction of the countdown left under which the bar uses the low colour.</summary>
        [Range(0f, 1f)] public float DownedArrowBarLowFraction = 0.3f;

        /// <summary>Side of the marker above the head of a downed ally who is on screen, in reference pixels.</summary>
        [Min(1f)] public float DownedIconSize = 32f;

        /// <summary>How far above the ally's position the marker's bottom sits, in world units.</summary>
        public float DownedIconOffsetY = 1.2f;

        // ---- Story 043: enemy drops (design/game-brief.md Feature 43). Pickup kinds are in PickupKind order: medkit, power box, repair part. Every number and text is a first guess. ----

        /// <summary>
        /// Story 043: per enemy kind, the chance of each drop type. One roll per kill: the three numbers are weights that add up to the
        /// chance of a drop (a total of 1 or more always drops; the type is then picked in proportion). A kind that is not listed never drops.
        /// </summary>
        public DropChanceDefinition[] DropChances =
        {
            new DropChanceDefinition { Kind = EnemyKind.Normal, Medkit = 0.04f, Power = 0.02f, Repair = 0.02f },
            new DropChanceDefinition { Kind = EnemyKind.Charger, Medkit = 0.06f, Power = 0.04f, Repair = 0.03f },
            new DropChanceDefinition { Kind = EnemyKind.Spitter, Medkit = 0.06f, Power = 0.05f, Repair = 0.04f },
            new DropChanceDefinition { Kind = EnemyKind.Bomber, Medkit = 0.05f, Power = 0.03f, Repair = 0.05f },
            new DropChanceDefinition { Kind = EnemyKind.Brute, Medkit = 0.12f, Power = 0.10f, Repair = 0.08f },
            new DropChanceDefinition { Kind = EnemyKind.MiniBoss, Medkit = 0.45f, Power = 0.30f, Repair = 0.25f },
            new DropChanceDefinition { Kind = EnemyKind.Boss, Medkit = 0.45f, Power = 0.30f, Repair = 0.25f },
        };

        /// <summary>Story 043: health a medkit gives the player who takes it (never above their max health).</summary>
        [Min(1)] public int PickupMedkitHeal = 40;

        /// <summary>Story 043: a power box multiplies the taker's bullet damage by this while it lasts (1 = no change).</summary>
        [Min(0.01f)] public float PowerBoxDamageMultiplier = 1.5f;

        /// <summary>Story 043: a power box multiplies the taker's fire rate by this while it lasts (1 = no change).</summary>
        [Min(0.01f)] public float PowerBoxFireRateMultiplier = 1.5f;

        /// <summary>Story 043: seconds a power box lasts (taking another one starts the time again).</summary>
        [Min(0.1f)] public float PowerBoxSeconds = 15f;

        /// <summary>Story 043: share of the wall's maximum health a repair part gives back at once (0.05 = 5%).</summary>
        [Range(0f, 1f)] public float PickupRepairFraction = 0.05f;

        /// <summary>Story 043: true = a pickup that would do nothing for the player touching it (medkit at full health, repair part when the wall is whole or destroyed) stays on the ground for someone who needs it.</summary>
        public bool PickupSkipWhenUseless = true;

        /// <summary>Story 043: a standing player takes a pickup when their body is within this distance of its centre, world units.</summary>
        [Min(0.1f)] public float PickupRadius = 0.9f;

        /// <summary>Story 043: seconds a pickup stays on the ground before it vanishes.</summary>
        [Min(1f)] public float PickupLifetimeSeconds = 20f;

        /// <summary>Story 043: it blinks during the last this many seconds of its life.</summary>
        [Min(0f)] public float PickupBlinkSeconds = 5f;

        /// <summary>Story 043: blinks per second while it blinks.</summary>
        [Min(0.5f)] public float PickupBlinkHz = 4f;

        /// <summary>Story 043: how see-through a blinking pickup gets at its faintest (0 to 1).</summary>
        [Range(0f, 1f)] public float PickupBlinkMinAlpha = 0.2f;

        /// <summary>Story 043: world width of each pickup's picture or square: x medkit, y power box, z repair part.</summary>
        public Vector3 PickupSizes = new Vector3(0.7f, 0.7f, 0.7f);

        /// <summary>Story 043: colour of each pickup (medkit, power box, repair part): the tint of the stand-in square and of its popup text. A real picture is drawn untinted.</summary>
        public Color[] PickupColors =
        {
            new Color(0.3f, 0.85f, 0.35f, 1f),
            new Color(1f, 0.6f, 0.15f, 1f),
            new Color(0.35f, 0.65f, 1f, 1f),
        };

        /// <summary>Story 043: sorting order of pickups on the ground (below characters).</summary>
        public int PickupSortingOrder = -1;

        /// <summary>Story 043: how high, world units, a pickup bobs up and down (0 = still).</summary>
        [Min(0f)] public float PickupBobHeight = 0.08f;

        /// <summary>Story 043: bobs per second.</summary>
        [Min(0f)] public float PickupBobHz = 0.8f;

        /// <summary>Story 043: text that floats up from the player who took a pickup (medkit, power box, repair part). {0} is the heal points, the boost seconds, the wall percent.</summary>
        public string[] PickupPopupFormats = { "+{0} HP", "Power boost {0}s", "Wall +{0}%" };

        /// <summary>Story 043: font size of that text, reference pixels.</summary>
        [Min(8)] public int PickupPopupFontSize = 26;

        /// <summary>Story 043: seconds the text stays up.</summary>
        [Min(0.1f)] public float PickupPopupSeconds = 1.2f;

        /// <summary>Story 043: world units the text rises over its life.</summary>
        public float PickupPopupRise = 1f;

        /// <summary>Story 043: how high above the player's feet the text starts, world units.</summary>
        public float PickupPopupStartY = 1.4f;

        /// <summary>Story 043 test aid (<c>--drop</c>): distance between the pickups it puts on the ground, starting this far right of the host's player, world units.</summary>
        [Min(0.5f)] public float PickupDebugSpacing = 1.6f;

        private static GameConfig _instance;

        /// <summary>
        /// The loaded config asset. Logs an error and returns null when the asset is missing
        /// (run <c>Last Wave &gt; Build Scenes and Prefabs</c> to create it).
        /// </summary>
        public static GameConfig Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = Resources.Load<GameConfig>(ResourcePath);
                    if (_instance == null)
                    {
                        Debug.LogError($"GameConfig not found at Resources/{ResourcePath}. Run 'Last Wave > Build Scenes and Prefabs'.");
                    }
                }
                return _instance;
            }
        }
    }
}
