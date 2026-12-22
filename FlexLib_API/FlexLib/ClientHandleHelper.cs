// ****************************************************************************
///*!	\file ClientHandleHelper.cs
// *	\brief Renders and compares the handles the radio assigns to clients
// *
// *	\copyright	Copyright 2026 FlexRadio Systems.  All Rights Reserved.
// *				Unauthorized use, duplication or distribution of this software is
// *				strictly prohibited by law.
// *
// *	\date 2026-09-14
// *	\author Eric Wachsmann, KE5DTO
// */
// ****************************************************************************

using System;
using System.Globalization;

namespace Flex.Smoothlake.FlexLib;

/// <summary>
/// Renders and compares the 32-bit handles that the radio assigns to clients,
/// amplifiers and tuners.
/// </summary>
internal static class ClientHandleHelper
{
    /// <summary>
    /// Renders a handle the way the radio does in its status messages -- "0x"
    /// followed by eight uppercase hex digits.  This is also the only form that
    /// the radio's handle-taking commands parse back correctly.
    /// </summary>
    /// <param name="handle">The handle to render</param>
    /// <returns>The handle as "0xNNNNNNNN"</returns>
    internal static string ToStatusString(uint handle)
    {
        return "0x" + handle.ToString("X8");
    }

    /// <summary>
    /// Parses a handle in any of the widths that the radio emits -- with or
    /// without the "0x" prefix, zero padded or not.  Handles are always hex, so
    /// unlike StringHelper.TryParseInteger this never falls back to a decimal
    /// parse for an unprefixed value.
    /// </summary>
    /// <param name="s">The string to parse</param>
    /// <param name="handle">The resulting handle</param>
    /// <returns>Whether it was parsed correctly</returns>
    internal static bool TryParse(string s, out uint handle)
    {
        handle = 0;

        if (string.IsNullOrWhiteSpace(s)) return false;

        string digits = s.Trim();
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            digits = digits.Substring("0x".Length);

        return uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out handle);
    }

    /// <summary>
    /// Compares two handle strings by value so that a difference in width or in
    /// the "0x" prefix cannot cause a miss.  Falls back to an ordinal compare
    /// when either side is not a handle.
    /// </summary>
    /// <param name="a">The first handle string</param>
    /// <param name="b">The second handle string</param>
    /// <returns>Whether the two strings name the same handle</returns>
    internal static bool Matches(string a, string b)
    {
        if (TryParse(a, out uint handle_a) && TryParse(b, out uint handle_b))
            return handle_a == handle_b;

        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
