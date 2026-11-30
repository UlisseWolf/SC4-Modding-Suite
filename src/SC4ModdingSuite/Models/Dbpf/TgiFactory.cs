using csDBPF;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Builds a TGI with exactly the given values. csDBPF's <c>TGI(uint, uint, uint)</c>
/// constructor replaces a zero Group or Instance with a random value; the string
/// constructor keeps zero (checked against csDBPF.dll), so it is used whenever a
/// zero value must stay zero - e.g. the 0x00000000 instance of a station pack's
/// song list, logo and station name.
/// </summary>
public static class TgiFactory
{
    public static TGI Exact(uint type, uint group, uint instance) =>
        group != 0 && instance != 0
            ? new TGI(type, group, instance)
            : new TGI($"0x{type:X8}, 0x{group:X8}, 0x{instance:X8}");
}
