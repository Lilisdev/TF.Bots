// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/World.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core.Kepler
{
  /// <summary>Ce que la simulation a besoin de savoir du decor.</summary>
  internal interface IWorld
  {
    /// <summary>Un point solide, a l'instant de la photo.</summary>
    bool IsSolid(float x, float y);

    /// <summary>
    /// Lave, ronces, blocs qui ecrasent : ce qui tue au contact sans etre solide - et les
    /// boules a pointes, la ou elles seront <paramref name="time"/> images apres la photo.
    /// </summary>
    bool IsDeadly(float x, float y, float time = 0f);

    /// <summary>
    /// Dans une nappe qui tue au contact - lave, miasma, montee de lave - sans la marge de
    /// securite. Un archer qui part de la marge s'en echappe ; il ne traverse pas la nappe.
    /// </summary>
    bool InsideFlood(float x, float y, float time);

    float WrapX(float x);
    float WrapY(float y);

    /// <summary>
    /// Du solide dans la boite [left, right) x [top, bottom), <paramref name="time"/>
    /// images apres la photo - les plateformes mobiles ont avance d'autant.
    /// </summary>
    bool BoxSolid(float left, float top, float right, float bottom, float time);

    bool PointSolid(float x, float y, float time);

    /// <summary>La boite chevauche-t-elle une plateforme traversable ?</summary>
    bool BoxJumpThru(float left, float top, float right, float bottom, float time);

    /// <summary>Une traversable juste SOUS la boite, pas deja traversee (<c>CollideFirstOutside</c>).</summary>
    bool JumpThruBelow(float left, float top, float right, float bottom, float time);

    /// <summary>
    /// Une traversable touchee par la boite decalee de (dx, dy) mais PAS par la boite en
    /// place : <c>CollideCheckOutside</c>, tel que <c>CheckBelow</c> et l'esquive l'emploient.
    /// </summary>
    bool JumpThruOutside(float left, float top, float right, float bottom, float dx, float dy, float time);

    /// <summary>La boite trempe-t-elle dans la boue ?</summary>
    bool BoxMud(float left, float top, float right, float bottom, float time);

    /// <summary>Un tremplin juste sous la boite : le saut part a -4,3 au lieu de -3,2.</summary>
    bool JumpPadBelow(float left, float top, float right, float bottom);

    /// <summary>Des braises juste sous la boite : l'archer au sol y rebondit (HotCoalsBounce).</summary>
    bool HotCoalsBelow(float left, float top, float right, float bottom);

    /// <summary>
    /// Le sol sous la boite fait-il glisser ? La glace - sauf variante "pas de glissade" -,
    /// ou tout le sol avec la variante "sols glissants".
    /// </summary>
    bool SlipperyBelow(float left, float top, float right, float bottom);

    /// <summary>Le deplacement ENTIER de la plateforme sous la boite, de time a time + dt.</summary>
    bool Carry(float left, float top, float right, float bottom, float time, float dt,
        out int dx, out int dy);

    /// <summary>
    /// Un solide mobile a-t-il avance DANS la boite ? Rend de combien la pousser pour l'en
    /// sortir, dans le sens ou il avance - <c>Solid.Move</c> pousse ce qu'il touche.
    /// </summary>
    bool Pushed(float left, float top, float right, float bottom, float time,
        out int dx, out int dy);
  }

  /// <summary>Une fleche en vol, telle que l'IA la voit.</summary>
  internal struct ThreatArrow
  {
    public Vector2 Position;
    public Vector2 Speed;
    public float Radius;
    public float Weight;
    public bool Erratic;
    public float Hit;
    public bool Blast;

    /// <summary>Elle blesse ce qu'elle touche (<c>Arrow.Dangerous</c>) : tiree, ou en chute droite.</summary>
    public bool Dangerous;

    /// <summary>
    /// Elle ne peut rien contre NOUS : c'est la notre et elle vient de partir
    /// (<c>CannotHit</c>), ou le tir ami est coupe.
    /// </summary>
    public bool Harmless;

    /// <summary>Images de vol tout droit qui lui restent ; ensuite elle retombe.</summary>
    public float Straight;

    /// <summary>
    /// De combien elle tourne vers nous par image tant qu'elle vole droit (radians) : les
    /// fleches du jeu CHERCHENT leur cible, deux degres par image, a moins de soixante-dix
    /// pixels et de quarante degres. Zero si elle ne nous cherche pas.
    /// </summary>
    public float Seek;

    public ArrowTypes Type;

    /// <summary>En vol (tiree, en chute, en train de forer) ; sinon plantee ou a terre.</summary>
    public bool Flying;

    /// <summary>Rebonds deja faits (laser), mur deja traverse (foreuse).</summary>
    public int Bounced;
    public bool Drilled;

    /// <summary>Images avant qu'elle explose toute seule (bombes) ; negatif sinon.</summary>
    public float Fuse;

    /// <summary>Fleche a declenchement armee : elle explosera quand son tireur appuiera.</summary>
    public bool Armed;

    /// <summary>C'est nous qui la declenchons.</summary>
    public bool Ours;
  }

  /// <summary>
  /// Une PHOTO du niveau, prise une fois par image.
  ///
  /// **Deux natures de decor, et deux representations.** Les tuiles du niveau, alignees
  /// sur des cases de dix pixels : une grille de bits les decrit exactement. Tout le reste
  /// - plateformes traversables et mobiles, blocs, boue - est une ENTITE, a une position
  /// quelconque, qui peut bouger : un rectangle, avec sa vitesse mesuree d'une photo a
  /// l'autre.
  ///
  /// **Et des zones mortelles** pour ce qui tue sans etre solide : la lave, le miasma, et
  /// les blocs qui ECRASENT - le ShiftBlock qui va se deplacer, le SensorBlock arme qui
  /// tombera sur le premier qui passe dessous. Kepler s'est fait ecraser par les deux a
  /// la quatrieme partie d'entrainement : leur vitesse mesuree est nulle jusqu'a
  /// l'instant ou ils partent, il faut donc lire ce qu'ILS savent de leur prochain
  /// mouvement.
  /// </summary>
  internal sealed class WorldSnapshot : IWorld
  {
    private const int CELL = 10;

    /// <summary>Au-dela, un saut de position est une teleportation, pas une vitesse.</summary>
    private const float MAX_PLATFORM_SPEED = 8f;

    /// <summary>Un ShiftBlock qui partira dans moins d'une seconde et demie est un danger.</summary>
    private const float SHIFT_WARNING = 90f;

    private bool[,] solid;
    private bool[,] deadly;

    private int columns;
    private int rows;

    public float Width { get; private set; }
    public float Height { get; private set; }
    public Vector2 Origin { get; private set; }
    public bool Wraps { get; private set; } = true;

    public readonly List<ThreatArrow> Arrows = new List<ThreatArrow>();
    public readonly List<Vector2> Enemies = new List<Vector2>();

    /// <summary>Adversaires qui clignotent : ils viennent d'etre touches (bouclier, casque).</summary>
    public int HurtFoes { get; private set; }

    /// <summary>Les adversaires avec leur VITESSE : c'est elle qui dit ou tirer.</summary>
    public readonly List<(Vector2 At, Vector2 Speed, bool Ducking)> Foes =
        new List<(Vector2, Vector2, bool)>();
    /// <summary>
    /// Les adversaires comme des ARCHERS, pour rejouer leur trajectoire : un archer qui
    /// tombe sur Kepler l'ecrase (voir Reflex.Stomp). Lu sur le joueur, sans reflexion.
    /// </summary>
    public readonly List<ArcherState> Rivals = new List<ArcherState>();
    public readonly List<Vector2> Pickups = new List<Vector2>();
    public readonly List<Vector2> LooseArrows = new List<Vector2>();
    public readonly List<Vector2> ArmedEnemies = new List<Vector2>();

    public bool Coop { get; private set; }
    public Vector2 Exit { get; private set; }
    public bool HasExit { get; private set; }

    private enum SlabKind
    {
      Solid,
      JumpThru,
      Mud,
    }

    /// <summary>Une plateforme-entite, a l'instant de la photo, et sa vitesse.</summary>
    private struct Slab
    {
      public float Left;
      public float Top;
      public float Width;
      public float Height;
      public float VX;
      public float VY;
      public SlabKind Kind;

      /// <summary>Un bloc de proximite : present ou non selon la distance de l'archer.</summary>
      public bool Proximity;

      /// <summary>Son etat a la photo : present (vrai) ou efface (faux).</summary>
      public bool On;
    }

    private readonly List<Slab> slabs = new List<Slab>();

    /// <summary>Une plateforme au moins bouge : sinon ni transport ni poussee a chercher.</summary>
    private bool moving;

    /// <summary>Un bloc de proximite au moins : les tables ne suffisent plus pour le solide.</summary>
    private bool proximityBlocks;

    /// <summary>
    /// Copie figee seulement : les plateformes rangees par case qu'elles couvrent. Le graphe
    /// pose des millions de questions au decor ; chacune ne regarde plus que ses voisines.
    /// </summary>
    private List<int>[] cellSlabs;
    private bool indexed;

    /// <summary>Les plateformes qui debordent d'un niveau sans bouclage : toujours regardees.</summary>
    private readonly List<int> strays = new List<int>();

    private Dictionary<Entity, Vector2> lastPositions = new Dictionary<Entity, Vector2>();
    private Dictionary<Entity, Vector2> positions = new Dictionary<Entity, Vector2>();
    private Level lastLevel;

    /// <summary>Relit tout. Appelee une fois par image, avant de simuler.</summary>
    public void Capture(Level level, Player self)
    {
      if (level == null)
      {
        return;
      }

      Vector2 camera = level.Camera != null ? level.Camera.Position : Vector2.Zero;
      Origin = camera;
      Wraps = camera.X == 0f && camera.Y == 0f;

      // **La taille du monde est celle du NIVEAU, pas celle de l'ecran.** Avec Upscale,
      // Screen.Width vaut 640 ou 960 alors que le jeu reboucle sur 320 : la simulation
      // laissait l'archer depasser le bord - cent dix pixels d'ecart sur une pose. Mais
      // WrapMath.WIDTH ne suffit pas non plus : c'est une constante a 320, alors qu'un
      // niveau large de WiderSet fait 420 de large, et le niveau double du mod Zoom
      // 640 x 480. Kepler n'en voyait que le quart haut-gauche, et rebouclait au milieu.
      // La grille des tuiles, elle, a toujours la taille exacte du niveau.
      //
      // Un niveau qui defile (Scroll, Race) garde la fenetre d'un ecran : c'est elle que
      // Kepler regarde, depuis la camera, sans bouclage.
      Width = WrapMath.WIDTH;
      Height = WrapMath.HEIGHT;

      Grid grid = level.Tiles?.Grid;
      if (Wraps && grid != null && grid.CellsX > 0 && grid.CellsY > 0)
      {
        Width = grid.CellsX * grid.CellWidth;
        Height = grid.CellsY * grid.CellHeight;
      }

      int wantColumns = (int)Math.Ceiling(Width / CELL);
      int wantRows = (int)Math.Ceiling(Height / CELL);

      if (solid == null || columns != wantColumns || rows != wantRows)
      {
        columns = wantColumns;
        rows = wantRows;
        solid = new bool[columns, rows];
        deadly = new bool[columns, rows];
      }

      Entity tiles = level.Tiles;
      Collider tileCollider = tiles != null && tiles.Collidable ? tiles.Collider : null;

      for (int x = 0; x < columns; x++)
      {
        for (int y = 0; y < rows; y++)
        {
          var at = Origin + new Vector2(x * CELL + CELL / 2f, y * CELL + CELL / 2f);

          solid[x, y] = tileCollider != null && tileCollider.Collide(at);
          deadly[x, y] = false;
        }
      }

      MarkHazards(level);

      CapturePlatforms(level, self);
      CapturePads(level);
      CaptureSlippery(level, self);
      CaptureZones(level);
      CaptureHazards(level, self);
      CaptureArrows(level, self);

      Enemies.Clear();
      Foes.Clear();
      Rivals.Clear();
      ArmedEnemies.Clear();
      HurtFoes = 0;
      Exit = Vector2.Zero;
      HasExit = false;

      Coop = IsCoop(level);

      if (Coop)
      {
        CaptureMonsters(level);
      }
      else
      {
        CaptureRivals(level, self);
      }

      Pickups.Clear();
      foreach (Entity entity in level[GameTags.PlayerCollectible])
      {
        Pickups.Add(entity.Position);
      }
    }

    /// <summary>
    /// Les plateformes-entites : solides autres que les tuiles, traversables, boue. La
    /// vitesse est l'ecart a la photo precedente rapporte a la duree de l'image.
    /// </summary>
    private void CapturePlatforms(Level level, Player self)
    {
      if (!ReferenceEquals(level, lastLevel))
      {
        lastPositions.Clear();
        lastLevel = level;
      }

      slabs.Clear();
      positions.Clear();

      float dt = Math.Max(0.1f, KeplerStep.Mult);

      foreach (Entity entity in level[GameTags.Solid])
      {
        if (ReferenceEquals(entity, level.Tiles))
        {
          continue;
        }

        if (entity.Collider is Grid cells)
        {
          MarkGrid(entity, cells, self);
        }
        else
        {
          AddSlab(entity, SlabKind.Solid, dt);
        }
      }

      foreach (Entity entity in level[GameTags.JumpThru])
      {
        AddSlab(entity, SlabKind.JumpThru, dt);
      }

      foreach (Entity entity in level[GameTags.Mud])
      {
        AddSlab(entity, SlabKind.Mud, dt);
      }

      (lastPositions, positions) = (positions, lastPositions);

      moving = false;
      proximityBlocks = false;

      foreach (Slab slab in slabs)
      {
        moving |= slab.VX != 0f || slab.VY != 0f;
        proximityBlocks |= slab.Proximity;
      }

      // Rien ne bouge : les cases et les tables valent aussi pour les simulations de
      // l'image. Les tables ne se refont que si le decor a change depuis.
      indexed = false;

      if (moving)
      {
        solidTable = jumpThruTable = mudTable = null;
        tableSignature = 0;
        return;
      }

      BuildIndex();

      long signature = DecorSignature();

      if (solidTable == null || signature != tableSignature)
      {
        BuildTables();
        tableSignature = signature;
      }
    }

    private long tableSignature;

    /// <summary>
    /// Ce qui distingue un graphe d'un autre sur le meme niveau : le decor fixe, la taille,
    /// et la glace propre a l'archer (les variantes de glissade sont par joueur). Deux
    /// Kepler qui ont la meme empreinte peuvent partager leur graphe.
    /// </summary>
    public long GraphKey()
    {
      unchecked
      {
        long hash = DecorSignature();
        hash = hash * 31 + (long)Width;
        hash = hash * 31 + (long)Height;
        return hash * 4 + (slipperyFloors ? 2 : 0) + (noSlipping ? 1 : 0);
      }
    }

    /// <summary>Une empreinte du decor fixe : tuiles et plateformes. Si elle change, les tables sont perimees.</summary>
    private long DecorSignature()
    {
      unchecked
      {
        long hash = 17;

        for (int x = 0; x < columns; x++)
        {
          for (int y = 0; y < rows; y++)
          {
            hash = hash * 31 + (solid[x, y] ? 1 : 0);
          }
        }

        foreach (Slab slab in slabs)
        {
          hash = hash * 31 + (long)slab.Left;
          hash = hash * 31 + (long)slab.Top;
          hash = hash * 31 + (long)slab.Width;
          hash = hash * 31 + (long)slab.Height;
          hash = hash * 31 + (int)slab.Kind;
        }

        return hash * 31 + (long)Origin.X * 7 + (long)Origin.Y;
      }
    }

    /// <summary>
    /// Un solide en grille autre que les tuiles - les murs de lumiere du mod LightWalls :
    /// une grille sur tout le niveau dont seules quelques cases sont pleines. En bloc, sa
    /// boite couvrait le niveau entier : zero noeud dans le graphe, et Kepler plante sur
    /// place. Il est verse case par case dans la carte des solides, comme les tuiles. Une
    /// case de la carte est pleine des que la grille en touche un morceau : un mur de
    /// quatre pixels bouche toute la case de dix, Kepler voit les murs plus epais qu'ils
    /// ne sont plutot que de s'y cogner.
    ///
    /// Son PROPRE mur ne compte pas : il le traverse. Le mod le dit par un champ
    /// OwnerIndex, lu par reflexion pour ne pas dependre de lui ; sans ce champ, la
    /// grille compte pour tout le monde.
    /// </summary>
    private void MarkGrid(Entity entity, Grid cells, Player self)
    {
      if (!entity.Collidable || (self != null && OwnerIndex(entity) == self.PlayerIndex))
      {
        return;
      }

      for (int x = 0; x < columns; x++)
      {
        for (int y = 0; y < rows; y++)
        {
          if (solid[x, y])
          {
            continue;
          }

          var rect = new Rectangle((int)Origin.X + x * CELL, (int)Origin.Y + y * CELL, CELL, CELL);
          solid[x, y] = cells.Collide(rect);
        }
      }
    }

    private static readonly Dictionary<Type, FieldInfo> ownerFields = new Dictionary<Type, FieldInfo>();

    /// <summary>Le numero du joueur a qui appartient ce solide, ou -1.</summary>
    private static int OwnerIndex(Entity entity)
    {
      Type type = entity.GetType();
      if (!ownerFields.TryGetValue(type, out FieldInfo field))
      {
        field = type.GetField("OwnerIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (field != null && field.FieldType != typeof(int))
        {
          field = null;
        }
        ownerFields[type] = field;
      }
      return field != null ? (int)field.GetValue(entity) : -1;
    }

    private void AddSlab(Entity entity, SlabKind kind, float dt)
    {
      if (entity == null || entity.Collider == null)
      {
        return;
      }

      // **Le bloc de proximite s'efface quand on approche, et revient quand on s'eloigne.**
      // Il est donc gardé meme absent : c'est la distance qui dit s'il est la (voir Hits).
      bool proximity = entity.GetType().Name == "ProximityBlock";

      if (!proximity && kind != SlabKind.Mud && !entity.Collidable)
      {
        return;
      }

      Vector2 at = entity.Position;
      Vector2 speed = Vector2.Zero;

      if (lastPositions.TryGetValue(entity, out Vector2 before))
      {
        speed = (at - before) / dt;

        if (Math.Abs(speed.X) > MAX_PLATFORM_SPEED || Math.Abs(speed.Y) > MAX_PLATFORM_SPEED)
        {
          speed = Vector2.Zero;
        }
      }

      positions[entity] = at;

      slabs.Add(new Slab
      {
        Left = entity.Left,
        Top = entity.Top,
        Width = entity.Right - entity.Left,
        Height = entity.Bottom - entity.Top,
        VX = speed.X,
        VY = speed.Y,
        Kind = kind,
        Proximity = proximity,
        On = entity.Collidable,
      });
    }

    private void CaptureArrows(Level level, Player self)
    {
      Arrows.Clear();
      LooseArrows.Clear();

      foreach (Entity entity in level[GameTags.Arrow])
      {
        var arrow = entity as Arrow;

        if (arrow == null)
        {
          continue;
        }

        bool flying = arrow.State == Arrow.ArrowStates.Shooting
                   || arrow.State == Arrow.ArrowStates.Drilling
                   || arrow.State == Arrow.ArrowStates.Falling
                   || arrow.State == Arrow.ArrowStates.Gravity;

        // Ce qui peut encore exploser : une bombe dont la meche court, une fleche a
        // declenchement qui a un tireur. Desarmees (tombees d'un carquois), ce sont des
        // fleches a ramasser comme les autres.
        float fuse = FuseLeft(arrow);
        bool armed = Armed(arrow, self, out bool ours);

        if (!flying && fuse < 0f && !armed)
        {
          if (arrow.IsCollectible)
          {
            LooseArrows.Add(arrow.Position);
          }

          continue;
        }

        float radius;
        float weight;
        float hit = 8f;

        switch (arrow.ArrowType)
        {
          case ArrowTypes.SuperBomb:
            radius = 48f;
            weight = 4f;
            hit = 42f;
            break;

          case ArrowTypes.Bomb:
          case ArrowTypes.Trigger:
            radius = 30f;
            weight = 3f;
            hit = 26f;
            break;

          case ArrowTypes.Bramble:
            radius = 16f;
            weight = 2f;
            hit = 12f;
            break;

          case ArrowTypes.Laser:
          case ArrowTypes.Prism:
            radius = 14f;
            weight = 2f;
            break;

          default:
            radius = 10f;
            weight = 1f;
            break;
        }

        ArrowKind kind = ArrowKind.Of(arrow.ArrowType);

        Arrows.Add(new ThreatArrow
        {
          Position = arrow.Position,
          Speed = arrow.Speed,
          Radius = radius,
          Weight = weight,
          Hit = hit,
          Blast = fuse >= 0f || armed,
          Erratic = arrow.ArrowType == ArrowTypes.Laser || arrow.ArrowType == ArrowTypes.Prism,
          Dangerous = flying && arrow.Dangerous && !kind.Harmless,
          Harmless = Spares(level, arrow, self),
          Straight = arrow.State == Arrow.ArrowStates.Shooting
              ? Math.Max(0f, ArrowSim.StraightFrames - arrow.TravelFrames)
              : 0f,
          Seek = SeekRate(level, arrow, self, kind),
          Type = arrow.ArrowType,
          Flying = flying,
          Bounced = arrow is LaserArrow laser ? laser.Bounced : 0,
          Drilled = arrow.HasDrilled,
          Fuse = fuse,
          Armed = armed,
          Ours = ours,
        });
      }
    }

    private static FieldInfo bombAlarm;
    private static FieldInfo superBombAlarm;
    private static FieldInfo triggerPlayer;
    private static FieldInfo triggerEnemy;

    /// <summary>Images avant l'explosion d'une bombe dont la meche court ; -1 sinon.</summary>
    private static float FuseLeft(Arrow arrow)
    {
      try
      {
        Alarm alarm = null;

        if (arrow is BombArrow)
        {
          bombAlarm ??= typeof(BombArrow).GetField("explodeAlarm", Private);
          alarm = bombAlarm?.GetValue(arrow) as Alarm;
        }
        else if (arrow is SuperBombArrow)
        {
          superBombAlarm ??= typeof(SuperBombArrow).GetField("explodeAlarm", Private);
          alarm = superBombAlarm?.GetValue(arrow) as Alarm;
        }

        return alarm != null && alarm.Active ? Math.Max(0f, alarm.FramesLeft) : -1f;
      }
      catch (Exception)
      {
        return -1f;
      }
    }

    /// <summary>Une fleche a declenchement qui a un tireur, et si ce tireur est nous.</summary>
    private static bool Armed(Arrow arrow, Player self, out bool ours)
    {
      ours = false;

      if (!(arrow is TriggerArrow))
      {
        return false;
      }

      try
      {
        triggerPlayer ??= typeof(TriggerArrow).GetField("playerDetonator", Private);
        triggerEnemy ??= typeof(TriggerArrow).GetField("enemyDetonator", Private);

        object player = triggerPlayer?.GetValue(arrow);
        ours = player != null && ReferenceEquals(player, self);

        return player != null || triggerEnemy?.GetValue(arrow) != null;
      }
      catch (Exception)
      {
        return false;
      }
    }

    /// <summary>La fleche ne peut pas nous toucher : la notre au depart, ou tir ami coupe.</summary>
    private static bool Spares(Level level, Arrow arrow, Player self)
    {
      if (self == null)
      {
        return false;
      }

      try
      {
        if (arrow.CannotHit == self)
        {
          return true;
        }

        return arrow.PlayerIndex != -1 && !level.Session.CanHurtPlayer(arrow.PlayerIndex, self.PlayerIndex);
      }
      catch (Exception)
      {
        return false;
      }
    }

    /// <summary>
    /// Le virage par image d'une fleche qui nous cherche (<c>Arrow.CanSeek</c> et les
    /// variantes), zero sinon.
    /// </summary>
    private static float SeekRate(Level level, Arrow arrow, Player self, ArrowKind kind)
    {
      float rate = kind.Seek;

      if (self == null || arrow.State != Arrow.ArrowStates.Shooting || arrow.Owner == self)
      {
        return 0f;
      }

      if (arrow.Allegiance == self.Allegiance && arrow.Allegiance != Allegiance.Neutral)
      {
        return 0f;
      }

      try
      {
        if (arrow.PlayerIndex < 0)
        {
          return rate;
        }

        var variants = level.Session.MatchSettings.Variants;

        if (variants.NoSeekingArrows[arrow.PlayerIndex])
        {
          return 0f;
        }

        return variants.SuperSeekingArrows[arrow.PlayerIndex] ? rate * 2f : rate;
      }
      catch (Exception)
      {
        return rate;
      }
    }

    private static bool IsCoop(Level level)
    {
      try
      {
        Modes mode = level.Session.MatchSettings.Mode;
        return mode == Modes.Quest || mode == Modes.DarkWorld;
      }
      catch (Exception)
      {
        return false;
      }
    }

    private void CaptureMonsters(Level level)
    {
      foreach (Entity entity in level.Layers[0].Entities)
      {
        if (entity == null || !entity.Collidable)
        {
          continue;
        }

        if (entity is Enemy || entity.GetType().Name.EndsWith("Boss", StringComparison.Ordinal))
        {
          Enemies.Add(entity.Position);
          continue;
        }

        if (entity is DarkWorldPortal)
        {
          Exit = entity.Position;
          HasExit = true;
        }
      }
    }

    private void CaptureRivals(Level level, Player self)
    {
      foreach (Entity entity in level[GameTags.Player])
      {
        var player = entity as Player;

        if (player == null || player == self || player.Dead)
        {
          continue;
        }

        if (self != null && player.Allegiance == self.Allegiance
            && self.Allegiance != Allegiance.Neutral)
        {
          continue;
        }

        Enemies.Add(player.Position);
        Foes.Add((player.Position, player.Speed, player.State == Player.PlayerStates.Ducking));
        Rivals.Add(new ArcherState
        {
          X = player.X,
          Y = player.Y,
          SpeedX = player.Speed.X,
          SpeedY = player.Speed.Y,
          Facing = (int)player.Facing < 0 ? -1 : 1,
          OnGround = player.OnGround,
          Ducking = player.State == Player.PlayerStates.Ducking,
          Dodging = player.State == Player.PlayerStates.Dodging,
          Hanging = player.State == Player.PlayerStates.LedgeGrab,
          Wings = player.HasWings,
          Boots = player.HasSpeedBoots,
        });

        if (player.Flashing)
        {
          HurtFoes++;
        }

        if (player.Arrows != null && player.Arrows.Count > 0)
        {
          ArmedEnemies.Add(player.Position);
        }
      }
    }

    /// <summary>
    /// Les cases mortelles : le centre de chaque case, contre les entites qui touchent les
    /// archers. Les braises ne tuent pas : elles font rebondir (HotCoalsBelow).
    ///
    /// **Entite par entite, seulement sur les cases qu'elle couvre.** Interroger chaque case
    /// contre toutes les entites coutait cases x entites a chaque image : les cinq cents
    /// tas de neige de Frostfang, sept cent soixante-huit cases, quatre cent mille tests.
    /// Le resultat est le meme, case pour case.
    /// </summary>
    private void MarkHazards(Level level)
    {
      foreach (Entity entity in level[GameTags.PlayerCollider])
      {
        // Les boules a pointes et les ronces ont leur propre lecture, exacte (CaptureHazards) :
        // un point au centre de chaque case de dix pixels passait a cote d'une ronce de
        // huit, et figeait la boule la ou elle etait a l'instant de la photo.
        if (entity.Collider == null || entity is Pickup || entity is TreasureChest || entity is Miasma
            || entity is Spikeball || entity is Brambles || !entity.Collidable || Harmless(entity))
        {
          continue;
        }

        const float half = CELL / 2f;
        int x0 = Math.Max(0, (int)Math.Ceiling((entity.Left - Origin.X - half) / CELL));
        int x1 = Math.Min(columns - 1, (int)Math.Floor((entity.Right - Origin.X - half) / CELL));
        int y0 = Math.Max(0, (int)Math.Ceiling((entity.Top - Origin.Y - half) / CELL));
        int y1 = Math.Min(rows - 1, (int)Math.Floor((entity.Bottom - Origin.Y - half) / CELL));

        for (int x = x0; x <= x1; x++)
        {
          for (int y = y0; y <= y1; y++)
          {
            if (!deadly[x, y] && entity.CollideCheck(Origin + new Vector2(x * CELL + half, y * CELL + half)))
            {
              deadly[x, y] = true;
            }
          }
        }
      }
    }

    /// <summary>
    /// **"Touche les archers" ne veut pas dire "tue les archers".** L'etiquette
    /// PlayerCollider sert au jeu a prevenir une entite qu'un archer la touche ; la
    /// plupart ne font alors rien de mal : un cadavre rend ses fleches, une lanterne se
    /// balance, un tas de neige eclate, un mannequin se laisse ecraser, un stalactite se
    /// decroche. Kepler les prenait toutes pour mortelles : il contournait les lanternes
    /// de Twilight Spire, les cinq cents tas de neige de Frostfang et les cadavres - donc
    /// les fleches plantees dedans.
    /// </summary>
    private static bool Harmless(Entity entity)
    {
      if (entity is PlayerCorpse corpse)
      {
        // Un cadavre pris dans les ronces pique comme elles.
        return !corpse.BrambleCollidable;
      }

      return entity is Lantern || entity is SnowClump || entity is BGSkeleton || entity is BGBigMushroom
          || entity is Dummy || entity is Icicle || entity is Orb || entity is FeatherTrail
          || entity is WhiteArcherPrison;
    }

    // ------------------------------------------------------------------------------
    //  Les zones mortelles : lave, miasma, nappe des mods, blocs qui ecrasent
    // ------------------------------------------------------------------------------

    private struct Zone
    {
      public float Left;
      public float Top;
      public float Right;
      public float Bottom;

      /// <summary>La marge de securite ajoutee de chaque cote.</summary>
      public float Pad;

      /// <summary>
      /// Vitesse des bords gauche et droit, en pixels par image : le miasma se referme. Sans
      /// elle, une pose a deux pixels du bord passait pour sure, et le miasma l'avait
      /// recouverte une seconde plus tard.
      /// </summary>
      public float LeftV;
      public float RightV;

      /// <summary>Tue au contact des maintenant (nappe), pas seulement plus tard (bloc qui va passer).</summary>
      public bool Flood;
    }

    /// <summary>On ne prolonge pas l'avancee d'une nappe au-dela : sa vitesse change.</summary>
    private const float ZONE_HORIZON = 120f;

    // --- Le miasma de la photo precedente : sa vitesse est l'ecart entre deux photos ---
    private Level miasmaLevel;
    private float miasmaLeft = float.NaN;
    private float miasmaRight = float.NaN;
    private static FieldInfo miasmaLeftBox;
    private static FieldInfo miasmaRightBox;

    private readonly List<Zone> zones = new List<Zone>();

    /// <summary>Les tremplins, en rectangles (gauche, haut, droite, bas).</summary>
    private readonly List<(float L, float T, float R, float B)> pads = new List<(float, float, float, float)>();

    private void CapturePads(Level level)
    {
      pads.Clear();
      coals.Clear();

      foreach (Entity entity in level[GameTags.JumpPad])
      {
        if (entity?.Collider != null)
        {
          pads.Add((entity.Left, entity.Top, entity.Right, entity.Bottom));
        }
      }

      foreach (Entity entity in level[GameTags.HotCoals])
      {
        if (entity?.Collider != null)
        {
          coals.Add((entity.Left, entity.Top, entity.Right, entity.Bottom));
        }
      }
    }

    /// <summary>Les braises, en rectangles.</summary>
    private readonly List<(float L, float T, float R, float B)> coals = new List<(float, float, float, float)>();

    /// <summary>La glace, en rectangles.</summary>
    private readonly List<(float L, float T, float R, float B)> ice = new List<(float, float, float, float)>();

    private bool slipperyFloors;
    private bool noSlipping;

    private void CaptureSlippery(Level level, Player self)
    {
      ice.Clear();

      foreach (Entity entity in level[GameTags.Ice])
      {
        if (entity?.Collider != null)
        {
          ice.Add((entity.Left, entity.Top, entity.Right, entity.Bottom));
        }
      }

      slipperyFloors = false;
      noSlipping = false;

      try
      {
        var variants = level.Session.MatchSettings.Variants;
        int who = self != null ? self.PlayerIndex : 0;

        slipperyFloors = variants.SlipperyFloors[who];
        noSlipping = variants.NoSlipping[who];
      }
      catch (Exception)
      {
      }
    }

    /// <summary>
    /// Ce que le JEU a autour de ce point, entites nommees - contre ce que la photo en dit.
    /// Sert quand une pose rate parce que l'archer s'arrete sur quelque chose que la photo
    /// ignore : le journal donne alors le nom de la chose.
    /// </summary>
    public string Explain(Level level, float x, float y)
    {
      if (level == null)
      {
        return "niveau absent";
      }

      float l = x + ArcherPhysics.BoxLeft - 2f;
      float r = x + ArcherPhysics.BoxRight + 2f;
      float t = y + ArcherPhysics.BoxTop - 2f;
      float b = y + ArcherPhysics.BoxBottom + 4f;

      var names = new List<string>();

      try
      {
        foreach (Layer layer in level.Layers.Values)
        {
          foreach (Entity entity in layer.Entities)
          {
            if (entity?.Collider == null || entity is Player
                || entity.Right < l || entity.Left > r || entity.Bottom < t || entity.Top > b)
            {
              continue;
            }

            names.Add($"{entity.GetType().Name}({entity.Left:0},{entity.Top:0},{entity.Right - entity.Left:0}x{entity.Bottom - entity.Top:0}"
                + $"{(entity.Collidable ? "" : ", passe-partout")})");
          }
        }
      }
      catch (Exception e)
      {
        names.Add("lecture impossible : " + e.Message);
      }

      Box(l, t, r, b, out string mine);

      return $"autour de ({x:0},{y:0}) le jeu a : {(names.Count > 0 ? string.Join(", ", names) : "rien")}"
          + $" | la photo a : {mine}";
    }

    private void Box(float l, float t, float r, float b, out string mine)
    {
      var parts = new List<string>();

      if (BoxSolid(l, t, r, b, 0f))
      {
        parts.Add("du solide");
      }

      if (BoxJumpThru(l, t, r, b, 0f))
      {
        parts.Add("une traversable");
      }

      if (BoxMud(l, t, r, b, 0f))
      {
        parts.Add("de la boue");
      }

      if (SlipperyBelow(l, t, r, b))
      {
        parts.Add("de la glace");
      }

      if (HotCoalsBelow(l, t, r, b))
      {
        parts.Add("des braises");
      }

      if (JumpPadBelow(l, t, r, b))
      {
        parts.Add("un tremplin");
      }

      mine = parts.Count > 0 ? string.Join(", ", parts) : "rien";
    }

    public bool SlipperyBelow(float left, float top, float right, float bottom)
    {
      return slipperyFloors || (!noSlipping && Below(ice, left, top, right, bottom));
    }

    public bool HotCoalsBelow(float left, float top, float right, float bottom)
    {
      return Below(coals, left, top, right, bottom);
    }

    public bool JumpPadBelow(float left, float top, float right, float bottom)
    {
      return Below(pads, left, top, right, bottom);
    }

    private static bool Below(List<(float L, float T, float R, float B)> rects, float left, float top, float right, float bottom)
    {
      foreach (var pad in rects)
      {
        if (left < pad.R && right > pad.L && top + 1f < pad.B && bottom + 1f > pad.T)
        {
          return true;
        }
      }

      return false;
    }

    /// <summary>Marge des nappes : la moitie du corps, plus ce qu'elles avancent pendant qu'on reagit.</summary>
    private const float ZONE_PAD = 12f;

    /// <summary>Marge des blocs : la moitie du corps, et c'est tout - ils ne s'etendent pas.</summary>
    private const float BLOCK_PAD = 4f;

    private const float FAR = 10000f;

    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    private static FieldInfo floodTop;
    private static FieldInfo shiftState;
    private static FieldInfo shiftCounter;
    private static FieldInfo shiftStart;
    private static FieldInfo shiftNode;
    private static FieldInfo shiftMoveTo;
    private static FieldInfo sensorArmed;
    private static FieldInfo sensorDetector;
    private static FieldInfo sensorMoveTo;

    private void CaptureZones(Level level)
    {
      zones.Clear();
      bool sawMiasma = false;

      foreach (Entity entity in level.Layers[0].Entities)
      {
        if (entity is Lava lava)
        {
          AddZone(lava.Left, lava.Top, lava.Right, lava.Bottom, ZONE_PAD, flood: true);
          continue;
        }

        if (entity is Miasma miasma)
        {
          MiasmaZones(level, miasma);
          sawMiasma = true;
          continue;
        }

        if (entity is ShiftBlock shift)
        {
          ShiftZone(shift);
          continue;
        }

        if (entity is SensorBlock sensor)
        {
          SensorZone(sensor);
          continue;
        }

        if (entity.GetType().Name == "LavaFlood" && FloodTop(entity, out float top))
        {
          AddZone(-FAR, top, FAR, FAR, ZONE_PAD, flood: true);
        }
      }

      if (!sawMiasma)
      {
        miasmaLeft = miasmaRight = float.NaN;
      }
    }

    /// <summary>
    /// Le miasma : deux bandes qui se referment depuis les bords. On lit ses deux boites
    /// telles que le jeu les pose - WiderSet deplace le bord droit, et 320 ecrit en dur
    /// tombait a cote - et l'on deduit leur vitesse de la photo precedente.
    /// </summary>
    private void MiasmaZones(Level level, Miasma miasma)
    {
      float left;
      float right;

      miasmaLeftBox ??= typeof(Miasma).GetField("leftHitbox", Private);
      miasmaRightBox ??= typeof(Miasma).GetField("rightHitbox", Private);

      if (miasmaLeftBox?.GetValue(miasma) is Hitbox lb && miasmaRightBox?.GetValue(miasma) is Hitbox rb)
      {
        left = lb.Width > 0f ? lb.AbsoluteRight : float.NegativeInfinity;
        right = rb.Width > 0f ? rb.AbsoluteLeft : float.PositiveInfinity;
      }
      else
      {
        float l = (miasma.Percent + miasma.SideWeight) * (Width / 2f) - 5f;
        float r = (miasma.Percent - miasma.SideWeight) * (Width / 2f) - 5f;
        left = l > 0f ? Origin.X + l : float.NegativeInfinity;
        right = r > 0f ? Origin.X + Width - r : float.PositiveInfinity;
      }

      if (!ReferenceEquals(level, miasmaLevel))
      {
        miasmaLevel = level;
        miasmaLeft = miasmaRight = float.NaN;
      }

      // Seule l'avancee compte : un miasma qui recule ne menace rien de neuf.
      float dt = Math.Max(0.1f, KeplerStep.Mult);
      float leftV = float.IsFinite(left) && float.IsFinite(miasmaLeft)
          ? Math.Clamp((left - miasmaLeft) / dt, 0f, 3f) : 0f;
      float rightV = float.IsFinite(right) && float.IsFinite(miasmaRight)
          ? Math.Clamp((miasmaRight - right) / dt, 0f, 3f) : 0f;

      miasmaLeft = left;
      miasmaRight = right;

      if (float.IsFinite(left))
      {
        AddZone(-FAR, -FAR, left, FAR, ZONE_PAD, flood: true, rightV: leftV);
      }

      if (float.IsFinite(right))
      {
        AddZone(right, -FAR, FAR, FAR, ZONE_PAD, flood: true, leftV: -rightV);
      }
    }

    // ------------------------------------------------------------------------------
    //  Boules a pointes et ronces
    // ------------------------------------------------------------------------------

    /// <summary>
    /// Une boule a pointes : elle tourne autour de son pivot, un tour en cent quatre-vingts
    /// images, plus vite en haut de sa course qu'en bas (<c>Spikeball.RotateAngle</c>). On
    /// garde de quoi dire ou elle SERA : l'archer la croise en y arrivant, pas la ou elle
    /// etait quand il est parti.
    /// </summary>
    private struct Ball
    {
      public float PivotX;
      public float PivotY;
      public float Radius;
      public float Percent;
      public float Rate;
      public int Dir;

      /// <summary>Ou le jeu la place a l'instant de la photo : pour verifier notre formule.</summary>
      public float SeenX;
      public float SeenY;
    }

    private readonly List<Ball> balls = new List<Ball>();

    /// <summary>Des boules a pointes tournent dans ce niveau.</summary>
    public int Balls => balls.Count;

    /// <summary>La boule fait 14 x 14 ; autour du point de l'archer (boite 8 x 14 decentree), plus une marge.</summary>
    private const float BallHalfWidth = 7f + 4f + 2f;
    private const float BallAbove = 7f + 8f + 2f;
    private const float BallBelow = 7f + 6f + 2f;

    /// <summary>Les ronces, au pixel pres : une grille de deux pixels, remplie autour de chacune.</summary>
    private const int THORN = 2;
    private bool[] thorns;
    private int thornColumns;
    private int thornRows;
    private bool anyThorns;

    private static FieldInfo ballPivot;
    private static FieldInfo ballRadius;
    private static FieldInfo ballPercent;
    private static FieldInfo ballRate;
    private static FieldInfo ballDir;

    private void CaptureHazards(Level level, Player self)
    {
      balls.Clear();

      int wantColumns = (int)Math.Ceiling(Width / THORN);
      int wantRows = (int)Math.Ceiling(Height / THORN);

      if (thorns == null || thornColumns != wantColumns || thornRows != wantRows)
      {
        thornColumns = wantColumns;
        thornRows = wantRows;
        thorns = new bool[thornColumns * thornRows];
      }
      else if (anyThorns)
      {
        Array.Clear(thorns, 0, thorns.Length);
      }

      anyThorns = false;

      foreach (Entity entity in level[GameTags.PlayerCollider])
      {
        if (entity is Spikeball ball)
        {
          CaptureBall(ball);
        }
        else if (entity is Brambles brambles && entity.Collidable && entity.Collider != null && Stings(level, brambles, self))
        {
          // Tout point ou l'archer, pose la, toucherait la ronce.
          Thorn(entity.Left - ArcherPhysics.BoxRight - 1f, entity.Top - ArcherPhysics.BoxBottom - 1f,
              entity.Right - ArcherPhysics.BoxLeft + 1f, entity.Bottom - ArcherPhysics.BoxTop + 1f);
        }
      }
    }

    /// <summary>Les ronces d'un archer ne le piquent pas quand le tir ami est coupe.</summary>
    private static bool Stings(Level level, Brambles brambles, Player self)
    {
      try
      {
        return self == null || level.Session.CanHurtPlayer(brambles.OwnerIndex, self.PlayerIndex);
      }
      catch (Exception)
      {
        return true;
      }
    }

    private void Thorn(float left, float top, float right, float bottom)
    {
      if (thornColumns <= 0 || thornRows <= 0)
      {
        return;
      }

      int x0 = (int)Math.Floor((left - Origin.X) / THORN);
      int x1 = (int)Math.Floor((right - Origin.X) / THORN);
      int y0 = (int)Math.Floor((top - Origin.Y) / THORN);
      int y1 = (int)Math.Floor((bottom - Origin.Y) / THORN);

      for (int y = y0; y <= y1; y++)
      {
        int row = Wraps ? ((y % thornRows) + thornRows) % thornRows : y;

        if (row < 0 || row >= thornRows)
        {
          continue;
        }

        for (int x = x0; x <= x1; x++)
        {
          int column = Wraps ? ((x % thornColumns) + thornColumns) % thornColumns : x;

          if (column >= 0 && column < thornColumns)
          {
            thorns[row * thornColumns + column] = true;
            anyThorns = true;
          }
        }
      }
    }

    private bool InThorns(float x, float y)
    {
      if (!anyThorns)
      {
        return false;
      }

      int column = (int)Math.Floor(WrapX(x - Origin.X) / THORN);
      int row = (int)Math.Floor(WrapY(y - Origin.Y) / THORN);

      return column >= 0 && row >= 0 && column < thornColumns && row < thornRows
          && thorns[row * thornColumns + column];
    }

    private void CaptureBall(Spikeball ball)
    {
      try
      {
        Type type = typeof(Spikeball);
        ballPivot ??= type.GetField("pivot", Private);
        ballRadius ??= type.GetField("radius", Private);
        ballPercent ??= type.GetField("rotatePercent", Private);
        ballRate ??= type.GetField("spinRate", Private);
        ballDir ??= type.GetField("spinDir", Private);

        if (!(ballPivot?.GetValue(ball) is Vector2 pivot) || !(ballRadius?.GetValue(ball) is float radius))
        {
          return;
        }

        balls.Add(new Ball
        {
          PivotX = pivot.X,
          PivotY = pivot.Y,
          Radius = radius,
          Percent = ballPercent?.GetValue(ball) is float percent ? percent : 0f,
          Rate = ballRate?.GetValue(ball) is float rate ? rate : 1f,
          Dir = ballDir?.GetValue(ball) is int dir ? dir : 1,
          SeenX = ball.X,
          SeenY = ball.Y,
        });
      }
      catch (Exception)
      {
      }
    }

    /// <summary>Ou sera la boule, <paramref name="time"/> images apres la photo.</summary>
    private static void BallAt(Ball ball, float time, out float x, out float y)
    {
      float percent = ball.Percent + 0.005555555f * ball.Rate * time;
      percent -= (float)Math.Floor(percent);

      // Ease.CubeInOut, melange a 60 % avec le lineaire.
      float eased = percent <= 0.5f
          ? 4f * percent * percent * percent
          : 1f - 4f * (1f - percent) * (1f - percent) * (1f - percent);
      float turn = (eased + (percent - eased) * 0.6f) * MathHelper.TwoPi;
      float angle = ball.Dir > 0 ? turn - MathHelper.PiOver2 : -MathHelper.PiOver2 - turn;

      x = ball.PivotX + (float)Math.Cos(angle) * ball.Radius;
      y = ball.PivotY + (float)Math.Sin(angle) * ball.Radius;
    }

    /// <summary>Un archer place la, a cet instant, touche-t-il une boule a pointes ?</summary>
    public bool Struck(float x, float y, float time)
    {
      for (int i = 0; i < balls.Count; i++)
      {
        BallAt(balls[i], time, out float bx, out float by);

        float dx = DiffX(bx, x);
        float dy = DiffY(by, y);

        if (Math.Abs(dx) <= BallHalfWidth && dy >= -BallAbove && dy <= BallBelow)
        {
          return true;
        }
      }

      return false;
    }

    /// <summary>L'ecart entre la position que notre formule donne a la boule et celle du jeu, a la photo.</summary>
    public float BallFormulaGap()
    {
      float worst = 0f;

      foreach (Ball ball in balls)
      {
        BallAt(ball, 0f, out float x, out float y);

        float dx = DiffX(ball.SeenX, x);
        float dy = DiffY(ball.SeenY, y);
        worst = Math.Max(worst, (float)Math.Sqrt(dx * dx + dy * dy));
      }

      return worst;
    }

    /// <summary>La boule numero <paramref name="index"/>, <paramref name="time"/> images apres la photo.</summary>
    public bool BallPosition(int index, float time, out float x, out float y)
    {
      x = y = 0f;

      if (index < 0 || index >= balls.Count)
      {
        return false;
      }

      BallAt(balls[index], time, out x, out y);
      return true;
    }

    /// <summary>La boule la plus proche de ce point a cet instant, pour le journal.</summary>
    public bool NearestBall(float x, float y, float time, out float bx, out float by)
    {
      bx = by = 0f;
      float best = float.PositiveInfinity;

      for (int i = 0; i < balls.Count; i++)
      {
        BallAt(balls[i], time, out float ax, out float ay);

        float dx = DiffX(ax, x);
        float dy = DiffY(ay, y);
        float distance = dx * dx + dy * dy;

        if (distance < best)
        {
          best = distance;
          bx = ax;
          by = ay;
        }
      }

      return balls.Count > 0;
    }

    /// <summary>
    /// Le ShiftBlock : il attend 170 images, tremble 30, puis file vers son autre
    /// position en accelerant. Tout le trajet est mortel des qu'il va partir - on est
    /// pousse contre un mur et ecrase avant d'avoir pu reagir.
    /// </summary>
    private void ShiftZone(ShiftBlock block)
    {
      try
      {
        Type type = typeof(ShiftBlock);
        shiftState ??= type.GetField("state", Private);
        shiftCounter ??= type.GetField("counter", Private);
        shiftStart ??= type.GetField("startPosition", Private);
        shiftNode ??= type.GetField("node", Private);
        shiftMoveTo ??= type.GetField("moveTo", Private);

        string state = shiftState?.GetValue(block)?.ToString();
        float counter = shiftCounter?.GetValue(block) is Counter c ? c.Value : float.MaxValue;

        bool soon = state == "Shaking" || state == "Moving"
            || (state == "Waiting" && counter < SHIFT_WARNING);

        if (!soon)
        {
          return;
        }

        Vector2 start = shiftStart?.GetValue(block) is Vector2 s ? s : block.Position;
        Vector2 node = shiftNode?.GetValue(block) is Vector2 n ? n : block.Position;
        Vector2 target = state == "Moving" && shiftMoveTo?.GetValue(block) is Vector2 m
            ? m
            : (block.Position == start ? node : start);

        float width = block.Right - block.Left;
        float height = block.Bottom - block.Top;
        Vector2 offset = new Vector2(block.Left, block.Top) - block.Position;

        float left = Math.Min(block.Left, target.X + offset.X);
        float top = Math.Min(block.Top, target.Y + offset.Y);
        float right = Math.Max(block.Right, target.X + offset.X + width);
        float bottom = Math.Max(block.Bottom, target.Y + offset.Y + height);

        AddZone(left, top, right, bottom, BLOCK_PAD);
      }
      catch (Exception)
      {
      }
    }

    /// <summary>
    /// Le SensorBlock : arme, il tombe sur le premier archer qui bouge dans la zone sous
    /// lui, de toute la hauteur de sa chute. Cette zone est mortelle tant qu'il est arme,
    /// ou qu'il n'est pas arrive en bas.
    /// </summary>
    private void SensorZone(SensorBlock block)
    {
      try
      {
        Type type = typeof(SensorBlock);
        sensorArmed ??= type.GetField("canDetectMovement", Private);
        sensorDetector ??= type.GetField("detector", Private);
        sensorMoveTo ??= type.GetField("moveTo", Private);

        bool armed = sensorArmed?.GetValue(block) is bool a && a;
        bool falling = sensorMoveTo?.GetValue(block) is Vector2 to && block.Y < to.Y - 0.5f;

        if ((armed || falling) && sensorDetector?.GetValue(block) is Rectangle zone && zone.Height > 0)
        {
          AddZone(zone.Left, zone.Top, zone.Right, zone.Bottom, BLOCK_PAD);
        }
      }
      catch (Exception)
      {
      }
    }

    private void AddZone(float left, float top, float right, float bottom, float pad,
        bool flood = false, float leftV = 0f, float rightV = 0f)
    {
      zones.Add(new Zone
      {
        Left = left,
        Top = top,
        Right = right,
        Bottom = bottom,
        Pad = pad,
        Flood = flood,
        LeftV = leftV,
        RightV = rightV,
      });
    }

    private static bool FloodTop(Entity flood, out float top)
    {
      top = 0f;

      try
      {
        if (floodTop == null || floodTop.DeclaringType != flood.GetType())
        {
          floodTop = flood.GetType().GetField("top", Private);
        }

        if (floodTop?.GetValue(flood) is float value)
        {
          top = value;
          return true;
        }
      }
      catch (Exception)
      {
      }

      return false;
    }

    private bool InZone(float x, float y, float time = 0f, bool floodsOnly = false, bool padded = true)
    {
      float t = Math.Clamp(time, 0f, ZONE_HORIZON);

      for (int i = 0; i < zones.Count; i++)
      {
        Zone zone = zones[i];

        if (floodsOnly && !zone.Flood)
        {
          continue;
        }

        float pad = padded ? zone.Pad : 0f;

        if (x >= zone.Left + zone.LeftV * t - pad && x <= zone.Right + zone.RightV * t + pad
            && y >= zone.Top - pad && y <= zone.Bottom + pad)
        {
          return true;
        }
      }

      return false;
    }

    /// <summary>Le miasma des bords est la, sur la derniere photo.</summary>
    public bool MiasmaPresent => float.IsFinite(miasmaLeft) || float.IsFinite(miasmaRight);

    public bool InsideFlood(float x, float y, float time)
    {
      return InZone(x, y, time, floodsOnly: true, padded: false);
    }

    /// <summary>
    /// Une nappe - marge comprise - aura-t-elle recouvert ce point dans <paramref name="time"/>
    /// images ? La question d'un archer qui attend sur place, ou qui choisit ou aller.
    /// </summary>
    public bool Overrun(float x, float y, float time)
    {
      return InZone(x, y, time, floodsOnly: true);
    }

    /// <summary>Une nappe qui AVANCE passe-t-elle a moins de <paramref name="reach"/> pixels de ce point ?</summary>
    public bool FloodNear(float x, float y, float reach)
    {
      for (int i = 0; i < zones.Count; i++)
      {
        Zone zone = zones[i];

        if (!zone.Flood || (zone.LeftV == 0f && zone.RightV == 0f))
        {
          continue;
        }

        float pad = zone.Pad + reach;

        if (x >= zone.Left - pad && x <= zone.Right + pad && y >= zone.Top - pad && y <= zone.Bottom + pad)
        {
          return true;
        }
      }

      return false;
    }

    // ------------------------------------------------------------------------------
    //  Les questions de la simulation
    // ------------------------------------------------------------------------------

    /// <summary>
    /// Une copie FIGEE du decor, pour construire le graphe hors de l'image : la photo
    /// vivante est reecrite a chaque image, et le graphe se construit pendant plusieurs.
    ///
    /// Les plateformes y sont arretees la ou elles sont. Le graphe decrit le niveau, pas
    /// un instant : une plateforme mobile n'y est qu'une plateforme, et c'est la
    /// verification de chaque figure depuis l'etat reel qui rattrape ou elle est vraiment.
    /// </summary>
    public WorldSnapshot Freeze()
    {
      var copy = new WorldSnapshot
      {
        solid = (bool[,])solid?.Clone(),
        deadly = (bool[,])deadly?.Clone(),
        columns = columns,
        rows = rows,
        Width = Width,
        Height = Height,
        Origin = Origin,
        Wraps = Wraps,
      };

      foreach (Slab slab in slabs)
      {
        Slab still = slab;
        still.VX = 0f;
        still.VY = 0f;
        copy.slabs.Add(still);
      }

      copy.zones.AddRange(zones);

      // Les ronces restent ; les boules a pointes, non : le graphe se construit une fois,
      // et chaque figure y part de l'instant zero - la boule n'y serait jamais au bon
      // endroit. C'est en jouant, sur la photo vivante, qu'on la croise ou qu'on l'attend.
      copy.thorns = (bool[])thorns?.Clone();
      copy.thornColumns = thornColumns;
      copy.thornRows = thornRows;
      copy.anyThorns = anyThorns;
      copy.pads.AddRange(pads);
      copy.coals.AddRange(coals);
      copy.ice.AddRange(ice);
      copy.slipperyFloors = slipperyFloors;
      copy.noSlipping = noSlipping;
      copy.moving = false;
      copy.proximityBlocks = proximityBlocks;
      copy.BuildIndex();
      copy.BuildTables();
      return copy;
    }

    // --- Copie figee : tables cumulees au pixel (solide, traversable, boue) ---
    private int tableWidth;
    private int tableHeight;
    private int[] solidTable;
    private int[] jumpThruTable;
    private int[] mudTable;

    /// <summary>
    /// **Une question de boite en quatre additions.** Le decor ne bouge plus : chaque pixel
    /// est solide ou non, une fois pour toutes, et une table cumulee dit combien il y en a
    /// dans n'importe quel rectangle. La simulation pose une vingtaine de questions par
    /// image ; sur le graphe, cela fait des dizaines de millions.
    /// </summary>
    private void BuildTables()
    {
      tableWidth = (int)Width;
      tableHeight = (int)Height;

      if (tableWidth <= 0 || tableHeight <= 0 || tableWidth * tableHeight > 4_000_000)
      {
        solidTable = jumpThruTable = mudTable = null;
        return;
      }

      var solidPixels = new bool[tableWidth * tableHeight];
      var jumpThruPixels = new bool[tableWidth * tableHeight];
      var mudPixels = new bool[tableWidth * tableHeight];

      for (int py = 0; py < tableHeight; py++)
      {
        for (int px = 0; px < tableWidth; px++)
        {
          solidPixels[py * tableWidth + px] = GridSolid(Origin.X + px + 0.5f, Origin.Y + py + 0.5f);
        }
      }

      foreach (Slab slab in slabs)
      {
        // Un bloc de proximite depend de l'archer : il ne peut pas etre grave dans la table.
        if (slab.Proximity)
        {
          continue;
        }

        bool[] target = slab.Kind == SlabKind.Solid ? solidPixels
            : slab.Kind == SlabKind.JumpThru ? jumpThruPixels : mudPixels;

        int x0 = (int)Math.Floor(slab.Left - Origin.X);
        int x1 = (int)Math.Ceiling(slab.Left + slab.Width - Origin.X);
        int y0 = (int)Math.Floor(slab.Top - Origin.Y);
        int y1 = (int)Math.Ceiling(slab.Top + slab.Height - Origin.Y);

        for (int y = y0; y < y1 && y - y0 < tableHeight; y++)
        {
          int wy = TableWrap(y, tableHeight);

          for (int x = x0; wy >= 0 && x < x1 && x - x0 < tableWidth; x++)
          {
            int wx = TableWrap(x, tableWidth);

            if (wx >= 0)
            {
              target[wy * tableWidth + wx] = true;
            }
          }
        }
      }

      solidTable = Cumulate(solidPixels);
      jumpThruTable = Cumulate(jumpThruPixels);
      mudTable = Cumulate(mudPixels);
    }

    private int[] Cumulate(bool[] pixels)
    {
      int w = tableWidth + 1;
      var table = new int[w * (tableHeight + 1)];

      for (int y = 0; y < tableHeight; y++)
      {
        int row = 0;

        for (int x = 0; x < tableWidth; x++)
        {
          row += pixels[y * tableWidth + x] ? 1 : 0;
          table[(y + 1) * w + x + 1] = table[y * w + x + 1] + row;
        }
      }

      return table;
    }

    private int TableWrap(int value, int count)
    {
      if (Wraps)
      {
        return ((value % count) + count) % count;
      }

      return value >= 0 && value < count ? value : -1;
    }

    /// <summary>
    /// La table dit-elle quelque chose dans [left, right) x [top, bottom) ? Rend faux dans
    /// <paramref name="known"/> quand la boite deborde d'un niveau sans bouclage : on
    /// retombe alors sur les plateformes une par une.
    /// </summary>
    private bool TableAny(int[] table, float left, float top, float right, float bottom, out bool known)
    {
      known = false;

      if (table == null)
      {
        return false;
      }

      int x0 = (int)Math.Floor(left - Origin.X);
      int x1 = (int)Math.Ceiling(right - Origin.X);
      int y0 = (int)Math.Floor(top - Origin.Y);
      int y1 = (int)Math.Ceiling(bottom - Origin.Y);

      if (x1 <= x0 || y1 <= y0)
      {
        known = true;
        return false;
      }

      if (!Wraps && (x0 < 0 || y0 < 0 || x1 > tableWidth || y1 > tableHeight))
      {
        return false;
      }

      known = true;

      // Bouclage : au plus deux morceaux par axe.
      if (x1 - x0 >= tableWidth)
      {
        x0 = 0;
        x1 = tableWidth;
      }

      if (y1 - y0 >= tableHeight)
      {
        y0 = 0;
        y1 = tableHeight;
      }

      int ax = TableWrap(x0, tableWidth);
      int ay = TableWrap(y0, tableHeight);
      int bx = ax + (x1 - x0);
      int by = ay + (y1 - y0);

      return Span(table, ax, Math.Min(bx, tableWidth), ay, by)
          || (bx > tableWidth && Span(table, 0, bx - tableWidth, ay, by));
    }

    private bool Span(int[] table, int x0, int x1, int y0, int y1)
    {
      int w = tableWidth + 1;

      if (y1 > tableHeight)
      {
        return Sum(table, w, x0, x1, y0, tableHeight) > 0 || Sum(table, w, x0, x1, 0, y1 - tableHeight) > 0;
      }

      return Sum(table, w, x0, x1, y0, y1) > 0;
    }

    private static int Sum(int[] table, int w, int x0, int x1, int y0, int y1)
    {
      return table[y1 * w + x1] - table[y0 * w + x1] - table[y1 * w + x0] + table[y0 * w + x0];
    }

    private void BuildIndex()
    {
      strays.Clear();
      indexed = false;

      if (columns <= 0 || rows <= 0)
      {
        return;
      }

      if (cellSlabs == null || cellSlabs.Length != columns * rows)
      {
        cellSlabs = new List<int>[columns * rows];
      }
      else
      {
        foreach (List<int> list in cellSlabs)
        {
          list?.Clear();
        }
      }

      indexed = true;

      for (int i = 0; i < slabs.Count; i++)
      {
        Slab slab = slabs[i];
        bool inside = slab.Left >= Origin.X && slab.Top >= Origin.Y
            && slab.Left + slab.Width <= Origin.X + Width && slab.Top + slab.Height <= Origin.Y + Height;

        if (!Wraps && !inside)
        {
          strays.Add(i);
          continue;
        }

        // Les cases que couvre la plateforme, bouclage compris.
        int cx0 = (int)Math.Floor((slab.Left - Origin.X) / CELL);
        int cx1 = (int)Math.Floor((slab.Left + slab.Width - 0.001f - Origin.X) / CELL);
        int cy0 = (int)Math.Floor((slab.Top - Origin.Y) / CELL);
        int cy1 = (int)Math.Floor((slab.Top + slab.Height - 0.001f - Origin.Y) / CELL);

        for (int cx = cx0; cx <= cx1 && cx - cx0 < columns; cx++)
        {
          int wx = Wrap(cx, columns);

          for (int cy = cy0; wx >= 0 && cy <= cy1 && cy - cy0 < rows; cy++)
          {
            int wy = Wrap(cy, rows);

            if (wy >= 0)
            {
              (cellSlabs[wx * rows + wy] ??= new List<int>()).Add(i);
            }
          }
        }
      }
    }

    private int Wrap(int cell, int count)
    {
      if (Wraps)
      {
        return ((cell % count) + count) % count;
      }

      return cell >= 0 && cell < count ? cell : -1;
    }

    public bool IsSolid(float x, float y)
    {
      return PointSolid(x, y, 0f);
    }

    public bool PointSolid(float x, float y, float time)
    {
      if (solidTable != null)
      {
        bool any = TableAny(solidTable, x, y, x + 0.01f, y + 0.01f, out bool known);

        if (known && (any || !proximityBlocks))
        {
          return any;
        }
      }

      if (GridSolid(x, y))
      {
        return true;
      }

      return Query(SlabKind.Solid, time, x, y, x + 0.01f, y + 0.01f, 0f, 0f, false);
    }

    public bool BoxSolid(float left, float top, float right, float bottom, float time)
    {
      if (solidTable != null)
      {
        bool any = TableAny(solidTable, left, top, right, bottom, out bool known);

        if (known && (any || !proximityBlocks))
        {
          return any;
        }
      }

      for (float x = left; ; x += CELL)
      {
        float px = Math.Min(x, right - 0.5f);

        for (float y = top; ; y += CELL)
        {
          float py = Math.Min(y, bottom - 0.5f);

          if (GridSolid(px, py))
          {
            return true;
          }

          if (py >= bottom - 0.5f)
          {
            break;
          }
        }

        if (px >= right - 0.5f)
        {
          break;
        }
      }

      return Any(SlabKind.Solid, time, left, top, right, bottom);
    }

    public bool BoxJumpThru(float left, float top, float right, float bottom, float time)
    {
      return Any(SlabKind.JumpThru, time, left, top, right, bottom);
    }

    public bool BoxMud(float left, float top, float right, float bottom, float time)
    {
      return Any(SlabKind.Mud, time, left, top, right, bottom);
    }

    public bool JumpThruBelow(float left, float top, float right, float bottom, float time)
    {
      return Query(SlabKind.JumpThru, time, left, top, right, bottom, 0f, 1f, true);
    }

    public bool JumpThruOutside(float left, float top, float right, float bottom, float dx, float dy, float time)
    {
      return Query(SlabKind.JumpThru, time, left, top, right, bottom, dx, dy, true);
    }

    public bool Carry(float left, float top, float right, float bottom, float time, float dt,
        out int dx, out int dy)
    {
      dx = 0;
      dy = 0;

      if (!moving)
      {
        return false;
      }

      for (int i = 0; i < slabs.Count; i++)
      {
        Slab slab = slabs[i];

        if (slab.Kind == SlabKind.Mud || (slab.VX == 0f && slab.VY == 0f))
        {
          continue;
        }

        bool riding = slab.Kind == SlabKind.JumpThru
            ? Hits(slab, time, left, top + 1f, right, bottom + 1f) && !Hits(slab, time, left, top, right, bottom)
            : Hits(slab, time, left, top + 1f, right, bottom + 1f);

        if (!riding)
        {
          continue;
        }

        dx = Moved(slab.Left, slab.VX, time, dt);
        dy = Moved(slab.Top, slab.VY, time, dt);
        return dx != 0 || dy != 0;
      }

      return false;
    }

    public bool Pushed(float left, float top, float right, float bottom, float time,
        out int dx, out int dy)
    {
      dx = 0;
      dy = 0;

      if (!moving)
      {
        return false;
      }

      for (int i = 0; i < slabs.Count; i++)
      {
        Slab slab = slabs[i];

        if (slab.Kind != SlabKind.Solid || (slab.VX == 0f && slab.VY == 0f)
            || !Hits(slab, time, left, top, right, bottom))
        {
          continue;
        }

        float sl = At(slab.Left, slab.VX, time);
        float st = At(slab.Top, slab.VY, time);

        // Dans le sens ou il avance le plus : c'est de ce cote qu'il a pris la boite.
        if (Math.Abs(slab.VX) >= Math.Abs(slab.VY))
        {
          dx = slab.VX > 0f
              ? (int)Math.Ceiling(sl + slab.Width - left)
              : (int)Math.Floor(sl - right);
        }
        else
        {
          dy = slab.VY > 0f
              ? (int)Math.Ceiling(st + slab.Height - top)
              : (int)Math.Floor(st - bottom);
        }

        return dx != 0 || dy != 0;
      }

      return false;
    }

    private bool Any(SlabKind kind, float time, float left, float top, float right, float bottom)
    {
      return Query(kind, time, left, top, right, bottom, 0f, 0f, false);
    }

    /// <summary>
    /// Une plateforme de ce genre touchee par la boite decalee de (dx, dy) - et, avec
    /// <paramref name="outside"/>, PAS par la boite en place. Sur la copie figee, seules
    /// les plateformes des cases couvertes sont regardees.
    /// </summary>
    private bool Query(SlabKind kind, float time, float left, float top, float right, float bottom,
        float dx, float dy, bool outside)
    {
      int[] table = kind == SlabKind.Solid ? solidTable : kind == SlabKind.JumpThru ? jumpThruTable : mudTable;

      if (table != null && !(proximityBlocks && kind == SlabKind.Solid))
      {
        bool any = TableAny(table, left + dx, top + dy, right + dx, bottom + dy, out bool known);

        // Rien dans la boite decalee : ni dedans, ni "dehors puis dedans".
        if (known && (!any || !outside))
        {
          // La table des solides compte aussi les tuiles : seules les plateformes nous interessent ici.
          if (kind != SlabKind.Solid || !any)
          {
            return any;
          }
        }
      }

      if (!indexed)
      {
        for (int i = 0; i < slabs.Count; i++)
        {
          if (Matches(i, kind, time, left, top, right, bottom, dx, dy, outside))
          {
            return true;
          }
        }

        return false;
      }

      for (int k = 0; k < strays.Count; k++)
      {
        if (Matches(strays[k], kind, time, left, top, right, bottom, dx, dy, outside))
        {
          return true;
        }
      }

      float l = left + dx;
      float r = right + dx;
      float t = top + dy;
      float b = bottom + dy;

      int cx0 = (int)Math.Floor((l - Origin.X) / CELL);
      int cx1 = (int)Math.Floor((r - 0.001f - Origin.X) / CELL);
      int cy0 = (int)Math.Floor((t - Origin.Y) / CELL);
      int cy1 = (int)Math.Floor((b - 0.001f - Origin.Y) / CELL);

      for (int cx = cx0; cx <= cx1 && cx - cx0 < columns; cx++)
      {
        int wx = Wrap(cx, columns);

        if (wx < 0)
        {
          continue;
        }

        for (int cy = cy0; cy <= cy1 && cy - cy0 < rows; cy++)
        {
          int wy = Wrap(cy, rows);
          List<int> list = wy >= 0 ? cellSlabs[wx * rows + wy] : null;

          if (list == null)
          {
            continue;
          }

          for (int k = 0; k < list.Count; k++)
          {
            if (Matches(list[k], kind, time, left, top, right, bottom, dx, dy, outside))
            {
              return true;
            }
          }
        }
      }

      return false;
    }

    /// <summary>
    /// Le decor autour d'une zone, une case par caractere, pour le journal : # tuile,
    /// S solide mobile ou bloc, = traversable, ~ boue, x mortel, . vide. Les reperes
    /// (depart, pose prevue, pose reelle) remplacent la case ou ils tombent.
    /// </summary>
    public string Map(float left, float top, float right, float bottom, params (float X, float Y, char C)[] marks)
    {
      const int MAX_COLUMNS = 34;
      const int MAX_ROWS = 18;

      float x0 = (float)Math.Floor((left - Origin.X) / CELL) * CELL + Origin.X;
      float y0 = (float)Math.Floor((top - Origin.Y) / CELL) * CELL + Origin.Y;
      int w = Math.Min(MAX_COLUMNS, (int)Math.Ceiling((right - x0) / CELL) + 1);
      int h = Math.Min(MAX_ROWS, (int)Math.Ceiling((bottom - y0) / CELL) + 1);

      var text = new System.Text.StringBuilder();
      text.Append($"  decor depuis ({x0:0},{y0:0}), cases de {CELL} px :");

      for (int j = 0; j < h; j++)
      {
        text.Append("\n  ");

        for (int i = 0; i < w; i++)
        {
          float cl = x0 + i * CELL;
          float ct = y0 + j * CELL;
          char c = '.';

          if (GridSolid(cl + CELL / 2f, ct + CELL / 2f))
          {
            c = '#';
          }
          else if (Any(SlabKind.Solid, 0f, cl, ct, cl + CELL, ct + CELL))
          {
            c = 'S';
          }
          else if (Any(SlabKind.JumpThru, 0f, cl, ct, cl + CELL, ct + CELL))
          {
            c = '=';
          }
          else if (Any(SlabKind.Mud, 0f, cl, ct, cl + CELL, ct + CELL))
          {
            c = '~';
          }
          else if (IsDeadly(cl + CELL / 2f, ct + CELL / 2f))
          {
            c = 'x';
          }

          foreach (var mark in marks)
          {
            if (Math.Floor(DiffX(cl, mark.X) / CELL) == 0 && Math.Floor(DiffY(ct, mark.Y) / CELL) == 0)
            {
              c = mark.C;
            }
          }

          text.Append(c);
        }
      }

      return text.ToString();
    }

    private bool Matches(int i, SlabKind kind, float time, float left, float top, float right, float bottom,
        float dx, float dy, bool outside)
    {
      Slab slab = slabs[i];

      return slab.Kind == kind
          && Present(slab, left + dx, top + dy, right + dx, bottom + dy)
          && Hits(slab, time, left + dx, top + dy, right + dx, bottom + dy)
          && (!outside || !Hits(slab, time, left, top, right, bottom));
    }

    /// <summary>
    /// Le bloc est-il la pour QUI POSE LA QUESTION ? Un bloc de proximite s'efface quand un
    /// joueur passe a moins de quarante-deux pixels et ne revient qu'au-dela de cinquante-deux
    /// (<c>ProximityBlock</c>). La boite interrogee EST l'archer : sa distance decide.
    /// </summary>
    private bool Present(Slab slab, float left, float top, float right, float bottom)
    {
      if (!slab.Proximity)
      {
        return true;
      }

      float dx = DiffX((left + right) / 2f, slab.Left + slab.Width / 2f);
      float dy = DiffY((top + bottom) / 2f, slab.Top + slab.Height / 2f);
      float distance = dx * dx + dy * dy;

      return slab.On ? distance > PROXIMITY_OUT : distance > PROXIMITY_IN;
    }

    /// <summary>Quarante-deux pixels au carre : le bloc present s'efface.</summary>
    private const float PROXIMITY_OUT = 1764f;

    /// <summary>Cinquante-deux pixels au carre : le bloc efface revient.</summary>
    private const float PROXIMITY_IN = 2704f;

    /// <summary>La position d'un bord, en pixels entiers comme le jeu, a l'instant donne.</summary>
    private static float At(float start, float speed, float time)
    {
      return speed == 0f ? start : (float)Math.Round(start + speed * time);
    }

    private static int Moved(float start, float speed, float time, float dt)
    {
      return (int)(At(start, speed, time + dt) - At(start, speed, time));
    }

    /// <summary>La plateforme, a l'instant donne, touche-t-elle la boite ? Bouclage compris.</summary>
    private bool Hits(Slab slab, float time, float left, float top, float right, float bottom)
    {
      float sl = At(slab.Left, slab.VX, time);
      float st = At(slab.Top, slab.VY, time);
      float sr = sl + slab.Width;
      float sb = st + slab.Height;

      if (left < sr && right > sl && top < sb && bottom > st)
      {
        return true;
      }

      if (!Wraps || Width <= 0f || Height <= 0f)
      {
        return false;
      }

      bool edgeX = left < 0f || right > Width || sl < 0f || sr > Width;
      bool edgeY = top < 0f || bottom > Height || st < 0f || sb > Height;

      if (!edgeX && !edgeY)
      {
        return false;
      }

      for (int ix = edgeX ? -1 : 0; ix <= (edgeX ? 1 : 0); ix++)
      {
        for (int iy = edgeY ? -1 : 0; iy <= (edgeY ? 1 : 0); iy++)
        {
          if (ix == 0 && iy == 0)
          {
            continue;
          }

          float l = left + ix * Width;
          float r = right + ix * Width;
          float t = top + iy * Height;
          float b = bottom + iy * Height;

          if (l < sr && r > sl && t < sb && b > st)
          {
            return true;
          }
        }
      }

      return false;
    }

    private bool GridSolid(float x, float y)
    {
      int cx = Column(x);
      int cy = Row(y);

      return cx >= 0 && cy >= 0 && cx < columns && cy < rows && solid[cx, cy];
    }

    /// <summary>Ce qui tue au contact. Sortir de l'ecran par le bas n'en fait PAS partie.</summary>
    public bool IsDeadly(float x, float y, float time = 0f)
    {
      if (InZone(x, y, time) || InThorns(x, y) || (balls.Count > 0 && Struck(x, y, time)))
      {
        return true;
      }

      int cx = Column(x);
      int cy = Row(y);

      return cx >= 0 && cy >= 0 && cx < columns && cy < rows && deadly[cx, cy];
    }

    private int Column(float x)
    {
      return (int)Math.Floor(WrapX(x - Origin.X) / CELL);
    }

    private int Row(float y)
    {
      return (int)Math.Floor(WrapY(y - Origin.Y) / CELL);
    }

    public float WrapX(float x)
    {
      if (Width <= 0f || !Wraps)
      {
        return x;
      }

      while (x < 0f) { x += Width; }
      while (x >= Width) { x -= Width; }
      return x;
    }

    public float WrapY(float y)
    {
      if (Height <= 0f || !Wraps)
      {
        return y;
      }

      while (y < 0f) { y += Height; }
      while (y >= Height) { y -= Height; }
      return y;
    }

    public float DiffX(float from, float to)
    {
      return Shortest(to - from, Width);
    }

    public float DiffY(float from, float to)
    {
      return Shortest(to - from, Height);
    }

    private float Shortest(float d, float span)
    {
      if (span <= 0f || !Wraps)
      {
        return d;
      }

      while (d > span / 2f) { d -= span; }
      while (d < -span / 2f) { d += span; }
      return d;
    }
  }
}
