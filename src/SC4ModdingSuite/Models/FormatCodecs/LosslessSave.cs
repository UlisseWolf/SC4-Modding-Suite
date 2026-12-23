using System;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Whether an entry survives a SAVE from its grid. If decoding it and encoding it again
/// without any change already gives different bytes, it holds something the codec can't keep
/// (trailing data, a LEV row with fewer cells than the others...), and the grid must be
/// read-only: SAVE would lose or move it.
/// </summary>
public static class LosslessSave
{
    public static bool IsPossible(byte[] original, McoCodec.McoData decoded) => Same(original, McoCodec.Encode(decoded));

    public static bool IsPossible(byte[] original, LdCodec.LdData decoded) => Same(original, LdCodec.Encode(decoded));

    public static bool IsPossible(byte[] original, LevCodec.LevData decoded) => Same(original, LevCodec.Encode(decoded));

    private static bool Same(byte[] original, byte[] encoded) => original.AsSpan().SequenceEqual(encoded);
}
