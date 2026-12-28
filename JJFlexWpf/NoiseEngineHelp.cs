namespace JJFlexWpf;

/// <summary>
/// What a noise engine is and when to try it, in a sentence or two: one entry
/// per engine, read by Ctrl+F1 on the noise layer's key list and by Home's
/// Engine field (#1552, ruled by Noel 2026-12-27 10:46). One accessor, so no
/// two surfaces can come to describe one engine differently.
/// </summary>
internal static class NoiseEngineHelp
{
    /// <param name="engineId">The catalog id: "radio_nr", "rnnoise".</param>
    internal static string For(string engineId) => Radios.Lexicon.Get($"audio.noise_help.engine.{engineId}");

    /// <summary>What a group of engines has in common, or null for a group that is not one of the three.</summary>
    internal static string? ForGroup(string group) => group switch
    {
        "radio" => Radios.Lexicon.Get("audio.noise_help.group.radio.detail"),
        "spectral" => Radios.Lexicon.Get("audio.noise_help.group.spectral.detail"),
        "neural" => Radios.Lexicon.Get("audio.noise_help.group.neural.detail"),
        _ => null,
    };
}
