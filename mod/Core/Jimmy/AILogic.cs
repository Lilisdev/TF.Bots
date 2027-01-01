// JIMMY, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-jimmy @ 648a027 (VSCode/AI/AILogic.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;

using TowerFall;
using static TowerFall.Arrow;
using static TowerFall.Player;

namespace TF.Bots.Core.Jimmy
{
  internal class AILogic : IAgentLogic
  {
    /// <summary>The port's: how long the frame it decides for lasts, in seconds (upstream: Engine.DeltaTime, one decision an update).</summary>
    private float deltaTime;

    private Level level;
    private int index;
    protected List<InputState> shoot = new List<InputState>();
    protected Random random;
    public InputState prevInputState;
    public InputState inputState;

    //const int X = 0;
    //const int Y = 1;
    //const int JUMP = 2;
    //const int DODGE = 3;
    //const int SHOOT = 4;

    public int[,] levelGrid;
    public const int LEVEL_WIDTH = 32;  // 32 BLOCK
    public int levelWidth = LEVEL_WIDTH;  // 32 BLOCK
    public const int LEVEL_HEIGHT = 24; // 24 BLOCK
    public int levelHeight = LEVEL_HEIGHT; // 24 BLOCK
    public const int BLOCK_SIZE = 10;
    public static bool levelCalculated = false;
    public Point lastStart;

    // --- Bibliothèque de mouvements disponibles ---
    public List<MovementAction> movementLibrary;
    // --- Variables IA (à placer en haut de ta classe) ---
    public Queue<MovementAction> currentActions = new Queue<MovementAction>();
    public float actionTimer = 0f;


    public MovementAction currentAction = null;
    public int currentPhaseIndex = 0;
    public float phaseTimer = 0f;
    // Variables globales à ajouter en haut de la classe :
    public float pathRecalcTimer = 0f;
    public const float PATH_RECALC_INTERVAL = 0.25f; //0.25f; // secondes
    public List<Point> currentPath = null;
    public int currentPathIndex = 0;
    public Point lastGoal = new Point(-1, -1);

    public bool isJumping = false;
    public int ledgeCooldown = 0;
    public bool ledgeJump = false;
    public int ledgeJumpCooldown = 0;
    public int ledgeJumpDir = 0;

    public const int MAX_JUMP_HEIGHT = 3;   // cases max qu’on peut sauter
    public const int MAX_FALL_HEIGHT = 50;  // cases max qu’on peut tomber

    // --- Variables à ajouter en haut de la classe ---
    public int shootState = 0; // 0 = idle, 1 = preparing, 2 = shooting, 3 = cooldown
    public int shootFrameCounter = 0;
    public Vector2 shootDirection = Vector2.Zero;
    public const int SHOOT_HOLD_FRAMES = 5;
    public const int SHOOT_COOLDOWN_FRAMES = 5;
    // Variables supplémentaires à mettre en haut de la classe
    public float shootCooldownTimer = 0f;
    public const float SHOOT_COOLDOWN_MIN = 0.10f;
    public const float SHOOT_COOLDOWN_MAX = 0.50f;
    public float nextShootCooldown = SHOOT_COOLDOWN_MIN;
    public const int MIN_X_SHOOT = 15; // portée minimale en X pour tirer
    public const int MIN_Y_SHOOT = 15; // portée minimale en Y pour tirer
    public const int MIN_X_DIAG_SHOOT = 17; // portée minimale en X pour tirer
    public const int MIN_Y_DIAG_SHOOT = 9; // portée minimale en Y pour tirer
    // Port: seeded by the seat, as his other generator (critique 1/1: the same seed must give the same rounds). Upstream: new Random().
    private Random rand = new Random(1);

    public const int ARROW_CATCH_RANGE = 1; // nombre de cases autour du joueur pour tenter le catch


    public List<Point> debugPath = new List<Point>();
    public List<string> debugMoves = new List<string>();
    public const float DEBUG_CELL_SIZE = 10f; // correspond à BLOCK_SIZE

    public Entity enemy;
    public Player player;
    public PlayerInfo playerInfo = new PlayerInfo();
    public List<ArrowInfo> arrows = new List<ArrowInfo>();
    public PlayerInfo enemyInfo = new PlayerInfo();

    public void Initialize(int index)
    {
      this.index = index;
      random = new Random(index * 666);
      rand = new Random(index * 7919 + 1);

      playerInfo = new PlayerInfo();
      enemyInfo = new PlayerInfo();
    }

    public void SetLevel(Level level)
    {
      this.level = level;
    }

    // Port: a new round starts clean (critique 1/1: a move or a shot under way went on into the next round).
    public void Gone()
    {
      currentActions.Clear(); currentAction = null; shootState = 0; prevInputState = default;
    }

    public System.Collections.Generic.List<int> Update(float step)
    {
      deltaTime = step / 60f;
      // **Rien pendant le gel d'avant-manche.**
      //
      // Le jeu met les archers dans l'etat Frozen pendant le decompte : ils ne bougent
      // pas, mais ce gel ne concerne que LEUR update. Nos actions, elles, continuaient
      // d'etre calculees et poussees - on voyait donc l'IA s'agiter derriere le
      // decompte alors que les humains attendaient.
      //
      // On rend la liste d'actions VIDE plutot que de sortir : le contrat de l'API est
      // un tableau, et tout a zero veut dire "rien de demande".
      Player self = level?.GetPlayer(index);

      if (self != null && self.State == Player.PlayerStates.Frozen)
      {
        for (int i = 0; i < actions.Count; i++)
        {
          actions[i] = 0;
        }

        return actions;
      }

      return Move();
    }

    public void setX(int x) {
      inputState.AimAxis.X = x;
      inputState.MoveX = x;
    }
    public void setY(int y)
    {
      inputState.AimAxis.Y = y;
      inputState.MoveY = y;
    }

    public void setJump(bool jump) {
      inputState.JumpCheck = jump;
      inputState.JumpPressed = !inputState.JumpCheck;
    }

    public void setDodge(bool dodge)
    {
      inputState.DodgeCheck = dodge;
      inputState.DodgePressed = !inputState.DodgeCheck;
    }


