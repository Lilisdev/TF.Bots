#!/usr/bin/env python3
"""Breaks the core one line at a time, in a scratch copy: BotCore.Tests must fail each time, by a check of its own (a build error
or a crash does not count). Usage: mutate.py [command that runs dotnet, default: dotnet]; MUTANTS=text: only those of that file or check.
MINUTES=n: no new mutant after that long. A mutant plays only the groups of checks that hold its own; each group is first played unbroken, alone."""
import os
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
ONLY = os.environ.get('MUTANTS', '')
DOTNET = sys.argv[1:] or ['dotnet']
C = 'src/TfBotEngine/'
# file, line, replacement, the check that must fail (part of its text)
MUTANTS = [
    ('BotBoxes.cs', 'if (Count == source.Length) {', 'if (Count == 16) return; if (Count == source.Length) {', '40 blocks'),
    ('BotBoxes.cs', 'for (int sx = -1; sx <= 1; sx++)', 'for (int sx = 0; sx <= 0; sx++)', 'across the right border'),
    ('BotWorld.cs', 'if (blocked && MoverBox(x, y, x + 0.01f, y + 0.01f, T)) return true;', '', 'an arrow stops on a block'),
    ('BotMotion.cs', 'pos = from + (to - from) * CubeIn(lerp);', 'pos = from + (to - from) * lerp;', 'crusher: slow'),
    ('BotMotion.cs', 'float t = !up ? 20f * MathF.Cbrt(done)', 'float t = !up ? 20f * done', 'its time read'),
    ('BotMotion.cs', 'ground ? 0.2f : 0.02f', '0.02f', 'on the ground slides and stops'),
    ('BotMotion.cs', 'at.X + speed.X + 4f, at.Y + 8f)) speed.X = 0f; else ', 'at.X + speed.X + 4f, at.Y + 8f)) { } ', 'against a wall'),
    ('BotHazards.cs', 'y1 - a.Speed.Y - head <= 6f', 'y1 - a.Speed.Y - head <= -60f', 'who lands on it kills it'),
    ('BotGhost.cs', 'far[n] = far[c] + 1', 'far[n] = 1', 'flies round a wall'),
    ('BotSim.cs', 'a.Floors > 0 || a.Floors == 0 && (floor', '(floor', 'no floor slips, every floor slips'),
    ('BotSim.cs', 'a.AirJump = 1; a.Grace = 0;', 'a.Grace = 0;', 'one more jump in the air, one only'),
    ('BotSpecials.cs', 'if (w.SeekTurn > 1f) turn = turn.Twice();', '', 'super seeking ones turn twice'),
    ('BotSpecials.cs', 'drill = w.DrillsOn ? 0 : 2;', 'drill = 2;', 'an endless drill goes through'),
    ('BotSim.cs', 'if (a.Clumsy && a.Arrows > 0) a.Arrows--;', '', "a clumsy archer's dodge drops"),
    ('BotSim.cs', 'if (a.FarDodge) a.Speed *= FarMult; else if', 'if', 'a dodge that goes further'),
    ('BotSim.cs', 'MaxRun - a.Arrows / 2 * 0.25f', 'MaxRun', 'arrows weigh'),
    ('BotMotion.cs', 'angle = dir > 0 ?', 'angle = dir < 0 ?', 'spikeball: from the top'),
    ('BotHazards.cs', 'if (what == HazardKind.Explosive || !a.Dodging) return true;', 'if (!a.Dodging) return true;', 'an exploding ball'),
    ('BotHazards.cs', 'if (Spares(m, seat)) continue;', '', 'spares one seat'),
    ('BotHazards.cs', 'if (what == HazardKind.FallingOrb && a.Pos.Y <= Boxes.Top(m, t) + 6f) continue;', '', 'and not from below'),
    ('BotHazards.cs', 'if (o < 64) met.Dropped |= 1ul << o;', '', 'throws the archer up once'),
    ('BotSim.cs', 'a.Speed.Y = a.Pad ? PadJumpSpeed : JumpSpeed;', 'a.Speed.Y = JumpSpeed;', 'a jump pad throws higher'),
    ('BotSim.cs', 'if (a.Speed.Y < 0f) return;\n        a.Speed.Y = input.Jump', 'return;\n        a.Speed.Y = input.Jump', 'hot coals'),
    ('BotSim.cs', 'a.Slip = a.Floors > 0 || a.Floors == 0 && (floor & BotWorld.Floor.Ice) != 0 ? 1f : 0f;', 'a.Slip = 0f;', 'ice:'),
    ('BotSearch.cs', 'if (dangers) { pairFrames++;', 'if (false) { pairFrames++;', 'the search: a ball arrives'),
    ('BotSearch.cs', 'Hazards.Clear(); Seat = -1;', 'Seat = -1;', 'forgets the last level'),
    ('BotSearch.cs', 'Hazards.Clear(); Seat = -1;', 'Hazards.Clear();', 'forgets whose seat'),
    ('BotSearch.cs', 'if (met.BlastAt > 0 &&', 'if (false &&', 'jumping into an exploding orb'),
    ('BotSearch.cs', 'if (foeCount >= MaxFoes) return;', '', 'a plan for every shipped search bot'),
    ('BotSearch.cs', 'if (arrowCount >= MaxArrows) return -1;', '', 'a plan for every shipped search bot'),
    ('BotSearch.cs', 'if (brambleCount >= MaxBrambles || from >= H) return;', '', 'a plan for every shipped search bot'),
    ('BotSearch.cs', 'if (pickupCount >= MaxPickups) return;', '', 'a plan for every shipped search bot'),
    ('BotPaths.cs', 'for (int k = 0; k < H; k++)\n        {\n            int yy = y + k;', 'for (int k = 0; k < H; k++)\n        {\n            int yy = y + k; if (yy > 40) throw new System.InvalidOperationException("no floor");', 'travel times are made'),
    ('NeuralBrain.cs', 'if (FoeCount < MaxFoes) Foes', 'Foes', 'the policy network gives buttons'),
    ('NeuralGuard.cs', 'hands.Aim is { } aim) i.Aim = aim;', 'hands.Aim is { } aim) i.Aim = -aim;', 'goes where it aims'),
    ('NeuralGuard.cs', ' || own == 0 && hands.Held > 0 && choice[4] == 1', '', 'the dodge is pressed anew'),
    ('NeuralGuard.cs', 'own < hands.Held || ', '', 'still held is not a new dodge'),
    ('BotPlatform.cs', 'if (ready || frame == lookedAt) return ready;', 'if (ready) return ready;', 'in the next one only'),
    ('BotPlatform.cs', 'lookedAt = frame; Make();', 'lookedAt = frame;', 'made at the next look'),
    ('EchoHabits.cs', 'if (hit == Never) return;', 'return;', 'an arrow that hits in 5 frames'),
    ('EchoHabits.cs', 't < Math.Max(fly.Length > 0 ? arrows : 0, head)', 't < 30', 'one still far is not'),
    ('EchoHabits.cs', 'if (me.Dodging && choice[4] == 1) { c[4] = 0;', 'if (me.Dodging && choice[4] == 1) {', 'not cut short'),
    ('EchoHabits.cs', 'for (int k = 0; k < 18; k++)', 'for (int k = 0; k < 0; k++)', 'no dodge ready'),
    ('EchoHabits.cs', 'if (BotSim.Stomps(foe.Pos, foe.Speed.Y, me.Pos, me.Speed.Y)) hit = t + 1;', '', 'land on its head'),
    ('EchoHabits.cs', 'logits[12 + way], keep', '-logits[12 + way], keep', 'the way the network likes'),
    ('EchoHabits.cs', 'if (best > 0) choice[5] = best;', '', 'goes the way that hits'),
    ('EchoHabits.cs', 'if (Strikes(s, choice[5], last) <= last) return;', '', 'is left alone'),
    ('EchoHabits.cs', 'if (!a.Flying) break;', '', 'no shot through a wall'),
    ('EchoMind.cs', 'if (Habits.Any) Habits', 'if (false) Habits', 'above its network'),
    ('BotTriggers.cs', 'return !Hurts(w, blasts, friends);', 'return true;', 'not with the bot beside them'),
    ('BotTriggers.cs', ' || BotBlast.Pushes(w, blast, next, false, a.Ducking)', '', 'rushing into the blast'),
    ('BotTriggers.cs', ' && BotBlast.Kills(w, blast, next, false, a.Ducking)', '', 'already leaving'),
    ('BotDanger.cs', 'w.T = t;\n                // A seeking', '// A seeking', 'for the second arrow too'),
    ('BotDanger.cs', '        w.T = t + 1;\n    }', '    }', 'carries the archer over'),
    ('EchoMind.cs', 'draw ??= new Random(seed)', 'draw = new Random(seed)', 'draws of its own'),
    ('EchoMind.cs', 'x[i] = Math.Clamp(x[i], -8f, 8f);', 'x[i] = 1f / x[i] - 1f / x[i];', 'ECHO gives buttons'),
    ('NeuralGuard.cs', 'choice[..NeuralBrain.Heads].CopyTo(keep)', 'choice.CopyTo(keep)', 'ECHO gives buttons'),
    ('EchoHands.cs', '        undrawn = 0; return false;\n    }', '        return true;\n    }', 'lost in a dodge is let go'),
    ('EchoHands.cs', ' || aiming)', ')', 'a drawn bow stays drawn'),
    ('EchoHands.cs', 'again = chosen && left > 0;', 'again = false;', 'cuts the first short'),
    ('BotRoutes.cs', 'if (t < BotBoxes.Horizon - 1) BotDanger.Ride(world, ref a, t);', '', 'a lift takes'),
    ('BotRoutes.cs', 'var world = live ?? this.world;', 'var world = this.world;', 'a lift takes'),
    ('BotRoutes.cs', '        world.T = keep;\n        return Scripts.Length;', '        return Scripts.Length;', 'the frame is put back'),
    ('BotRoutes.cs', 'if (live != null && live.ShutTiles(shut))', 'if (false)', 'behind a shut gate'),
    ('BotRoutes.cs', ' && !Meets(crossed[a * n + b]!, shut)', '', 'shut before it'),
    ('BotRoutes.cs', ' && Clear(c, by[k], table[k], shut)', '', 'shut before it'),
    ('BotRoutes.cs', 'mine[y] = Reversed(theirs[y])', 'mine[y] = theirs[y]', 'right half, open behind'),
    ('BotRoutes.cs', 'if (mirror) p.X = BotWorld.Width - p.X;', '', 'the right half'),
    ('BotWorld.cs', 'movers.SourceOf(m) == Yielding || ', '', 'no shut gate'),
    ('BotWorld.cs', ' || l != movers.Left(m, last - 1) || t != movers.Top(m, last - 1)', '', 'still moving'),
    ('BotRace.cs', 'if (foeFrames.Length < 2) return (takes, pair);', 'return (takes, pair);', 'a quarter each'),
    ('BotRace.cs', 'takes * Math.Min(1f, first / Math.Max(1e-6f, pair))', 'takes', 'takes its share'),
    ('BotRace.cs', 'if (first < least)', 'if (rival < 0)', 'race: the enemy that gets there first'),
    ('BotDanger.cs', '>= 0) a.Pos += carried;', '>= 0) { }', 'carries the archer over'),
    ('BotDanger.cs', 'd.ShotIn = Math.Min(d.ShotIn, o.ShotIn); ', '', 'second enemy'),
    ('BotBlast.cs', '(int)(tip.X - heading.X / l * backPx)', '(float)Math.Floor(tip.X - heading.X / l * backPx)', 'past the top or left edge'),
    ('BotBlast.cs', '(int)(tip.Y - heading.Y / l * backPx)', '(float)Math.Floor(tip.Y - heading.Y / l * backPx)', 'past the top or left edge'),
    ('BotCost.cs', 'if (Usual <= Limit) Slow = false;', 'if (count >= Enough && Usual <= Limit) Slow = false;', 'known at once'),
    ('BotCost.cs', ' && now - began >= SettleMs', '', 'starts slowly'),
    ('BotCost.cs', 'count >= Enough && ', '', 'too few decisions'),
    ('BotCost.cs', 'Usual = sorted[Few / 2];', 'Usual = sorted[Few - 1];', 'one long decision'),
    ('BotCost.cs', 'if (Slow != null) return;', '', 'said once'),
    ('BotCost.cs', 'search.Run(false, false, null, 0, null);', '', 'can be tried'),
    ('NeuralGuard.cs', 'if (best >= H) return false;', 'return false;', 'TRACE among moving balls'),
    ('NeuralGuard.cs', 'if (lives <= best) continue;', 'if (lives >= best) continue;', 'TRACE among moving balls'),
    ('NeuralGuard.cs', 'if (NeuralMask.Masked(mask, 2, c[2]) || NeuralMask.Masked(mask, 4, c[4])) continue;', '', 'a masked button stays unpressed'),
    ('NeuralGuard.cs', 'c[3] = choice[3];', 'c[3] = 0;', 'never the shot'),
    ('NeuralGuard.cs', 't, s.Seat, i.MoveX', 't, -1, i.MoveX', 'spares this seat'),
    ('NeuralGuard.cs', 'own < 0 ? s.Pending[t] : ', '', 'buttons 6 frames late'),
    ('NeuralGuard.cs', 'n < Next.Length && best < H && steps < MaxSteps', 'n < Next.Length && best < H', 'its work stops at the cap'),
    ('NeuralGuard.cs', 'if (Same(tried[k], trunk)) return -1;', 'if (tried[k].T == trunk.T) return -1;', 'TRACE among moving balls'),
    ('NeuralGuard.cs', 'while (waits > 1 && still.Dies <= pending + repeat + (waits - 1) * apart) waits--;', '', 'shared frames change no decision'),
    ('NeuralGuard.cs', 's.Body ?? s.Me', 's.Me', 'the archer with its walls'),
    ('NeuralGuard.cs', 'var run = at[w];', 'var run = still;', 'silent while the next decision'),
    ('BotFrames.cs', 'since = Math.Max(0f, since - 1f);', 'since = 0f;', 'on a 144 Hz screen'),
    ('BotFrames.cs', 'if (step >= 1f - Slack) { since = 0f; return true; }', '', 'nothing piles up'),
    ('BotFrames.cs', 'if (since < 1f - Slack)', 'if (since < 1f)', 'a little short of a frame'),
    ('BotLoot.cs', 'LootKind.Shield => !shield, ', '', 'a second shield'),
    ('BotLoot.cs', 'LootKind.Wings => !wings, ', '', 'second wings'),
    ('BotLoot.cs', 'LootKind.Boots => !boots, ', '', 'second boots'),
    ('BotLoot.cs', 'LootKind.Arrows => room, ', '', 'arrows want room'),
    ('BotLoot.cs', '=> !lit, ', '=> true, ', 'a lit bomb arrow'),
    ('BotLoot.cs', 'ArrowKind.Bramble => !used, ', '', 'among its brambles'),
    ('BotLoot.cs', 'ArrowKind.Trigger => !armed, ', '', 'still armed'),
    ('BotFuses.cs', 't >= f.From && t <= f.To && ', '', 'around its frame only'),
    ('BotFuses.cs', 'Super = super });', 'Super = false });', 'blast is a cross'),
    ('BotFuses.cs', 'if (w.SolidAt(to.X, to.Y)) return false;', '', 'where a monster blows up'),
    ('BotFuses.cs', 'z.Radius - MathF.Sqrt(dx * dx + dy * dy)', 'z.Radius', 'pushed away'),
    ('BotBeams.cs', 'if (t < b.From) continue;', '', 'its time has come'),
    ('BotBeams.cs', 'if (s < 0 || s > RootOut || ', 'if (s > RootOut || ', 'until it is back'),
    ('BotBeams.cs', 's > RootOut || ', '', 'until it is back'),
    ('BotBeams.cs', '24f + 116f * (1f - left * left * left)', '140f', 'a tentacle grows'),
    ('BotBeams.cs', ' || Math.Abs(archer.X - r.X) >= 6f + 4f + 2f', '', 'beside a tentacle'),
    ('BotBeams.cs', 'if (b.Both || ', 'if (true || ', 'leaves the other alone'),
    ('BotBeams.cs', 'float top = ducking ? 2f : -6f', 'float top = -6f', 'over a ducking archer'),
    ('BotBeams.cs', ' % (2f * MathF.PI);', ';', 'turned round more than once'),
    ('BotLives.cs', 'return left > 1;', 'return true;', 'never the last one'),
    ('BotLives.cs', 'if (!may) return false;', '', 'before the game allows it'),
    ('BotFuses.cs', 't < f.Safe || ', '', 'on who it touches, once it can'),
    ('BotFuses.cs', 'Math.Clamp(d, -turn, turn)', '0f', 'a missile turns toward'),
    ('BotFuses.cs', 'if (n < slides)', 'if (false)', 'a young missile slides'),
    ('BotFuses.cs', 'left = ReaperWait', 'left = 0', "the Reaper's bomb goes off"),
    ('BotLoot.cs', '(unpacking ? BombFuse : 0)', '0', '30 frames to come out'),
    ('BotHazards.cs', 'k >= frame - 1 ? blastAt', 'true ? blastAt', 'a bomb kills who is near when'),
    ('BotSpecials.cs', 'HomeTurn = new(MathF.PI / 90f)', 'HomeTurn = new(0f)', 'a Normal arrow turns 2 degrees'),
    ('BotWorld.cs', '&& (there == to || CellsClear(there - d, there))', '', 'across the border too'),
    ('BotWorld.cs', 'if (rest >= 0.5f) { side += step; rest -= 1f; }', 'if (rest >= 1f) { side += step; rest -= 1f; }', 'sight is rounded to cells'),
    ('BotSim.cs', 'w.SolidAt(nx, ny) || speed.Y > 0f && !w.AsLearnt && w.ThruUnder(nx, pos.Y, speed.Y)', 'w.SolidAt(nx, ny)', 'stopped by a jump-through'),
    ('BotSpecials.cs', 'Solid(w, next) || v.Y > 0f && w.ThruUnder(next.X, pos.Y, v.Y)', 'Solid(w, next)', 'stopped by a jump-through'),
    ('BotSpecials.cs', 'Solid(w, ny) || speed.Y > 0f && w.ThruUnder(nx.X, nx.Y, speed.Y)', 'Solid(w, ny)', 'a laser bounces on a jump-through'),
    ('BotSpecials.cs', 'nx = UpTo(w, pos, speed.X, true);', 'nx = pos;', 'a laser goes up to the wall'),
    ('BotSpecials.cs', 'float edge = one < 0f ? 1f : 0f;', 'float edge = 0f;', 'a laser goes up to the wall'),
    ('BotSpecials.cs', 'targets, HomeRadius, HomeCone, LaserTurn, 5f)', 'targets, HomeRadius, HomeCone, HomeTurn, 5f)', 'a laser turns 1 degree'),
    ('BotSpecials.cs', 'if (c < cosCone || ', 'if (', 'more than 40 degrees off'),
    ('BotSpecials.cs', '|| (!through && !Finds(w, pos, t, d, dist))) continue;', ') continue;', 'toward one behind a wall'),
    ('BotWorld.cs', '<= (int)Math.Floor(y / Cell)) && ThruCrossed(x, x + 1f,', '<= (int)Math.Floor(y / Cell)) && false && ThruCrossed(x, x + 1f,', 'below a jump-through'),
    ('BotSpecials.cs', '|| !Finds(w, pos, t, d, dist) || !Fits(w, pos, d, dist)) continue;\n            speed = d', ') continue;\n            speed = d', 'toward one it does not see'),
    ('BotSpecials.cs', 'drill = 1; speed *= DrillStart;', 'drill = 1;', 'a drill goes slowly'),
    ('BotSearch.cs', 'if (!Homing || !Reaches(k, counter, who, kind)) return;', 'return;', 'an arrow that homes kills'),
    ('BotSearch.cs', 'best = far; to = d / l;', '', 'goes straight at it'),
    ('BotSearch.cs', 'if (!PrismKills && (prismArrows', 'if ((prismArrows', 'prism: it kills'),
    ('BotSearch.cs', 'if (PrismKills && (prismArrows & (1u << k)) != 0) BotSim.Cage(ref a); else ', '', 'prism: who catches it'),
    ('BotSim.cs', 'if (a.CageLeft > 0) Caged(ref a);', '', 'does not leave the cage'),
    ('BotSim.cs', 'a.CageLeft--;', '', 'until it breaks'),
    ('BotSearch.cs', 'score -= P.WastedShot * (1f - Drags);', 'score -= P.WastedShot;', 'gains on the other moves'),
    ('BotSearch.cs', '(frames - DragsFrom) / (DragsFully - DragsFrom)', 'frames / DragsFully', 'once the miasma is gone'),
    ('BotSim.cs', 'if (a.Boots) run *= BootsRun;', '', 'speed boots'),
    ('BotSim.cs', 'a.Wings && input.Jump && vy >= GlideFrom ? GlideFall : MaxFall', 'MaxFall', 'JUMP held glides'),
    ('BotSim.cs', 'a.Speed.Y = FlapSpeed; a.CanVarJump = true; a.Flap = 1f;', '', 'is a flap'),
    ('BotSim.cs', 'if (a.Speed.Y > 0f && !w.AsLearnt) a.Speed.X *= 1f - LandLoss * a.Speed.Y / MaxFall;', '', 'landing: a full fall'),
    ('BotSim.cs', 'if (a.Held > 0) a.Held--; else Move', 'Move', 'hangs there 10 frames'),
    ('BotSim.cs', 'if (walls != null && !a.Wings && moveX', 'if (walls != null && moveX', 'no sliding down'),
    ('BotHazards.cs', 'if (frame >= BotBoxes.Horizon) return;', '', 'later than the bots look'),
    ('BotSearch.cs', 'if (was && ((live >> k & 1u) == 0 || sharedEnd[k] == t || !Same(seekCur[k], shared[k * (H + 1) + t + 1]))) common &= ~(1u << k);', '', 'flown once for all runs'),
    ('BotSearch.cs', 'if (seekShared != 0 && sharedFor != selfBit) ShareFlights(selfBit, seekLive);', 'if (seekShared != 0 && sharedFor == 0) ShareFlights(selfBit, seekLive);', 'flown once for all runs'),
    ('BotSearch.cs', 'SharesFlights && (isMe ? meFrozen : foeFrozen[foe]) <= 0 ?', 'SharesFlights ?', 'flown once for all runs'),
    ('BotSearch.cs', 'if (far > reach * reach + 1f) return false;', 'if (far > reach * reach * 0.9f) return false;', 'flown once for all runs'),
    ('BotSearch.cs', ' or ArrowKind.Feather || now.Drill == 1;', ' or ArrowKind.Feather;', 'flown once for all runs'),
    ('BotSearch.cs', 'ahead * ahead >= 0.58f * all', 'ahead * ahead >= 0.9f * all', 'flown once for all runs'),
    ('BotSearch.cs', 'ahead * ahead >= 0.74f * all) ||', 'ahead * ahead >= 0.95f * all) ||', 'flown once for all runs'),
    ('BotSearch.cs', 'aside * aside >= 0.82f * all', 'aside * aside >= 0.99f * all', 'flown once for all runs'),
    ('BotSearch.cs', 'var boxX = Vector128.Create(7.5f);', 'var boxX = Vector128.Create(4f);', 'four at a time'),
    ('BotSearch.cs', 'dy = Vector128.Min(dy, Vector128.Abs(h - dy));', '', 'four at a time'),
    ('BotSearch.cs', 'laneReach[k] = reach * reach + 2f;', 'laneReach[k] = reach * reach * 0.8f;', 'four at a time'),
    ('BotSearch.cs', '| (seekingArrows & ~seekShared);', ';', 'four at a time'),
    ('BotSearch.cs', 'world.T = t + moved;', 'world.T = t;', 'flown once for all runs'),
    ('BotSearch.cs', 'if (common) common = shooter.WayEnd', 'if (common) _ = shooter.WayEnd', 'flown once for all runs'),
    ('BotSearch.cs', 'run.WayTo = -1; run.ShotAt', 'run.ShotAt', 'flown once for all runs'),
    ('BotSearch.cs', 'sharedFor = 0; CandCount = 0;', 'CandCount = 0;', 'flown once for all runs'),
    ('BotSpecials.cs', 'kind == ArrowKind.Bolt ? BoltRadius : HomeRadius;', 'HomeRadius;', 'flown once for all runs'),
    ('BotSpecials.cs', ' || !Fits(w, pos, d, dist)', '', 'a gap too narrow'),
    ('BotSearch.cs', 'now.Counter <= 0f && kind is not', 'kind is not', 'flown once for all runs'),
    ('BotSearch.cs', ' or ArrowKind.Feather or ArrowKind.Drill);', ' or ArrowKind.Drill);', 'flown once for all runs'),
    ('BotWorld.cs', 'far = side + step * (int)((end - first) * slope + 0.51f)', 'far = side', 'an empty box of cells'),
    ('BotWorld.cs', '&& (!blocked || movers.Near(x0 - 1f, y0 - 1f, x1 + 1f, y1 + 1f) == 0)', '', 'nor block nor jump-through'),
    ('BotWorld.cs', 'x0 >= 0f && y0 >= 0f && x1 < Width && y1 < Height\n                && ', '', 'nor block nor jump-through'),
    ('BotSearch.cs', ' || !Same(kept.Self, self) || !Same(kept.From, seekCur[k])', ' || !Same(kept.From, seekCur[k])', 'flown once for all runs'),
    ('BotSearch.cs', ' || !Same(kept.From, seekCur[k])', '', 'flown once for all runs'),
    ('BotSearch.cs', ' || !Same(kept.Self, self) || !Same(kept.From, own)', ' || !Same(kept.From, own)', 'flown once for all runs'),
    ('BotSearch.cs', ' || !Same(kept.From, own)', '', 'flown once for all runs'),
    ('NeuralBrain.cs', 's.World.AsLearnt = true;', '', 'as when it learnt'),
    ('NeuralBrain.cs', 'new() { Homing = false };', 'new();', 'as when it learnt'),
    ('NeuralBrain.cs', 'a.Boots = a.Wings = false;', '', 'boots, wings'),
    ('BotSearch.cs', ' && scoreWho[slot] == who', '', 'given once a plan'),
    ('BotSearch.cs', 'int who = valueMeId * MaxCand + valueFoeId[k]', 'int who = valueFoeId[k]', 'given once a plan'),
    ('BotSearch.cs', 'int who = valueMeId * MaxCand + valueFoeId[k]', 'int who = valueMeId * MaxCand', 'given once a plan'),
    ('BotSearch.cs', ' && SameBits(pair.AsSpan(0, layout.PairSize), scorePair.AsSpan(slot * ValueFeatures.PairSize2, layout.PairSize))', '', 'given once a plan'),
    ('BotSearch.cs', 'scoreStamp[slot] == planStamp && ', '', 'given once a plan'),
    ('BotBoxes.cs', 'ulong bit = 1ul << Math.Min(Count, Last);', 'ulong bit = 1ul << Count;', 'the boxes near'),
    ('BotBoxes.cs', 'some &= ulong.MaxValue << from;', '', 'the boxes near'),
]


