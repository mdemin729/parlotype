namespace Parlotype.Core.Speech;

/// <summary>
/// Which engine an installation uses before the user has chosen one.
/// </summary>
/// <remarks>
/// Parakeet on every platform (ADR-042). Every reader of
/// <see cref="Settings.SettingsKeys.SpeechEngine"/> resolves an unset or
/// unparsable value through <see cref="Parse"/>, so the pipeline, the
/// recognizer factory and the settings pages cannot disagree about the default.
/// </remarks>
public static class SpeechEngineDefaults
{
    /// <summary>The engine used when none is stored.</summary>
    public const SpeechEngine Default = SpeechEngine.Parakeet;

    /// <summary>
    /// Reads a stored <see cref="Settings.SettingsKeys.SpeechEngine"/> value.
    /// Unset, blank and unparsable values all mean <see cref="Default"/>.
    /// </summary>
    public static SpeechEngine Parse(string? stored) =>
        Enum.TryParse<SpeechEngine>(stored, ignoreCase: true, out var parsed) ? parsed : Default;
}