    List<int> actions = new List<int>() { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

    List<int> GetAction() {
      actions[IAgentLogic.X] = inputState.MoveX;
      actions[IAgentLogic.Y] = inputState.MoveY;
      actions[IAgentLogic.JUMP_CHECK] = inputState.JumpCheck ? 1 : 0;
      actions[IAgentLogic.JUMP_PRESSED] = inputState.JumpPressed ? 1 : 0;
      actions[IAgentLogic.DODGE_CHECK] = inputState.DodgeCheck ? 1 : 0;
      actions[IAgentLogic.DODGE_PRESSED] = inputState.DodgePressed ? 1 : 0;
      actions[IAgentLogic.SHOOT_CHECK] = inputState.ShootCheck ? 1 : 0;
      actions[IAgentLogic.SHOOT_PRESSED] = inputState.ShootPressed ? 1 : 0;
      return actions;     
    }
    public void setCopy() {
      //this.input.prevInputState = this.input.GetCopy(this.input.inputState);
      prevInputState = new InputState
      {
        AimAxis = inputState.AimAxis,
        ArrowsPressed = inputState.ArrowsPressed,
        DodgeCheck = inputState.DodgeCheck,
        DodgePressed = inputState.DodgePressed,
        JumpCheck = inputState.JumpCheck,
        JumpPressed = inputState.JumpPressed,
        MoveX = inputState.MoveX,
        MoveY = inputState.MoveY,
        ShootCheck = inputState.ShootCheck,
        ShootPressed = inputState.ShootPressed
      };
    }

    public int getIndex()
    {
      return index;
    }

    private void UpdateLevelGrid()
    {
      // La taille de la grille se LIT sur le niveau, elle ne se devine plus.
      //
      // Elle etait choisie entre deux formats connus - 32x24, ou 42x24 quand WiderSet
      // annonçait le mode large. Ca couvrait les deux cas prevus et aucun autre : un
      // mode qui colle plusieurs niveaux (Scroll) en fait un de 64x48 ou davantage, et
      // l'IA n'en voyait que le coin superieur gauche.
      //
      // Les tuiles du niveau portent la reponse exacte : leur grille de collision est
      // faite de cases de dix pixels, comme celle-ci. Il n'y a donc rien a convertir,
      // et rien a mettre a jour le jour ou un format de plus apparait.
      Grid tiles = level?.Tiles?.Grid;

      if (tiles != null)
      {
        levelWidth = tiles.CellsX;
        levelHeight = tiles.CellsY;
      }
      else
      {
        levelWidth = LEVEL_WIDTH;
        levelHeight = 24;
      }

      // Reallouee des que le format change, et pas seulement la premiere fois : passer
      // d'une manche normale a une manche large gardait sinon une grille de 32 de
      // large alors que le code la parcourt sur 42.
      if (levelGrid == null
          || levelGrid.GetLength(0) != levelHeight
          || levelGrid.GetLength(1) != levelWidth)
      {
        levelGrid = new int[levelHeight, levelWidth];
      }


      // Chercher le Miasma dans les entités du niveau
      Miasma miasma = level.Layers[0].GetFirst<Miasma>();
      Lava lava = level.Layers[0].GetFirst<Lava>();
      Spikeball spikeball = level.Layers[0].GetFirst<Spikeball>();

      bool hasMiasma = false;
      bool hasLava = false;
      bool hasSpikeball = false;

      for (int y = 0; y < levelHeight; y++)
      {
        for (int x = 0; x < levelWidth; x++)
        {
          // sample world point at center of cell
          float worldX = x * BLOCK_SIZE + (BLOCK_SIZE * 0.5f);
          float worldY = y * BLOCK_SIZE + (BLOCK_SIZE * 0.5f);

          Vector2 worldPoint = new Vector2(worldX, worldY);
          levelGrid[y, x] = 0;

          // Vérifier d'abord si c'est un mur solide
          if (level.CollideCheck(worldPoint, GameTags.Solid))
          {
            levelGrid[y, x] = 1;
          }
          //if (level.CollideCheck(worldPoint, GameTags.LavaCollider))
          //{
          //  levelGrid[y, x] = 2;
          //  hasLava = true;
          //}
          if (lava != null && lava.Collidable && lava.Collider.Collide(worldPoint))
          {
            levelGrid[y, x] = 2;
            hasLava = true;
          }
          // Ensuite vérifier si c'est dans le Miasma
          if (miasma != null && miasma.Collidable && miasma.Collider.Collide(worldPoint))
          {
            levelGrid[y, x] = 3;
            hasMiasma = true;
          }
          if (spikeball != null && spikeball.Collidable && spikeball.Collider.Collide(worldPoint))
          {
            levelGrid[y, x] = 4;
            hasSpikeball = true;
          }

        }
      }


    }

    protected System.Collections.Generic.List<int> Move()
    {
      inputState = new InputState();
      inputState.AimAxis.X = 0;
      inputState.MoveX = 0;
      inputState.AimAxis.Y = 0;
      inputState.MoveY = 0;
      inputState.JumpCheck = false;
      inputState.DodgeCheck = false;
      inputState.ShootCheck = false;



      Player agent = level.GetPlayer(index);
      if (agent == null) return GetAction(); //TODO don't know if works when player died ... apparently yes
      if (agent.Dead)
      {
        //this.input.prevInputState = this.input.GetCopy(this.input.inputState);
        setCopy();
        return GetAction();
      }

      UpdatePerception();
      //return;

      // === RECALCUL DU CHEMIN À INTERVALLES RÉGULIERS ===
      pathRecalcTimer += deltaTime;
        if (currentAction == null && pathRecalcTimer >= PATH_RECALC_INTERVAL)
        {
          pathRecalcTimer = 0f;
          ComputeNewActionSequence();
          currentAction = null;
          currentPhaseIndex = 0;
        }

        //test si ledgegrab ongoing (todo test)
        /*
        if (playerInfo.GrabEdge &&
            (currentAction == null ||
            (currentAction.Name != "ledgegrableftout" && currentAction.Name != "ledgegrabrightout")))
        {
          string actionName = "";
          if (playerInfo.Facing == Facing.Left)
          {
            actionName = "ledgegrableftout";
          }
          else
          {
            actionName = "ledgegrabrightout";
          }
          currentAction = movementLibrary.Find(a => a.Name == actionName);
          currentActions.Clear();
        }
        else
        {
        }
        */

        // === LANCER UNE NOUVELLE ACTION ===
        if (currentAction == null && currentActions.Count > 0)
        {
          //foreach (var a in currentActions)

          currentAction = currentActions.Dequeue();
          currentAction.StartPoint = WorldToCell(player.Position);
          currentAction.StartPosition = player.Position;
          currentPhaseIndex = 0;

          // Left out of the port: upstream writes player.Speed = Vector2.Zero into the game here, before every move
          // (his moves are measured from a standstill). A bot of ours acts by its buttons only.

          if (currentAction.Phases.Count > 0)
            phaseTimer = currentAction.Phases[currentPhaseIndex].Duration;

          //ApplyPhaseInputs(currentAction.Phases[currentPhaseIndex]);
        }


        HandleArrowCatch();
        HandleShooting();
        if (shootState != 0)
        {
          currentActions.Clear();
          currentAction = null;
          currentPhaseIndex = 0;
          phaseTimer = 0f;
          //input.inputState.MoveX = 0;
          //input.inputState.MoveY = 0;
          //input.inputState.JumpCheck = false;
          //input.inputState.JumpPressed = false;
          //input.inputState.DodgeCheck = false;
          //input.inputState.DodgePressed = false;
          setCopy();
          return GetAction();
        }
        // === ACTION EN COURS ===
        if (currentAction != null)
        {
          ExecuteActionPhases(currentAction);
        }
        setCopy();
        return GetAction();
    }

    private void ExecuteActionPhases(MovementAction action)
    {
      int safetyCounter = 0; // sécurité pour éviter boucle infinie

      while (action != null && currentPhaseIndex < action.Phases.Count && safetyCounter++ < 10)
      {
        MovementPhase phase = action.Phases[currentPhaseIndex];

        // Vérifie la condition de la phase AVANT de l’exécuter
        bool conditionOk = phase.Condition == null || phase.Condition(this, action.StartPoint, action.StartPosition);

        if (!conditionOk)
        {
          // Passe directement à la suivante
          currentPhaseIndex++;
          if (currentPhaseIndex < action.Phases.Count)
            phaseTimer = action.Phases[currentPhaseIndex].Duration;
          continue;
        }

        // Phase active : on applique les inputs
        phaseTimer -= deltaTime;
        ApplyPhaseInputs(phase);

        // Condition de fin atteinte ?
        if (phase.IsFinished(this, action.StartPoint, action.StartPosition, phaseTimer))
        {
          currentPhaseIndex++;
          if (currentPhaseIndex >= action.Phases.Count)
          {
            currentAction = null; // Fin de l’action complète
            return;
          }
          else
          {
            phaseTimer = action.Phases[currentPhaseIndex].Duration;
          }
        }

        break; // on sort si on est sur une phase active et valide
      }

      // Si toutes les phases ont été sautées → fin de l’action
      if (currentAction != null && currentPhaseIndex >= currentAction.Phases.Count)
      {
        currentAction = null;
      }
    }

    // --- Nouvelle fonction : calcul du chemin en actions physiques ---
    private void ComputeNewActionSequence()
    {
      Point start = new Point(playerInfo.X, playerInfo.Y);
      Point goal = ChooseGoal(start);

      // Trouve un chemin de cellules basé sur les mouvements possibles
      List<Point> path = FindPathUsingMovementLibrary(start, goal);
      this.debugPath = path != null ? new List<Point>(path) : new List<Point>();
      if (path == null || path.Count == 0)
        return;

      currentActions.Clear();
      foreach (var moveName in debugMoves)
      {
        var act = movementLibrary.FirstOrDefault(a => a.Name == moveName);
        if (act != null)
          currentActions.Enqueue(act);
      }
    }


    // --- Fonction pour retrouver quelle action correspond à un déplacement ---
    private MovementAction FindActionLeadingTo(Point from, Point to)
    {
      foreach (var move in movementLibrary)
      {
        List<Point> possible = move.ResultPositions(from, this);
        if (possible.Any(p => p == to))
          return move;
      }
      return null;
    }


    // --- Application des inputs physiques selon l’action ---
    private void ApplyPhaseInputs(MovementPhase phase)
    {
      //this.input.inputState.MoveX = phase.MoveX;
      setX(phase.MoveX);
      //this.input.inputState.MoveY = phase.MoveY;
      setY(phase.MoveY);
      //this.input.inputState.JumpCheck = phase.Jump;
      setJump(phase.Jump);
      //this.input.inputState.JumpPressed = phase.Jump && !prevInputState.JumpCheck;
      inputState.JumpPressed = phase.Jump && !prevInputState.JumpCheck;
      //this.input.inputState.DodgeCheck = phase.Dash;
      setDodge(phase.Dash);
      //this.input.inputState.DodgePressed = phase.Dash && !prevInputState.DodgeCheck;
      inputState.DodgePressed = phase.Dash && !prevInputState.DodgeCheck;
      //this.input.inputState.AimAxis = new Vector2(phase.MoveX, phase.MoveY);

    }
    private void HandleArrowCatch()
    {
      if (player == null || arrows == null || arrows.Count == 0) return;

      // Parcours toutes les flèches
      foreach (var arrow in arrows)
      {
        // On ne tente de rattraper que si la flèche est encore en vol
        if (arrow.state == ArrowStates.Shooting ||
            arrow.state == ArrowStates.Drilling ||
            arrow.state == ArrowStates.Gravity ||
            arrow.state == ArrowStates.Falling)
        {
          // Calculer direction relative de la flèche par rapport au joueur
          Vector2 toPlayer = player.Position - arrow.Position;

          // Vérifier si la flèche va vers le joueur
          if (Vector2.Dot(toPlayer, arrow.Speed) > 0)
          {
            // Vérifier la proximité (X et Y en case)
            Point arrowCell = new Point(arrow.X, arrow.Y);
            Point playerCell = new Point(playerInfo.X, playerInfo.Y);

            if (Math.Abs(arrowCell.X - playerCell.X) <= ARROW_CATCH_RANGE &&
                Math.Abs(arrowCell.Y - playerCell.Y) <= ARROW_CATCH_RANGE)
            {
              // Activer le catch
              inputState.DodgeCheck = true;
              inputState.DodgePressed = !prevInputState.DodgeCheck;
              return; // on catch une flèche à la fois
            }
          }
        }
      }

      // Sinon, pas de flèche à attraper
      inputState.DodgeCheck = false;
      inputState.DodgePressed = false;
    }


    // --- Méthode pour gérer le tir ---
    private void HandleShooting()
    {
      if (player == null || enemy == null || playerInfo.NbArrows <= 0)
      {
        shootState = 0;
        return;
      }

      // Cooldown entre les tirs
      shootCooldownTimer += deltaTime;
      if (shootCooldownTimer < nextShootCooldown && shootState == 0) return;

      // Vérifier la ligne de visée
      if (!CanShootLineOfSight(new Point(playerInfo.X, playerInfo.Y), new Point(enemyInfo.X, enemyInfo.Y)))
      {
        shootState = 0;
        return; // mur sur le trajet, ne pas tirer
      }

      // Déterminer le type de tir et vérifier la portée
      // Calculer la distance en tenant compte du wrap (comme pour la ligne de visée)
      float deltaXDirect = enemyInfo.X - playerInfo.X;
      float deltaYDirect = enemyInfo.Y - playerInfo.Y;

      // Calculer les distances wrappées -- seulement si le wrap est PHYSIQUEMENT
      // possible (ouverture dans le mur du bord). Dans une arène fermée, pas de
      // wrap => Jimmy vise l'ennemi directement au lieu de foncer dans le mur.
      float deltaXWrapped = deltaXDirect;
      if (Math.Abs(deltaXDirect) > levelWidth / 2 && CanWrapHorizontal(playerInfo.Y))
      {
        deltaXWrapped = deltaXDirect > 0 ? deltaXDirect - levelWidth : deltaXDirect + levelWidth;
      }

      float deltaYWrapped = deltaYDirect;
      if (Math.Abs(deltaYDirect) > levelHeight / 2 && CanWrapVertical(playerInfo.X))
      {
        deltaYWrapped = deltaYDirect > 0 ? deltaYDirect - levelHeight : deltaYDirect + levelHeight;
      }

      // Essayer avec le chemin direct d'abord, puis avec le chemin wrappé si nécessaire
      bool canShoot = false;
      bool useWrappedPath = false;

      // Vérifier le chemin direct
      if (!canShoot)
      {
        float deltaX = deltaXDirect;
        float deltaY = deltaYDirect;

      // Tir horizontal
      if (Math.Abs(deltaY) <= 1 && Math.Abs(deltaX) <= MIN_X_SHOOT) canShoot = true;
      // Tir vertical haut
      else if (deltaX == 0 && deltaY < 0 && Math.Abs(deltaY) <= MIN_Y_SHOOT) canShoot = true;
        // Tir vertical bas
        else if (deltaX == 0 && deltaY > 0 && Math.Abs(deltaY) <= MIN_Y_SHOOT) canShoot = true;
        // Tir diagonale haut
        else if (deltaX != 0 && deltaY < 0)
        {
          int maxDiagonalX = MIN_X_DIAG_SHOOT;
          int maxDiagonalY = MIN_Y_DIAG_SHOOT;
          if (Math.Abs(deltaX) <= maxDiagonalX && Math.Abs(deltaY) <= maxDiagonalY) canShoot = true;
        }
        // Tir diagonale bas
        else if (deltaX != 0 && deltaY > 0)
        {
          int maxDiagonalX = MIN_X_DIAG_SHOOT;
          int maxDiagonalY = MIN_Y_DIAG_SHOOT;
          if (Math.Abs(deltaX) <= maxDiagonalX && Math.Abs(deltaY) <= maxDiagonalY) canShoot = true;
        }
      }

      // Si le chemin direct ne fonctionne pas, essayer le chemin wrappé
      if (!canShoot && (deltaXWrapped != deltaXDirect || deltaYWrapped != deltaYDirect))
      {
        float deltaX = deltaXWrapped;
        float deltaY = deltaYWrapped;

        // Tir horizontal
        if (Math.Abs(deltaY) <= 1 && Math.Abs(deltaX) <= MIN_X_SHOOT) { canShoot = true; useWrappedPath = true; }
        // Tir vertical haut
        else if (deltaX == 0 && deltaY < 0 && Math.Abs(deltaY) <= MIN_Y_SHOOT) { canShoot = true; useWrappedPath = true; }
        // Tir vertical bas
        else if (deltaX == 0 && deltaY > 0 && Math.Abs(deltaY) <= MIN_Y_SHOOT) { canShoot = true; useWrappedPath = true; }
      // Tir diagonale haut
      else if (deltaX != 0 && deltaY < 0)
      {
        int maxDiagonalX = MIN_X_DIAG_SHOOT;
          int maxDiagonalY = MIN_Y_DIAG_SHOOT;
          if (Math.Abs(deltaX) <= maxDiagonalX && Math.Abs(deltaY) <= maxDiagonalY) { canShoot = true; useWrappedPath = true; }
        }
        // Tir diagonale bas
        else if (deltaX != 0 && deltaY > 0)
        {
          int maxDiagonalX = MIN_X_DIAG_SHOOT;
          int maxDiagonalY = MIN_Y_DIAG_SHOOT;
          if (Math.Abs(deltaX) <= maxDiagonalX && Math.Abs(deltaY) <= maxDiagonalY) { canShoot = true; useWrappedPath = true; }
        }
      }

      // Calculer la direction de tir en fonction du chemin utilisé
      if (useWrappedPath)
      {
        // Utiliser les distances wrappées pour la direction
        Vector2 dir = new Vector2(deltaXWrapped, deltaYWrapped);
        if (dir != Vector2.Zero) dir.Normalize();
        shootDirection = dir;
      }
      else
      {
        // Utiliser la direction directe
        Vector2 dir = enemy.Position - player.Position;
        if (dir != Vector2.Zero) dir.Normalize();
        shootDirection = dir;
      }
      if (!canShoot)
      {
        shootState = 0;
        return; // hors portée, ne pas tirer
      }

      // --- Cycle multi-frame ---
      if (shootState == 0)
      {
        shootState = 1; // préparer le tir
        shootFrameCounter = 0;
        shootCooldownTimer = 0f; // reset cooldown
        nextShootCooldown = RandomShootCooldown(); // nouveau délai pour le prochain tir
      }

      if (shootState == 1) // préparer
      {
        shootFrameCounter++;
        inputState.AimAxis = shootDirection;
        inputState.ShootCheck = true;
        inputState.ShootPressed = true;

        if (shootFrameCounter >= SHOOT_HOLD_FRAMES)
        {
          shootState = 2;
          shootFrameCounter = 0;
        }
      }
      else if (shootState == 2) // relâchement
      {
        shootFrameCounter++;
        inputState.AimAxis = shootDirection;
        inputState.ShootCheck = false;
        inputState.ShootPressed = false;

        if (shootFrameCounter >= SHOOT_COOLDOWN_FRAMES)
        {
          shootState = 0; // prêt pour prochain tir
          shootFrameCounter = 0;
          //playerInfo.NbArrows--; // décrémente le nombre de flèches
        }
      }
    }

    private float RandomShootCooldown()
    {
      double range = SHOOT_COOLDOWN_MAX - SHOOT_COOLDOWN_MIN;
      return (float)(SHOOT_COOLDOWN_MIN + rand.NextDouble() * range);
    }

    // Le wrap (enroulement d'écran) n'est possible que s'il y a une ouverture
    // dans le mur du bord : sinon la flèche/le joueur frappe le mur. On vérifie
    // que les deux colonnes de bord de la ligne sont vides (pas de mur).
    private bool CanWrapHorizontal(int row)
    {
      if (row < 0 || row >= levelHeight) return false;
      return levelGrid[row, 0] == 0 && levelGrid[row, levelWidth - 1] == 0;
    }

    // Idem pour le wrap vertical (haut/bas) sur une colonne donnée.
    private bool CanWrapVertical(int col)
    {
      if (col < 0 || col >= levelWidth) return false;
      return levelGrid[0, col] == 0 && levelGrid[levelHeight - 1, col] == 0;
    }

    // --- Méthode pour vérifier si une position est un trou (zone vide aux bords) ---
    private bool IsPit(int x, int y)
    {
      if (x < 0 || y < 0 || x >= levelWidth || y >= levelHeight)
        return false;

      // Un trou est une zone vide (walkable) aux bords du niveau
      // Trous horizontaux : aux bords gauche/droite
      bool isHorizontalPit = (x == 0 || x == levelWidth - 1) && IsCellWalkable(x, y);
      // Trous verticaux : aux bords haut/bas
      bool isVerticalPit = (y == 0 || y == levelHeight - 1) && IsCellWalkable(x, y);

      return isHorizontalPit || isVerticalPit;
    }

    // --- Méthode pour obtenir la position wrap correspondante à travers un trou ---
    private List<Point> GetWrappedPositions(Point pos)
    {
      List<Point> wrapped = new List<Point>();
      wrapped.Add(pos); // Position originale

      // Wrap horizontal : trou à gauche <-> trou à droite
      if (pos.X == 0 && IsPit(pos.X, pos.Y))
      {
        wrapped.Add(new Point(levelWidth - 1, pos.Y));
      }
      else if (pos.X == levelWidth - 1 && IsPit(pos.X, pos.Y))
      {
        wrapped.Add(new Point(0, pos.Y));
      }

      // Wrap vertical : trou en haut <-> trou en haut (même Y)
      if (pos.Y == 0 && IsPit(pos.X, pos.Y))
      {
        wrapped.Add(new Point(pos.X, levelHeight - 1));
      }
      else if (pos.Y == levelHeight - 1 && IsPit(pos.X, pos.Y))
      {
        wrapped.Add(new Point(pos.X, 0));
      }

      return wrapped;
    }

    // --- Méthode pour vérifier si le tir est possible sans mur (avec support des trous) ---
    private bool CanShootLineOfSight(Point start, Point end)
    {
      // Essayer le chemin direct
      if (CanShootLineOfSightDirect(start, end))
        return true;

      // Essayer les chemins à travers les trous (wrap)
      List<Point> startWrapped = GetWrappedPositions(start);
      List<Point> endWrapped = GetWrappedPositions(end);

      foreach (Point startWrap in startWrapped)
      {
        foreach (Point endWrap in endWrapped)
        {
          if (CanShootLineOfSightDirect(startWrap, endWrap))
            return true;
        }
      }

      return false;
    }

    // --- Méthode pour vérifier la ligne de visée directe (sans wrap) ---
    private bool CanShootLineOfSightDirect(Point start, Point end)
    {
      int x0 = start.X;
      int y0 = start.Y;
      int x1 = end.X;
      int y1 = end.Y;

      // Détecter si on traverse un bord horizontal (gauche <-> droite)
      int dxDirect = Math.Abs(x1 - x0);
      int dxWrapped = levelWidth - dxDirect;
      bool useWrappedX = dxWrapped < dxDirect && dxWrapped < levelWidth / 2;

      // Détecter si on traverse un bord vertical (haut <-> bas)
      int dyDirect = Math.Abs(y1 - y0);
      int dyWrapped = levelHeight - dyDirect;
      bool useWrappedY = dyWrapped < dyDirect && dyWrapped < levelHeight / 2;

      // Ajuster les coordonnées de destination si on utilise le wrap
      if (useWrappedX)
      {
        if (x0 < x1)
          x1 = x1 - levelWidth; // Aller vers la gauche depuis la droite
        else
          x1 = x1 + levelWidth; // Aller vers la droite depuis la gauche
      }

      if (useWrappedY)
      {
        if (y0 < y1)
          y1 = y1 - levelHeight; // Aller vers le haut depuis le bas
        else
          y1 = y1 + levelHeight; // Aller vers le bas depuis le haut
      }

      int dx = Math.Abs(x1 - x0);
      int dy = Math.Abs(y1 - y0);
      int sx = x0 < x1 ? 1 : -1;
      int sy = y0 < y1 ? 1 : -1;
      int err = dx - dy;

      while (true)
      {
        // Vérifie la cellule actuelle
        // Appliquer le wrap pour obtenir les coordonnées valides
        int checkX = (x0 + levelWidth) % levelWidth;
        int checkY = (y0 + levelHeight) % levelHeight;

        // Si on traverse un mur solide, le tir est bloqué
        if (IsSolid(checkX, checkY)) return false;

        if (x0 == x1 && y0 == y1) break;

        int e2 = 2 * err;
        if (e2 > -dy)
        {
          err -= dy;
          x0 += sx;
        }
        if (e2 < dx)
        {
          err += dx;
          y0 += sy;
        }
      }

      return true; // pas de mur sur la ligne
    }
    public bool IsDangerous(int x, int y)
    {
      if (x < 0 || y < 0 || x >= levelWidth || y >= levelHeight)
        return false;
      int cellValue = levelGrid[y, x];
      return cellValue == 2 || cellValue == 3 || cellValue == 4; // 2 = Lava, 3 = Miasma, 4 = Spikeball
    }

    public bool IsCellWalkable(int x, int y)
    {
      if (x < 0 || y < 0 || x >= levelWidth || y >= levelHeight)
        return false;
      int cellValue = levelGrid[y, x];
      // 0 = vide, 1 = solide, 2+ = dangereux -> non walkable
      return cellValue == 0; // Exclut les solides (1) et les zones dangereuses (2, 3, 4)
    }

    public bool IsCellsWalkable(int fromX, int toX, int fromY, int toY)
    {
      // On s’assure que les indices sont dans les bornes du niveau
      // Permet de gérer un intervalle dans les deux sens (gauche ou droite)
      int startX = Math.Min(fromX, toX);
      int endX = Math.Max(fromX, toX);
      int startY = Math.Min(fromY, toY);
      int endY = Math.Max(fromY, toY);

      // On parcourt toutes les cellules entre les deux X
      for (int x = startX; x <= endX; x++)
      {
        for (int y = startY; y <= endY; y++)
        {
          // Si la case est un mur, ce n’est pas walkable
          if (!IsCellWalkable(x, y))
            return false;
        }
        // Optionnel : vérifier aussi qu’il y a un sol dessous
        // si tu veux t’assurer qu’on ne traverse pas un vide
        // if (!HasGroundBelow(x, y))
        //     return false;
      }

      return true;
    }

    public bool IsSolid(int x, int y)
    {
      if (x < 0 || y < 0 || x >= levelWidth || y >= levelHeight)
        return false;
      return levelGrid[y, x] == 1; // 0 = vide, 1+ = obstacle
    }

    public bool IsSolid(int fromX, int toX, int y)
    {
      // On s’assure que les indices sont dans les bornes du niveau
      // Permet de gérer un intervalle dans les deux sens (gauche ou droite)
      int start = Math.Min(fromX, toX);
      int end = Math.Max(fromX, toX);

      // On parcourt toutes les cellules entre les deux X
      for (int x = start; x <= end; x++)
      {
        // Si la case est un mur, ce n’est pas walkable
        if (!IsSolid(x, y))
          return false;

        // Optionnel : vérifier aussi qu’il y a un sol dessous
        // si tu veux t’assurer qu’on ne traverse pas un vide
        // if (!HasGroundBelow(x, y))
        //     return false;
      }

      return true;
    }

    public bool IsSolid(int fromX, int toX, int fromY, int toY)
    {
      // On s’assure que les indices sont dans les bornes du niveau
      // Permet de gérer un intervalle dans les deux sens (gauche ou droite)
      //int startX = Math.Min(fromX, toX);
      //int endX = Math.Max(fromX, toX);
      int startY = Math.Min(fromY, toY);
      int endY = Math.Max(fromY, toY);

      // On parcourt toutes les cellules entre les deux X
      //for (int x = startX; x <= endX; x++)
      //{
      for (int y = startY; y <= endY; y++)
      {
        // Si la case est un mur, ce n’est pas walkable
        if (!IsSolid(fromX, toX, y))
          return false;
      }
      // Optionnel : vérifier aussi qu’il y a un sol dessous
      // si tu veux t’assurer qu’on ne traverse pas un vide
      // if (!HasGroundBelow(x, y))
      //     return false;
      //}

      return true;
    }

    public bool IsAreaFree(int fromX, int toX, int fromY, int toY)
    {
      int startX = Math.Min(fromX, toX);
      int endX = Math.Max(fromX, toX);
      int startY = Math.Min(fromY, toY);
      int endY = Math.Max(fromY, toY);

      for (int x = startX; x <= endX; x++)
      {
        for (int y = startY; y <= endY; y++)
        {
          if (IsSolid(x, y))
            return false; // il y a un mur -> pas libre
          if (IsDangerous(x, y))
            return false; // il y a une zone dangereuse -> pas libre
        }
      }
      return true; // toutes les cases sont libres
    }

    // Vérifie si une cellule est proche d'une zone dangereuse (dans un rayon de 1 case)
    private bool IsNearDangerousZone(int x, int y)
    {
      for (int dx = -1; dx <= 1; dx++)
      {
        for (int dy = -1; dy <= 1; dy++)
        {
          if (dx == 0 && dy == 0) continue; // sauter la case elle-même
          int checkX = x + dx;
          int checkY = y + dy;
          if (IsDangerous(checkX, checkY))
            return true;
        }
      }
      return false;
    }

    private List<Point> FindPathUsingMovementLibrary(Point start, Point goal)
    {
      if (movementLibrary == null)
        InitMovementLibrary();

      // Port (1/1, measured: up to 241 ms a decision on a fast PC): the open list was sorted again at each step and searched for each new cell.
      // A priority queue (ties in the order nodes were added) and a set of the cells in it find the same path without that cost.
      var open = new PriorityQueue<Node, (float F, int Seq)>();
      var inOpen = new HashSet<Point>();
      var closed = new HashSet<Point>();
      int seq = 0;

      Node startNode = new Node(start, 0, Heuristic(start, goal), null) { PhaseIndex = 0 };
      open.Enqueue(startNode, (startNode.F, seq++)); inOpen.Add(start);

      int safety = 0;
      const int MAX_ITER = 8000;

      while (open.Count > 0 && safety++ < MAX_ITER)
      {
        // Le coût total F = G + H le plus bas
        Node current = open.Dequeue();

        // Objectif atteint (y compris via wraps)
        if (IsGoalReached(current.Position, goal))
        {
          var foundPath = ReconstructPath(current);
          this.debugPath = foundPath != null ? new List<Point>(foundPath) : new List<Point>();
          return foundPath;
        }

        if (closed.Contains(current.Position)) continue;
        closed.Add(current.Position);

        foreach (var move in movementLibrary)
        {
          //if (move.Name == "leftm1")

          //if (move.Name == "jumplefetholem2m0")

          if (!move.Condition(current.Position, this)) continue;


          // Récupère toutes les positions possibles pour ce mouvement
          List<Point> possibleDestinations = move.ResultPositions != null
              ? move.ResultPositions(current.Position, this)
              : new List<Point> { new Point(0, 0) };

          foreach (Point dest in possibleDestinations)
          {
            Point d = dest;
            // Vérifier les limites
            if (d.X < 0 || d.X >= levelWidth || d.Y < 0 || d.Y >= levelHeight)
              continue;

            // ===== OPTION 1 : tester la position en l'air =====
            TryAddNode(current, d, move, open, inOpen, ref seq, closed, goal);

            // ===== OPTION 2 : tester la chute =====
            if (!HasGroundBelow(d.X, d.Y))
            {
              Point fallPos = SimulateFall(d);
              TryAddNode(current, fallPos, move, open, inOpen, ref seq, closed, goal);
            }

            // ===== OPTION 3 : tester les wraps à travers les trous =====
            List<Point> wrappedDests = GetWrappedPositions(d);
            foreach (Point wrappedDest in wrappedDests)
            {
              if (wrappedDest.Equals(d)) continue; // Déjà testé

              // Vérifier que c'est un trou valide
              if (IsPit(wrappedDest.X, wrappedDest.Y))
              {
                TryAddNode(current, wrappedDest, move, open, inOpen, ref seq, closed, goal);

                // Tester aussi la chute depuis la position wrap
                if (!HasGroundBelow(wrappedDest.X, wrappedDest.Y))
                {
                  Point fallPosWrap = SimulateFall(wrappedDest);
                  TryAddNode(current, fallPosWrap, move, open, inOpen, ref seq, closed, goal);
                }
              }
            }

            //if (!HasGroundBelow(d.X, d.Y)) d = SimulateFall(d); //todo sometime i don t want to fall but stay in air

            //// Ne pas se poser dans un mur
            //if (IsSolid(d.X, d.Y)) continue;  //todo comment to have multiple option of movement
            ////if (!IsCellWalkable(d.X, d.Y)) continue;  //todo comment to have multiple option of movement
            ////Logger.Info("IsCellWalkable true");

            //// Déjà visité
            //if (closed.Contains(d)) continue;
            ////Logger.Info("pas deja visité");

            //// Ajuster le coût selon la direction : favoriser les mouvements vers le haut
            //float adjustedCost = move.Cost;
            //int deltaY = d.Y - current.Position.Y;
            //if (deltaY < 0) // mouvement vers le haut
            //{
            //  // Réduire le coût des mouvements vers le haut pour les favoriser
            //  adjustedCost *= 0.9f;
            //}

            //float g = current.G + adjustedCost;
            //Node existing = open.FirstOrDefault(n => n.Position.Equals(d));
            //if (existing == null)
            //{
            //  Node newNode = new Node(d, g, Heuristic(d, goal), current) { PhaseIndex = 0, MoveName = move.Name };
            //  open.Add(newNode);
            //}
            //else if (g < existing.G)
            //{
            //  existing.G = g;
            //  existing.Parent = current;
            //}
          }
        }
      }

      return null; // pas de chemin trouvé
    }

    void TryAddNode(Node current, Point d, MovementAction move,
                PriorityQueue<Node, (float F, int Seq)> open, HashSet<Point> inOpen, ref int seq, HashSet<Point> closed, Point goal)
    {
      if (IsSolid(d.X, d.Y)) return;
      if (IsDangerous(d.X, d.Y)) return; // Éviter les zones dangereuses
      if (closed.Contains(d)) return;

      float adjustedCost = move.Cost;
      int deltaY = d.Y - current.Position.Y;
      if (deltaY < 0) adjustedCost *= 0.9f;

      // Pénalité supplémentaire si proche d'une zone dangereuse
      if (IsNearDangerousZone(d.X, d.Y))
      {
        adjustedCost *= 1.2f; // Augmente le coût de 20% si proche d'un danger
      }

      float g = current.G + adjustedCost;

      if (inOpen.Add(d))
      {
        var node = new Node(d, g, Heuristic(d, goal), current)
        {
          PhaseIndex = 0,
          MoveName = move.Name
        };
        open.Enqueue(node, (node.F, seq++));
      }
      else
      {
        // ❌ Do NOT update existing nodes
        // First path wins → prevents MoveName corruption
        return;
      }
    }


    // --- Vérifie si l'objectif est atteint (y compris via wraps) ---
    private bool IsGoalReached(Point current, Point goal)
    {
      // Vérification directe
      if (current.Equals(goal))
        return true;

      // Vérification via wraps
      List<Point> currentWrapped = GetWrappedPositions(current);
      List<Point> goalWrapped = GetWrappedPositions(goal);

      foreach (Point cw in currentWrapped)
      {
        foreach (Point gw in goalWrapped)
        {
          if (cw.Equals(gw))
            return true;
        }
      }

      return false;
    }

    private float Heuristic(Point a, Point b)
    {
      // Calculer la distance minimale en tenant compte des wraps
      int dx = Math.Min(Math.Abs(a.X - b.X), levelWidth - Math.Abs(a.X - b.X));
      int dy = Math.Min(Math.Abs(a.Y - b.Y), levelHeight - Math.Abs(a.Y - b.Y));

      // Favoriser les mouvements vers le haut (la cible est souvent au-dessus)
      // Si la cible est au-dessus, pénaliser moins les mouvements verticaux
      int deltaY = b.Y - a.Y;
      // Ajuster pour le wrap vertical
      if (Math.Abs(deltaY) > levelHeight / 2)
      {
        deltaY = deltaY > 0 ? deltaY - levelHeight : deltaY + levelHeight;
      }

      if (deltaY < 0) // cible au-dessus
      {
        // Réduire le coût des mouvements verticaux vers le haut
        return dx + (dy * 0.8f); // pénalité réduite pour monter
      }
      else if (deltaY > 0) // cible en dessous
      {
        // Les mouvements vers le bas sont plus faciles (gravité)
        return dx + (dy * 0.6f);
      }

      // Même hauteur
      return dx + dy;
    }

    private List<Point> ReconstructPath(Node node)
    {
      List<Point> path = new List<Point>();
      var moves = new List<string>(); // 🔥 noms des mouvements utilisés
      Node cur = node;
      while (cur != null)
      {
        path.Insert(0, cur.Position);
        if (!string.IsNullOrEmpty(cur.MoveName))
          moves.Add(cur.MoveName);
        cur = cur.Parent;
      }

      moves.Reverse();
      this.debugMoves = moves;
      return path;
    }


    void UpdatePerception()
    {
      UpdateLevelGrid();
      //TreasureChest
      //JumpPad
      int playerIndex = index;
      player = level.GetPlayer(index);
      /// ---Trouver l’ennemi le plus proche parmi tous les joueurs ---
      enemy = null;
      float bestDist = float.MaxValue;
      {
        foreach (Player p in level.Players)
        {
          if (p == null) continue;
          if (p.PlayerIndex == index) continue;     // ignorer soi-même
          if (p.Dead) continue;                     // ignorer joueurs morts/inactifs
          if (p.TeamColor != Allegiance.Neutral && p.TeamColor == player.TeamColor) continue; // ignorer joueurs meme team

          // distance en cases (Manhattan)
          Point pc = WorldToCell(p.Position);
          float dist = Math.Abs(pc.X - playerInfo.X) + Math.Abs(pc.Y - playerInfo.Y);

          if (dist < bestDist)
          {
            bestDist = dist;
            enemy = p;
          }
        }
      }

      if (player != null)
      {
        UpdatePlayerInfo(player, playerInfo);
      }
      if (enemy != null)
      {
        //UpdatePlayerInfo(enemy, enemyInfo);
        UpdateEnemyInfo(enemy, enemyInfo);
      }
      UpdateArrowInfo();
    }

    void UpdatePlayerInfo(Player player, PlayerInfo playerInfo)
    {
      Point cell = WorldToCell(player.Position);
      playerInfo.X = cell.X;
      playerInfo.Y = cell.Y;
      //playerInfo.X = (int)player.Position.X / 5;
      //playerInfo.Y = (int)player.Position.Y / 5;
      playerInfo.onGround = player.OnGround;
      playerInfo.GrabEdge = player.State == PlayerStates.LedgeGrab;
      playerInfo.Speed = player.Speed;
      playerInfo.dodgeCooldown = BotSearch.dodgeCooldownRef(player);
      playerInfo.NbArrows = player.Arrows.Count;
    }

    void UpdateEnemyInfo(Entity entity, PlayerInfo playerInfo)
    {

      Point cell = WorldToCell(entity.Position);
      playerInfo.X = cell.X;
      playerInfo.Y = cell.Y;
      //playerInfo.X = (int)player.Position.X / 5;
      //playerInfo.Y = (int)player.Position.Y / 5;
      //playerInfo.Speed = player.Speed;
      //playerInfo.NbArrows = player.Arrows.Count;
    }

    void UpdateArrowInfo()
    {
      arrows.Clear();
      foreach (Arrow arrow in level[GameTags.Arrow])
      {
        ArrowInfo arrowInfo = new ArrowInfo();
        arrowInfo.state = arrow.State;
        arrowInfo.Position = arrow.Position;
        arrowInfo.Speed = arrow.Speed;
        Point cell = WorldToCell(arrow.Position);
        arrowInfo.X = cell.X;
        arrowInfo.Y = cell.Y;
        arrowInfo.isCollectible = arrow.IsCollectible;
        arrowInfo.type = arrow.ArrowType;
        //public enum ArrowTypes
        //{
        //  Normal,
        //  Bomb,
        //  SuperBomb,
        //  Laser,
        //  Bramble,
        //  Drill,
        //  Bolt,
        //  Feather,
        //  Trigger,
        //  Prism
        //}
        arrows.Add(arrowInfo);
      }
    }

    public Point WorldToCell(Vector2 pos)
    {
      int cellX = (int)(pos.X / BLOCK_SIZE);
      int cellY = (int)(pos.Y / BLOCK_SIZE);
      // clamp inside
      if (cellX < 0) cellX = 0;
      if (cellX >= levelWidth) cellX = levelWidth - 1;
      if (cellY < 0) cellY = 0;
      if (cellY >= levelHeight) cellY = levelHeight - 1;
      return new Point(cellX, cellY);
    }

    // --- Description d’un mouvement possible ---

    private void InitMovementLibrary()
    {
      movementLibrary = AIMovementLibrary.BuildLibrary(this);
      //Shuffle(movementLibrary);
    }

    // --- Aides de physique simple ---
    private bool HasGroundBelow(int x, int y)
    {
      if (y + 1 >= levelHeight) return true;
      return !IsCellWalkable(x, y + 1);
    }

    private bool ClearHeadspace(int x, int y, int height)
    {
      for (int i = 1; i <= height; i++)
      {
        if (!IsCellWalkable(x, y - i)) return false;
      }
      return true;
    }

    private Point SimulateFall(Point from)
    {
      for (int f = 1; f < 24; f++) // chute max 24 cases
      {
        // --- calcul du Y avec wrap vertical ---
        int fy = (from.Y + f) % levelHeight;

        // --- calcul du X avec wrap horizontal ---
        int fx = (from.X + levelWidth) % levelWidth;

        // Arrêter la chute si on rencontre une zone dangereuse
        if (IsDangerous(fx, fy))
        {
          // retourne la position juste au-dessus de la zone dangereuse
          int prevY = (fy - 1 + levelHeight) % levelHeight;
          return new Point(fx, prevY);
        }

        // si la case n'est pas walkable (sol, obstacle, mur, etc.)
        if (!IsCellWalkable(fx, fy))
        {
          // retourne la position juste au-dessus du bloc rencontré
          int prevY = (fy - 1 + levelHeight) % levelHeight;
          return new Point(fx, prevY);
        }
      }

      // si rien n'a stoppé la chute, on atterrit juste avant de boucler
      int landingY = (from.Y + 23) % levelHeight;  //todo correction ? 23 ?
      return new Point((from.X + levelWidth) % levelWidth, landingY);
    }

    private bool IsArrowPickupCandidate(ArrowInfo a)
    {
      return a.state == ArrowStates.Stuck || a.state == ArrowStates.LayingOnGround || a.state == ArrowStates.Buried;
    }

    private Point ChooseGoal(Point start)
    {
      if (playerInfo.NbArrows <= 0)
      {
        var target = arrows
          .Where(IsArrowPickupCandidate)
          .OrderBy(a => Math.Abs(a.X - start.X) + Math.Abs(a.Y - start.Y))
          .FirstOrDefault();

        if (target != null)
        {
          var gx = target.X;
          var gy = target.Y;
          // Vérifier que la case est walkable ET non dangereuse
          if (IsCellWalkable(gx, gy) && !IsDangerous(gx, gy))
            return new Point(gx, gy);
          var candidates = new List<Point>
         {
           new Point(gx + 1, gy),
           new Point(gx - 1, gy),
           new Point(gx, gy + 1),
           new Point(gx, gy - 1)
         };
          var best = candidates
            .Where(p => p.X >= 0 && p.Y >= 0 && p.X < levelWidth && p.Y < levelHeight
                     && IsCellWalkable(p.X, p.Y) && !IsDangerous(p.X, p.Y))
            .OrderBy(p => Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y))
            .FirstOrDefault();
          if (!best.Equals(default(Point)))
            return best;
        }
      }
      // Vérifier que la position de l'ennemi n'est pas dans une zone dangereuse
      Point enemyGoal = new Point(enemyInfo.X, enemyInfo.Y);
      if (IsDangerous(enemyGoal.X, enemyGoal.Y))
      {
        // Chercher une position proche de l'ennemi qui n'est pas dangereuse
        var safeCandidates = new List<Point>
        {
          new Point(enemyGoal.X + 1, enemyGoal.Y),
          new Point(enemyGoal.X - 1, enemyGoal.Y),
          new Point(enemyGoal.X, enemyGoal.Y + 1),
          new Point(enemyGoal.X, enemyGoal.Y - 1)
        };
        var safeGoal = safeCandidates
          .Where(p => p.X >= 0 && p.Y >= 0 && p.X < levelWidth && p.Y < levelHeight
                   && IsCellWalkable(p.X, p.Y) && !IsDangerous(p.X, p.Y))
          .OrderBy(p => Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y))
          .FirstOrDefault();
        if (!safeGoal.Equals(default(Point)))
          return safeGoal;
      }
      return enemyGoal;
    }


  }

  internal class Node
  {
    public Point Position;      // position de la case
    public float G;             // coût depuis le départ
    public float H;             // heuristique vers le but
    public float F => G + H;    // coût total
    public Node Parent;         // pour reconstruire le chemin
    public int PhaseIndex;      // index de phase si mouvement multi-phase
    public string MoveName; // 🔥 Nom du mouvement utilisé pour arriver ici
    public Node(Point position, float g, float h, Node parent = null, int phaseIndex = 0)
    {
      this.Position = position;
      this.G = g;
      this.H = h;
      this.Parent = parent;
      this.PhaseIndex = phaseIndex;
    }
  }
}
