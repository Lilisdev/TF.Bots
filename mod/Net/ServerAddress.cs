using System;

namespace TF.Bots;

/// <summary>Where the TF.Bots server is, and the key its lists are signed with.</summary>
internal sealed record ServerAddress(Uri Url, string PublicKey)
{
    // No server is open yet (docs/adr/0011): with an empty address the mod never connects to anything.
    const string Address = "", Key = "";

    /// <summary>The published server, or for tests TFBOTS_SERVER and TFBOTS_SERVER_KEY: this machine only. Null: none.</summary>
    internal static ServerAddress? Current => Of(Environment.GetEnvironmentVariable("TFBOTS_SERVER"), Environment.GetEnvironmentVariable("TFBOTS_SERVER_KEY")) ?? (Address == "" ? null : new(new Uri(Address), Key));

    /// <summary>A test's server: refused anywhere but on this machine, so a variable cannot send matches elsewhere.</summary>
    internal static ServerAddress? Of(string? url, string? key) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.IsLoopback && u.Scheme is "http" or "https" && u.UserInfo == "" ? new(u, key ?? "") : null;
}
