namespace Parlotype.Core.LlamaServer;

/// <summary>
/// Chooses a <c>llama-server</c> build without asking the user, for features
/// that set the server up on their behalf (speech cleanup, ADR-073).
/// </summary>
public static class LlamaServerVariantPicker
{
    /// <summary>
    /// Returns the build of the release upstream currently names that starts on
    /// every machine of this kind, or, when the catalog marks no release or that
    /// release has no such build, the newest one that does. Null when the
    /// catalog offers none at all.
    /// </summary>
    /// <remarks>
    /// The released build first (ADR-074): an install the user did not choose
    /// should be the build upstream designated, the same for everyone until the
    /// next release, not whichever build was pushed in the last hour.
    /// <para>
    /// A build that needs no guessing, on purpose. Everywhere but Apple Silicon
    /// that is the CPU build: the models these features run are small enough
    /// for a laptop CPU, a CPU build is a few tens of megabytes with no driver
    /// or runtime to match, and it starts on every machine. Picking a GPU build
    /// automatically would mean guessing the vendor and the CUDA version, and a
    /// wrong guess fails at launch. Someone who wants GPU inference installs
    /// that build from the llama.cpp server page.
    /// </para>
    /// <para>
    /// On Apple Silicon upstream publishes no build it calls CPU: the ordinary
    /// macOS arm64 build is the Metal one, and Metal is part of every such Mac,
    /// so there is nothing to guess there either (ADR-079). It is taken only
    /// when a release has no CPU build, which is never the case on Windows,
    /// Linux or an Intel Mac. The catalog is already filtered to this OS and
    /// architecture.
    /// </para>
    /// </remarks>
    public static LlamaServerVariant? PickAutomaticVariant(IReadOnlyList<LlamaServerReleaseGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        var released = groups.FirstOrDefault(g => g.ReleaseVersion is not null);
        if (released is not null && AutomaticVariantOf(released) is { } releasedBuild)
            return releasedBuild;

        foreach (var group in groups)
        {
            if (AutomaticVariantOf(group) is { } build)
                return build;
        }

        return null;
    }

    private static LlamaServerVariant? AutomaticVariantOf(LlamaServerReleaseGroup group) =>
        group.Variants.FirstOrDefault(v => v.Backend == LlamaServerBackend.Cpu)
        ?? group.Variants.FirstOrDefault(v => v is { Backend: LlamaServerBackend.Metal, Os: LlamaServerOs.MacOs });
}
