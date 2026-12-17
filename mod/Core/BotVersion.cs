using System;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace TF.Bots.Core;

/// <summary>Versions of Hyperfold's own bots, shown next to their name in place of "P1"/"P2"
/// (user 11/12: "pour les bots le nom du modèle et sa version sur 6 caractères max").</summary>
internal static class BotVersion
{
    /// <summary>The search bot: the build commit's first 6 hex digits. The build passes it as
    /// -p:SourceRevisionId=$(git rev-parse HEAD), which the SDK appends to the assembly's
    /// informational version ("1.0.0+7947dd8…"); "dev" for a build without it.</summary>
    public static string BuildCommit()
    {
        string? info = typeof(BotVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        int plus = info?.IndexOf('+') ?? -1;
        string rev = plus >= 0 ? info!.Substring(plus + 1) : "";
        return rev.Length >= 6 && rev.Take(6).All(Uri.IsHexDigit) ? rev.Substring(0, 6).ToLowerInvariant() : "dev";
    }

    /// <summary>The neural bot: the first 6 hex digits of the SHA-256 of its embedded network
    /// (Bot/NeuralPolicy.bin), the same as `sha256sum NeuralPolicy.bin | cut -c1-6`.</summary>
    public static string NeuralNetHash()
    {
        using var s = typeof(BotVersion).Assembly.GetManifestResourceStream(NeuralNet.ResourceName);
        if (s == null) return "";
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(s)).Substring(0, 6).ToLowerInvariant();
    }
}
