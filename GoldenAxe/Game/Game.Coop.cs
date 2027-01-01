using System;
using System.Collections.Generic;
using System.Linq;

namespace GoldenAxe;

internal sealed partial class Game
{
    private readonly List<PlayerSlot> m_players = [];
    private CoopInput m_coop;
    private Fighter m_magicCaster;

    public IReadOnlyList<PlayerSlot> Players => m_players;
    public PlayerSlot Player1 => m_players[0];
    public PlayerSlot Player2 => m_players.Count > 1 ? m_players[1] : null;
    public bool Player2Joined => Player2 is { Joined: true, Hero: not null };
    public Fighter Hero2 => Player2Joined ? Player2.Hero : null;
    public bool FriendlyFire { get; set; } = CoopSettings.FriendlyFire;
    public Fighter MagicCaster => m_magicCaster ?? Hero;
    public HeroDefinition MagicCharacter => CharacterOf(MagicCaster);
    public IEnumerable<Fighter> Heroes
    {
        get
        {
            yield return Hero;
            if (Hero2 != null)
                yield return Hero2;
        }
    }

    public IEnumerable<Fighter> AliveHeroes => Heroes.Where(h => h.Health > 0 && h.State != FighterState.Gone);

    internal bool IsHero(Fighter actor) => actor != null && actor.Kind == ActorKind.Hero;

    internal bool IsPlayerControlled(Fighter actor) =>
        IsHero(actor) || actor?.Rider != null && IsHero(actor.Rider);

    internal PlayerSlot SlotOf(Fighter actor)
    {
        if (actor == null)
            return Player1;
        if (actor.Rider != null)
            actor = actor.Rider;
        foreach (var slot in m_players)
            if (slot.Hero == actor)
                return slot;
        return Player1;
    }

    internal HeroDefinition CharacterOf(Fighter actor) => SlotOf(actor).Character;

    internal string HeroKeyOf(Fighter actor) =>
        actor?.Kind == ActorKind.Hero ? CharacterOf(actor).MagicKey : null;

    internal static string HeroKeyFromPalette(int palette) => palette switch
    {
        0x13 => "ax",
        0x14 => "tyris",
        _ => "gilius"
    };

    internal Fighter BodyOf(Fighter hero) => hero?.Mount ?? hero;

