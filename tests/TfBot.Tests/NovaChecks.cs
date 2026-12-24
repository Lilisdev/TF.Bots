using System;
using TF.Bots.Core;

namespace TfBot.Tests;

/// <summary>Nova (mod/Core/Nova.cs) decides as the port it was moved from (Hyperfold's Bot.Arena, the
/// NOVA of the leaderboard): <see cref="Expected"/> are that port's digests over the same made-up matches (NovaScenes).
/// Upstream's own mod is not run here.</summary>
internal static class NovaChecks
{
    internal const int Matches = 12, Frames = 1500;

    static readonly ulong[] Expected = { 
        0x08e72cf151d2487dUL, 0xe24ab959ed963dd2UL, 0x923b1580ee9649c2UL, 0x691cf1eefc108a01UL, 0x4789e0552717a69eUL, 0x0a4652fff498882aUL,
        0xb41883153706140cUL, 0x0537f695b9af280bUL, 0x4111f81582728862UL, 0x0d09783c50817f13UL, 0x1283876380b90ed6UL, 0x6df32fd22d657ecaUL,
     };

    internal static (ulong digest, int shots, int dodges, int jumps) Play(int match)
    {
        var scene = new NovaScenes((ulong)(match + 1) * 7919, 1 + match % 3);
        var nova = new NovaLogic(match % 4);
        ulong h = 0xcbf29ce484222325UL; int shots = 0, dodges = 0, jumps = 0;
        for (int f = 0; f < Frames; f++)
        {
            if (f % 700 == 0) nova.RoundStart();
            var w = nova.world;
            for (int x = 0; x < 32; x++)
            {
                float cx = x * 10 + 5f; bool dead = scene.Miasma > 0f && (cx < scene.Miasma || cx >= 320f - scene.Miasma);
                for (int y = 0; y < 24; y++) { w.Solid[x, y] = scene.Solid[x, y]; w.Deadly[x, y] = dead; }
            }
            w.Arrows.Clear(); w.LooseArrows.Clear(); w.Enemies.Clear(); w.ArmedEnemies.Clear();
            foreach (var a in scene.Arrows)
                if (a.Flying || a.Lit) w.AddThreat(a.Kind, a.At, a.Flying ? a.Speed : Vector2.Zero);
                else if (NovaScenes.Collectible(a.Kind)) w.LooseArrows.Add(a.At);
            for (int e = 0; e < scene.Foes.Length; e++)
                if (scene.FoeAlive[e]) { w.Enemies.Add(scene.Foes[e]); if (scene.FoeArmed[e]) w.ArmedEnemies.Add(scene.Foes[e]); }
            var b = nova.Next(new NovaArcher(scene.Pos, scene.Speed, scene.Ground, scene.DodgeLeft > 0, scene.DodgeLeft, scene.DodgeLeft > 0 || scene.Cooling > 0, scene.Quiver));
            h = NovaScenes.Hash(h, b.MoveX, b.MoveY, b.Jump, b.Dodge, b.Shoot);
            if (b.Shoot) shots++; if (b.Dodge) dodges++; if (b.Jump) jumps++;
            scene.Next(b.MoveX, b.MoveY, b.Jump, b.Dodge, b.Shoot);
        }
        return (h, shots, dodges, jumps);
    }

    internal static void Run(Action<bool, string> check)
    {
        int same = 0, shots = 0, dodges = 0, jumps = 0;
        for (int m = 0; m < Matches; m++)
        {
            var (h, s, d, j) = Play(m);
            if (m < Expected.Length && h == Expected[m]) same++;
            shots += s; dodges += d; jumps += j;
        }
        check(same == Matches, $"Nova: {same} of {Matches} matches of {Frames} frames decided as the leaderboard's Nova ({shots} shots, {dodges} dodge and {jumps} jump frames)");
        check(shots > 50 && dodges > 50 && jumps > 500, "Nova: those matches make it shoot, dodge and jump");
    }
}