# check -> the groups that say it, learnt from the unbroken core (tests/BotCore.Tests: "groups", "only NAME...")
KNOWN = {}


def play(project, *args):
    run = subprocess.run([*DOTNET, 'run', '--project', str(project), '-c', 'Release', '--', *args], capture_output=True, text=True)
    if run.returncode == 75 and 'checks passed' not in run.stdout:
        raise SystemExit('not run: the machine refused (75), nothing proved')
    return run


def learn(project):
    names = next((l.split()[1:] for l in play(project, 'groups').stdout.splitlines() if l.startswith('groups ')), None)
    if not names:
        raise SystemExit('the unbroken core does not build')
    said = {}
    for name in names:
        run = play(project, 'only', name)
        if run.returncode or 'checks passed' not in run.stdout:
            raise SystemExit(f'unbroken, {name} fails: ' + run.stdout[-1500:] + run.stderr[-500:])
        said[name] = [l for l in run.stdout.splitlines() if l.startswith('ok ')]
    print(f'unchanged: {len(names)} groups, {sum(map(len, said.values()))} checks, all passed alone', flush=True)
    # A check nobody says as it is written here: every group.
    return {m[3]: [n for n in names if any(m[3] in l for l in said[n])] or names for m in MUTANTS}


def main():
    global MUTANTS
    start = time.time()
    MUTANTS = [m for m in MUTANTS if ONLY in m[0] + m[3]]
    survivors = 0
    with tempfile.TemporaryDirectory(prefix='botcore-mutants-') as tmp:
        copy = Path(tmp) / 'repo'
        for part in ('src/TfBotEngine', 'hyperfold-bots/bots', 'src/TfBot', 'tests/BotCore.Tests'):
            shutil.copytree(REPO / part, copy / part, ignore=shutil.ignore_patterns('bin', 'obj'))
        project = copy / 'tests/BotCore.Tests'
        if any(m[3] not in KNOWN for m in MUTANTS):
            KNOWN.update(learn(project))
        played = 0
        for name, before, after, check in MUTANTS:
            if time.time() - start > 60 * float(os.environ.get('MINUTES', 'inf')):
                break
            played += 1
            target = copy / C / name
            code = target.read_text()
            if before not in code:
                print(f'MISSING {name}: {before}', flush=True); survivors += 1; continue
            target.write_text(code.replace(before, after))
            run = play(project, 'only', *KNOWN[check])
            target.write_text(code)
            fails = [l for l in run.stdout.splitlines() if l.startswith('FAIL ')]
            caught = 'checks passed' in run.stdout and any(check in l for l in fails)
            survivors += not caught
            print(f'{"caught" if caught else "SURVIVED"} {name}: {after.strip() or "(removed) " + before[:60]}  [{len(fails)} failed]', flush=True)
    print(f'{played - survivors}/{played} caught' + (f', {len(MUTANTS) - played} not played' if played < len(MUTANTS) else ''))
    raise SystemExit(1 if survivors else 4 if played < len(MUTANTS) else 0)


if __name__ == '__main__':
    main()
