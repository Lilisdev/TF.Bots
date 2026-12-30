using System;
using System.Reflection;
using FortRise;

namespace TF.HyperfoldBotLeague;

/// <summary>TF.EX lists every loaded mod that has a DLL as "non-cosmetic, can desync netplay"
/// (ModCollections.GetDesyncRiskMods), unless it is TF.EX's own or it registered state events with
/// TF.State (its RegisterVariantStateEvents, through the MonoMod interop export "TF.State.API").
/// This mod does nothing in an online match, so it declares an empty state:
/// saved as nothing, loaded as nothing. Nothing is skipped in TF.EX's check: the mod is simply
/// known to TF.State, as any mod that takes care of its own state.</summary>
internal static class NetplayDeclaration
{
    static readonly byte[] Empty = Array.Empty<byte>();

    /// <summary>Declares <paramref name="module"/> to TF.State; false if TF.State is not loaded.</summary>
    public static bool Declare(Mod module, Action<string>? log = null)
    {
        try
        {
            Type? exports = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                exports = assembly.GetType("TF.State.Core.Api.ModExports", false);
                if (exports != null) break;
            }
            MethodInfo? register = exports?.GetMethod("RegisterVariantStateEvents", BindingFlags.Public | BindingFlags.Static);
            if (register == null) { log?.Invoke("TF.State not loaded: nothing to declare"); return false; }
            Func<byte[]> save = () => Empty;
            Action<byte[]> load = _ => { };
            register.Invoke(null, new object[] { module, "none", save, load });
            return true;
        }
        catch (Exception e)
        {
            log?.Invoke("TF.State declaration failed: " + (e.InnerException ?? e).Message);
            return false;
        }
    }
}
