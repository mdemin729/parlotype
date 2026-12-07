---
title: macOS release readiness
status: planned
created: 2026-11-14
started:
---

# macOS release readiness

## Problem

[ADR-079](../../docs/decisions/079-macos-support.md) added the macOS platform layer on an
Intel Mac and could check it only as far as the permission prompts. Since then the port
has been run on Apple Silicon, which is now the only Mac architecture supported
([ADR-081](../../docs/decisions/081-macos-apple-silicon-only.md)), and dictation works
there with every local engine. What is left: the rest of the hands-on checklist, the known
rough edges, and a way to ship a Mac build to a user.

## Approach

Verify on a real machine first, because the remaining code risk is all in what could not be
watched. Only then spend on signing and the release pipeline. Each item below says what
"done" looks like.

## Workplan

### 1. Verify on Apple Silicon (macOS 15 or later)

Machine: MacBook with an Apple M5, macOS 26.6, .NET SDK 10.0.404. Build with
`scripts/build-macos-app.sh`, then `open artifacts/macos/arm64/Parlotype.app`.

Engines and build:

- [x] `dotnet build Parlotype.slnx` with no warnings and `dotnet test` on that machine,
      including that nothing hangs. (2026-12-01: Parlotype.Tests 1023 passed,
      Parlotype.Desktop.Tests 763 passed and 27 skipped, Parlotype.Benchmark.Tests 114
      passed.)
- [x] `scripts/build-macos-app.sh` on the machine itself builds an arm64 bundle with no
      Intel or Windows binary in it, and the bundle starts. (2026-12-01: 157 MB; nothing in it is Intel-only. Three
      libraries from Avalonia, Skia and HarfBuzz are universal binaries as shipped. It
      starts as a menu bar app, the log says `Microphone enumerator initialized`, and it
      waits for Accessibility.)
- [x] Parakeet is the default and transcribes; Silero VAD loads from sherpa-onnx's own
      ONNX Runtime. (2026-12-01, through the benchmark CLI and the test suite: Parakeet
      TDT v3 int8 loaded in 1.5 s and transcribed a 21 s clip correctly in 0.53 s. The
      Silero VAD tests pass.)
- [x] Whisper: which backend loads (CPU or Metal), and how fast. (2026-12-01: Metal.
      `base.en` transcribes the 21 s clip in 0.19 s on the GPU and 0.35 s with the GPU
      switched off. The app reports the runtime as "Cpu" all the same; see
      [`whisper-uses-metal-on-apple-silicon`](../../docs/knowledge/whisper-uses-metal-on-apple-silicon.md)
      and section 2.)
- [x] Dictation with Parakeet and with Whisper, from the app. (2026-12-06, hands-on.)
- [x] Speech cleanup switches on and cleans a dictation, and Gemma 4 starts and
      transcribes. (2026-12-06, hands-on, llama.cpp b12774 Metal. Both had failed in the
      first run, for reasons that were not the server's; fixed by
      [ADR-080](../../docs/decisions/080-llama-server-automatic-choice-on-apple-silicon.md).)
- [ ] Source language "Keyboard layout" resolves and does not crash: Text Input Sources
      abort the process on macOS 14+ if called off the main thread, and the dispatch path
      has only been exercised through its timeout.

Permissions, hotkey and paste:

- [x] Microphone prompt appears; after Allow, the log says
      `Microphone enumerator initialized`. (2026-12-01.)
- [x] After Accessibility is switched on, the log says
      `Accessibility access granted — global hotkeys are now active` **without a restart**.
      (2026-12-01.)
- [ ] Without Accessibility, a dictation started from the widget's button ends with the
      "Your text is on the clipboard" dialog, and Cmd+V pastes it. (2026-12-06: the log
      shows the text being left on the pasteboard four times; the dialog was not
      reported on.)
- [ ] Hold Right Command: the widget appears without taking focus, records, and on release
      the text is pasted into the app that had focus (try TextEdit, a browser field, a
      terminal). (2026-12-06: the owner reports dictation working; which apps were tried
      is not recorded.)
- [ ] Double-tap Ctrl toggles. Esc cancels. Right Cmd+C during a hold discards it.
- [ ] Clicking the widget's record button (Parlotype becomes frontmost) still pastes into
      the previous app.
- [ ] The clipboard holds what it held before, and a clipboard manager (if one is
      installed) did not record the dictated text.
- [ ] Refusing the microphone shows the "Microphone access is switched off" dialog and its
      button opens the right Settings pane.

The rest of the app:

- [ ] The Transcribe widget is frameless, rounded, on top, draggable, and remembers its
      position. The menu bar icon is visible in light and dark menu bars.
- [ ] Settings: the Startup page reads sensibly for a copy outside `/Applications`; hotkey
      rows say Cmd / Option; recording a new chord with Cmd works; the Data page has no
      uninstall switch.
- [ ] A cloud API key saved in Settings appears in Keychain Access under "Parlotype" and
      survives a restart.
- [ ] Copy the bundle to `/Applications`, enable "Start at login", log out and in.

### 2. Things known to be unfinished

- [ ] Menu bar icon: ship a monochrome template image and set
      `MacOSProperties.IsTemplateIcon`; today it is the colour app icon.
- [ ] App icon: real 1024 px artwork; today it is upscaled from the 256 px `.ico`.
- [ ] `NSMicrophoneUsageDescription` is English only. Localize it through
      `InfoPlist.strings` per language, generated from resx so it stays in the pipeline.
- [ ] Whisper's runtime setting on a Mac. Whisper.net's macOS "Cpu" runtime carries the
      Metal backend and uses the GPU by default, so the app shows "Cpu" while running on
      the GPU, "CPU" in Settings does not switch the GPU off, and "Vulkan" can never
      load. Decide what the setting offers on macOS and what the label says (new copy in
      every language; an ADR, because it changes the Whisper subsystem).
- [ ] Decide whether `HotkeyConflictDetector`'s reserved list should be per-OS: it blocks
      Windows shortcuts (Win+L, Win+E…) on a Mac, where those are ordinary Cmd shortcuts.
- [ ] "Login Items" was renamed "Login Items & Extensions" in macOS 15, and in some
      languages the new name does not start with the old one (see
      `docs/localization/outstanding.md`).

### 3. Ship it

- [ ] Developer ID certificate; sign with the hardened runtime and
      `packaging/macos/Parlotype.entitlements`; notarize and staple. Confirm the microphone
      and the JIT work under the hardened runtime.
- [ ] An `osx-arm64` row in `.github/workflows/release.yml`, with an `.icns`,
      `--plist packaging/macos/Info.plist` and macOS signing steps.
- [ ] Velopack on macOS: pack, feed on the `osx` channel, a real update from one version to
      the next, and `IUpdateService` reporting "installed".
- [ ] Decide what "installed" means for launch at login once Velopack is in: today it is
      "lives in an Applications folder".
- [ ] README download section, CHANGELOG entry without the "build it yourself" caveat,
      website.
