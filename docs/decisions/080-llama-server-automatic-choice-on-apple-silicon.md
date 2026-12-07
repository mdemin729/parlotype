---
status: accepted
date: 2026-12-06
amends: [026, 073, 074]
---

# 080. The automatic llama-server build on Apple Silicon, and selecting a first install

## Context

The first hands-on run of the Apple Silicon build ([ADR-079](079-macos-support.md)) found
that neither feature that needs `llama-server` could be set up there. The server itself was
not at fault: the upstream arm64 build starts, loads Gemma 4 E4B in 9 s and cleans a
sentence with S1-mini at about 200 tokens per second. Both failures were in how Parlotype
chooses a build.

**Speech cleanup could not be switched on.** Cleanup installs a server on the user's
behalf, and [ADR-073](073-speech-cleanup-s1-mini.md) made that the CPU build, because a
CPU build starts on every machine and a GPU build means guessing a vendor and a runtime
version. For macOS arm64, llama.cpp publishes two builds and calls neither CPU: the
ordinary one, which Parlotype classifies as Metal, and a KleidiAI one. The picker found no
CPU build in the catalog and setup ended in "setup failed" with nothing the user could do.

**Gemma 4 did not start after its server was installed.** Installing a build from the
llama.cpp server page did not select it ([ADR-026](026-managed-llama-server-install.md)
keeps installing and selecting as two steps, so that several builds can sit side by side).
With no selection and no manual folder ([ADR-066](066-drop-the-vestigial-llama-server-directory.md)),
the next recording failed with "No llama-server is configured. Install one from
Settings…", shown to a user who had just done that. This one is not specific to a Mac: it
is what a first install does on Windows too.

## Decision

**1. Where a release has no CPU build, the automatic choice is its macOS Metal build.**
`LlamaServerVariantPicker.PickAutomaticVariant` (renamed from `PickCpuVariant`) still
prefers CPU, and still prefers the release upstream names
([ADR-074](074-prefer-llama-cpp-release-build.md)). Metal is the fallback within a
release, and only for a macOS asset.

The reason ADR-073 gave for CPU was "nothing to guess", and that holds for Metal on Apple
Silicon: every such Mac has it, there is no driver and no runtime version, and it is the
build upstream itself treats as the default for the platform. KleidiAI is not chosen: it
is a CPU-kernel variant aimed at particular Arm cores, and a user who wants it can install
it from the server page.

**2. A build installed from the llama.cpp server page becomes the active one when the
current configuration has no server that could start.** "Could start" is the question the
recognizer itself asks: the executable exists in the active managed install, or otherwise
in the saved manual folder. That covers the first install on a machine, an install made
after the selected build was removed, and a manual folder with no server in it. A
configuration that works is left alone, a manual folder included, so installing a second
build still changes nothing until the user picks it. This is the rule speech cleanup
already follows when it selects a server: only ever away from a selection that cannot run.

## Consequences

- Speech cleanup and Gemma 4 can be set up on Apple Silicon without knowing what a
  backend is. On a Mac the server cleanup installs runs on the GPU; elsewhere it is CPU,
  as before. Windows, Linux and Intel Macs get the same build they got before this ADR,
  because their releases always have a CPU build.
- ADR-073's sentence that cleanup installs "a CPU build" is no longer true on Apple
  Silicon, and ADR-026's that an install is never selected by installing it is no longer
  true for a first install.
- A user who selected "manual" and never gave a folder, or gave one with no server in it,
  then installs a managed build, ends up on the managed build. They had no server that
  could start.
- No user-facing copy changes: the pages name the build by its backend, which is read
  from the install.
- Verified on an Apple M5, macOS 26.6, with llama.cpp b12774: the Metal build serves both
  models, and in the app speech cleanup switches on and Gemma 4 transcribes.
