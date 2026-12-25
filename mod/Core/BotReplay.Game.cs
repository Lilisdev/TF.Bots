using System;
using System.Linq;
using System.Reflection;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>A recorded match being watched with TF.Replay alone: it gives the recorded buttons to the keyboard and the pads only, so a
/// bot left on its seat thought again. It plays the recorded ones too: what it did may have depended on how long its plans took.
/// Found by reflection: TF.Replay is optional.</summary>
internal static class BotReplay
{
    static bool sought;
    static Func<bool>? watching;
    static Func<int, InputState>? recorded;

    internal static bool Watching
    {
        get
        {
            if (!sought) { sought = true; Seek(); }
            return watching?.Invoke() == true;
        }
    }

    internal static InputState Recorded(int seat) => recorded!(seat);

    static void Seek()
    {
        try
        {
            var replay = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "TF.Replay.Domain");
            if (replay == null) return;
            var active = replay.GetType("TF.Replay.Domain.StandalonePlayback")?.GetProperty("IsActive", BindingFlags.Public | BindingFlags.Static)?.GetMethod;
            var seat = replay.GetType("TF.Replay.Domain.PlaybackInputs")?.GetMethod("ForSeat", [typeof(int)]);
            if (active == null || seat == null) { Console.WriteLine("[Hyperfold] bot: this TF.Replay does not tell the recorded buttons: a bot thinks again in its replays"); return; }
            recorded = seat.CreateDelegate<Func<int, InputState>>();
            watching = active.CreateDelegate<Func<bool>>();
        }
        catch (Exception e) { Console.WriteLine("[Hyperfold] bot: TF.Replay: " + e.Message); }
    }
}
