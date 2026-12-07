---
status: accepted
date: 2026-12-06
amends: [079]
---

# 081. macOS support is Apple Silicon only

## Context

[ADR-079](079-macos-support.md) made macOS a supported platform "for Intel and Apple
Silicon". It was written and checked on an Intel MacBook Pro that cannot run anything
newer than macOS 13.7, and that machine shaped part of the design: a second ONNX Runtime
(`LegacyOnnxRuntime`, Microsoft's 1.18.1) so that voice activity detection could load
below macOS 14.4, Whisper instead of Parakeet as the default engine there
(`SpeechEngineDefaults.IsParakeetAvailable`), a 13.0 deployment target for the Intel
bundle, and a publish rule to keep the fallback out of every other build.

Two things have changed since.

- The port now runs on Apple Silicon, where it has been used hands-on with every local
  engine and with speech cleanup ([ADR-080](080-llama-server-automatic-choice-on-apple-silicon.md)).
  The Intel build never got that far: its hands-on run stopped before the hotkey and the
  paste were seen working.
- The owner does not intend to support Intel Macs. Apple stopped selling them in 2023,
  and the Intel machine was only ever the one the port happened to be written on.

Keeping the Intel path would mean carrying a second native runtime, an OS-version branch
in the engine default, and a test matrix nobody will run.

## Decision

**On macOS, Parlotype supports Apple Silicon only, on macOS 15 or later.** The
Intel-specific parts of ADR-079 are removed:

- `LegacyOnnxRuntime`, the `Microsoft.ML.OnnxRuntime` package reference and the publish
  rule that filtered it. Silero VAD loads the ONNX Runtime sherpa-onnx ships, as on
  Windows.
- The OS-dependent engine default. `SpeechEngineDefaults.Default` is Parakeet on every
  platform, which restores [ADR-042](042-parakeet-default-language-ux.md) as written, and
  the test seam that pinned it (`PinnedDefault`) goes with it.
- The `x64` option of `scripts/build-macos-app.sh`. It builds an arm64 bundle with a
  macOS 15 deployment target and takes no architecture argument.

Everything else in ADR-079 stands: the P/Invoke platform layer, the permissions, the
defaults and wording that differ on a Mac, the packaging.

Nothing is added to refuse an Intel Mac. No Intel build is produced, so there is nothing
to refuse in; someone who builds from source on one gets an app this project does not
test.

## Consequences

- One ONNX Runtime on every platform, one dependency fewer, and the default engine no
  longer depends on the operating system version.
- The macOS floor is one number, 15, which is what .NET 10 supports and what the bundled
  speech libraries declare. It is still a declared floor, not a measured one: the only
  Apple Silicon machine tested runs macOS 26.
- Intel Mac owners cannot use Parlotype. No build was ever released for them.
- The architecture-neutral code is unchanged, and so is what it knows about Intel builds
  of other people's software: the llama.cpp asset parser still recognises
  `macos-x64` assets, and the Whisper publish filter still names the `macos-x64` folder
  it strips.
- The measurements taken on the Intel machine stay in
  [`macos-native-library-os-floors`](../knowledge/macos-native-library-os-floors.md) as a
  dated record.
