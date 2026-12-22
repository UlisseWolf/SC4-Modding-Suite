using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Builds and compares TGIs taking every value literally, zero included. csDBPF gives zero
/// two special meanings that lose data in an editor (both checked against csDBPF.dll):
///
/// <list type="bullet">
/// <item><description>its <c>TGI(uint, uint, uint)</c> constructor replaces a zero Group or
/// Instance with a random value. The string constructor keeps zero, so it is used whenever a
/// zero must stay zero - e.g. the 0x00000000 instance of a station pack's song
/// list.</description></item>
/// <item><description><c>TGI.Matches</c> treats every zero in its argument as "any value".
/// UI entries have Type 0, so looking one up that way can find - and then replace or
/// remove - an unrelated entry that only shares its Group and Instance.</description></item>
/// </list>
/// </summary>
public static class TgiFactory
{
    public static TGI Exact(uint type, uint group, uint instance) =>
        group != 0 && instance != 0
            ? new TGI(type, group, instance)
            : new TGI($"0x{type:X8}, 0x{group:X8}, 0x{instance:X8}");

    /// <summary>True only if Type, Group and Instance are all equal.</summary>
    public static bool IsExactly(this TGI tgi, TGI other) =>
        tgi.TypeID == other.TypeID && tgi.GroupID == other.GroupID && tgi.InstanceID == other.InstanceID;
}