    internal Fighter NearestHero(Fighter from)
    {
        Fighter best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var hero in Heroes)
        {
            if (hero.Health <= 0 || hero.State is FighterState.Respawning or FighterState.Gone)
                continue;
            var body = BodyOf(hero);
            var distance = Math.Abs(body.X - from.X) + Math.Abs(body.Z - from.Z) * 2;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = body;
            }
        }
        return best ?? BodyOf(Hero);
    }

    internal bool AnyHeroAlive => Heroes.Any(h => h.Health > 0);

    internal bool AllPlayersOut => m_players.Where(p => p.Joined).All(p =>
        p.OutOfContinues && (p.Hero == null || p.Hero.Health <= 0));

    internal GameInput InputFor(Fighter actor)
    {
        var hero = actor.Rider != null && IsHero(actor.Rider) ? actor.Rider : actor;
        if (hero == Hero)
            return m_coop.Player1;
        if (hero == Hero2)
            return m_coop.Player2;
        return EnemyInput(actor);
    }

    internal int AvailableHeroIndex(int preferred = -1)
    {
        var taken = m_players.Where(p => p.Joined).Select(p => Array.IndexOf(HeroDefinition.All, p.Character)).ToHashSet();
        if (preferred is >= 0 and <= 2 && !taken.Contains(preferred))
            return preferred;
        for (var i = 0; i < HeroDefinition.All.Length; i++)
            if (!taken.Contains(i))
                return i;
        return (Array.IndexOf(HeroDefinition.All, Character) + 1) % HeroDefinition.All.Length;
    }

    internal bool JoinPlayer2(int character = -1)
    {
        if (Player2Joined)
            return false;
        character = AvailableHeroIndex(character);
        var definition = HeroDefinition.All[character];
        var x = Math.Clamp((Hero.Mount ?? Hero).X + 28, Progress + 24, Progress + 280);
        var z = FindFloor(x, Hero.Z + 10, keepVisible: true);
        var hero = Add(ActorKind.Hero, definition.Moves, definition.Palette, HeroHealthLimit, x, z);
        hero.Facing = 1;
        hero.PlayerIndex = 1;
        hero.HeroKey = definition.MagicKey;
        hero.Y = Ground(hero.X, hero.Z);
        hero.Invulnerable = 90;
        var slot = new PlayerSlot(1, definition, hero) { Joined = true, Lives = StartingLives, Potions = 1 };
        if (m_players.Count > 1)
            m_players[1] = slot;
        else
            m_players.Add(slot);
        return true;
    }

    internal bool TryContinue(PlayerSlot slot)
    {
        if (slot?.Hero == null || !slot.OutOfContinues)
            return false;
        slot.OutOfContinues = false;
        slot.Lives = StartingLives;
        slot.Hero.Health = HeroHealthLimit;
        slot.Hero.Vx = slot.Hero.Vy = 0;
        slot.Hero.Facing = 1;
        slot.Hero.X = Progress + 70 + slot.Index * 24;
        slot.Hero.Z = FindFloor(slot.Hero.X, 4240, keepVisible: true);
        slot.Hero.Y = Ground(slot.Hero.X, slot.Hero.Z);
        slot.Hero.Invulnerable = 120;
        slot.Hero.RespawnTick = TickCount;
        slot.Hero.SetState(FighterState.Idle, slot.Hero.Moves.Idle);
        GameOver = false;
        return true;
    }

    private void BindPlayer1()
    {
        Hero.PlayerIndex = 0;
        Hero.HeroKey = Character.MagicKey;
        m_players.Clear();
        m_players.Add(new PlayerSlot(0, Character, Hero) { Joined = true, Lives = Lives, Potions = Potions });
        FriendlyFire = CoopSettings.FriendlyFire;
    }

    internal void SyncPlayer1Resources()
    {
        Player1.Lives = Lives;
        Player1.Potions = Potions;
        Player1.Character = Character;
        Player1.Hero = Hero;
    }

    private void RestorePlayer2(Game previous)
    {
        if (!previous.Player2Joined)
            return;
        JoinPlayer2(Array.IndexOf(HeroDefinition.All, previous.Player2.Character));
        Player2.Lives = previous.Player2.Lives;
        Player2.Potions = previous.Player2.Potions;
        Player2.Score = previous.Player2.Score;
        Player2.OutOfContinues = previous.Player2.OutOfContinues;
        Player2.Hero.Health = previous.Player2.Hero.Health;
        if (Player2.Hero.Health == 0)
            Die(Player2.Hero);
    }

    private void HandleCoopRequests()
    {
        if (m_coop.JoinPlayer2)
            JoinPlayer2();
        if (m_coop.ContinuePlayer1)
            TryContinue(Player1);
        if (m_coop.ContinuePlayer2 && Player2Joined)
            TryContinue(Player2);
        FriendlyFire = CoopSettings.FriendlyFire;
        SyncPlayer1Resources();
    }

    private void ClampHeroesToCamera()
    {
        foreach (var hero in Heroes)
        {
            var body = BodyOf(hero);
            body.X = Math.Clamp(body.X, Progress + 12, Progress + 305);
            if (hero.Mount != null)
                hero.X = body.X;
        }
    }

    private void ScrollCameraForHeroes()
    {
        var stop = m_data.Stops[m_stopIndex];
        double leadX = double.NegativeInfinity;
        double trailX = double.PositiveInfinity;
        Fighter lead = null;
        foreach (var hero in AliveHeroes)
        {
            var body = BodyOf(hero);
            var screenX = Project(body.X, body.Z, body.Y).X;
            if (screenX > leadX)
            {
                leadX = screenX;
                lead = body;
            }
            trailX = Math.Min(trailX, screenX);
        }
        if (lead == null)
            return;
        if (leadX > 160 && trailX > 28)
            CameraX = Math.Max(4096 - 7 - stop, CameraX - Math.Min(4, leadX - 160));
        var cameraRange = CameraRange();
        var z = lead.Z - 4096;
        var floor = Ground(lead.X, lead.Z);
        var feetTarget = m_data.UsesCastleOpeningFraming(Progress) ? 188 : 150;
        var desiredY = lead.State == FighterState.Jumping
            ? CameraY + Math.Max(0, 64 - Project(lead.X, lead.Z, lead.Y).Y)
            : feetTarget - (z - Math.Floor(z / 4) + Math.Min(lead.Y, floor) - 4096);
        CameraY += Math.Clamp(Math.Clamp(desiredY, cameraRange.Low, cameraRange.High) - CameraY, -2, 2);
    }

    private Fighter PickupHero(Fighter item)
    {
        Fighter best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var hero in AliveHeroes)
        {
            if (hero.State == FighterState.Sleeping)
                continue;
            if (Math.Abs(item.Y - hero.Y) >= 8 || Math.Abs(item.X - hero.X) >= 16 || Math.Abs(item.Z - hero.Z) >= 10)
                continue;
            var distance = Math.Abs(item.X - hero.X) + Math.Abs(item.Z - hero.Z);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = hero;
            }
        }
        return best;
    }

    internal void PlaceCampHeroes()
    {
        if (!Player2Joined)
            return;
        var hero = Hero2;
        hero.Mount = hero.Victim = hero.HeldBy = null;
        hero.Vx = hero.Vy = 0;
        hero.Invulnerable = 0;
        hero.Facing = 1;
        hero.X = Hero.X - 36;
        hero.Z = FindFloor(hero.X, Hero.Z + 8, keepVisible: true);
        hero.Y = Ground(hero.X, hero.Z);
        hero.RespawnTick = -1;
        hero.SetState(FighterState.Sleeping);
        hero.Animation.HoldFrame(Player2.Character.SleepFrame);
    }

    private bool TickMagic()
    {
        if (MagicTick < 0)
            return false;
        MagicTick++;
        if (MagicTick == 31)
            EmitSound(ArcadeSound.SpellCharge);
        if (m_nextSpellSound < m_spellSounds.Length && MagicTick == m_spellSounds[m_nextSpellSound].Tick)
        {
            EmitSound(m_spellSounds[m_nextSpellSound].Sound);
            m_nextSpellSound++;
        }
        AddMagicSmoke();
        AddMagicGroundGlow();
        foreach (var hero in Heroes)
            hero.Animation.Tick();
        if (MagicTick == m_magicPeak)
        {
            foreach (var thief in Actors.Where(a => a.Kind == ActorKind.Thief && !a.IsGone).ToArray())
            {
                var point = Project(thief.X, thief.Z, thief.Y);
                if (point.X is >= 0 and < ArcadeData.Width && point.Y is >= 0 and <= ArcadeData.Height)
                    Hit(MagicCaster, thief, 0, false);
            }
            foreach (var enemy in Actors.Where(a => a.IsEnemy && a.State is not (FighterState.Emerging or FighterState.Entering) && a.Health > 0 && a.HeldBy == null && Project(a.X, a.Z, a.Y).X is >= -20 and <= 340).ToArray())
            {
                if (enemy.Health == 0)
                    continue;
                Hit(MagicCaster, enemy, new[] { 0, 4, 8, 16, 24, 32, 40 }[MagicLevel], true);
                if (enemy.Y + 1 >= Ground(enemy.X, enemy.Z))
                {
                    enemy.Y = Ground(enemy.X, enemy.Z);
                    enemy.Vx = enemy.Vy = 0;
                    enemy.SetState(FighterState.Collapsing, enemy.Moves.Collapse);
                    var proneFrame = m_data.Animations[enemy.Moves.GetUp][1].Frame;
                    if (enemy.Animation.Current.Frame == proneFrame)
                        enemy.Animation.Seek(1);
                }
            }
        }
        if (MagicTick >= MagicDuration)
        {
            MagicTick = -1;
            ActiveMagicEffects = [];
            m_magicTargets.Clear();
            MagicCaster.SetState(FighterState.Idle, MagicCaster.Moves.Idle);
            m_magicCaster = null;
        }
        return true;
    }
}
