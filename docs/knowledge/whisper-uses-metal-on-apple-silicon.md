---
title: "Whisper runs on the GPU through Metal on Apple Silicon, under the name Cpu"
area: "macos"
summary: "Whisper.net's macOS Cpu runtime includes ggml's Metal backend and uses it by default, so RuntimePreference.Cpu does not mean CPU on a Mac, the reported runtime is still Cpu, and two error-looking Metal lines at model load are harmless."
verified: 2026-12-01
---

# Whisper runs on the GPU through Metal on Apple Silicon, under the name Cpu

Measured with Whisper.net 1.9.1 on an Apple M5, macOS 26.6
([ADR-079](../decisions/079-macos-support.md)). Re-measure when Whisper.net is bumped.

## What happens

Whisper.net has no separate Metal runtime. Its ordinary macOS runtime
(`runtimes/macos-arm64/`, `RuntimeLibrary.Cpu`) ships `libggml-metal-whisper.dylib` next
to the CPU and BLAS backends, and `WhisperFactoryOptions.UseGpu` defaults to true.
`WhisperSpeechRecognizer` creates its factory with the default options, so on Apple
Silicon every Whisper model runs on the GPU.

Three things follow that the code and the interface do not show:

- **The runtime is reported as `Cpu`.** `Whisper runtime loaded: Cpu` in the log, and the
  same word wherever the loaded runtime is shown, are true of the library that was loaded
  and say nothing about where the model runs.
- **`RuntimePreference.Cpu` does not switch the GPU off.** It restricts which runtime
  library may load, and on a Mac there is only the one. Only `UseGpu = false` gives a
  CPU-only run.
- **`RuntimePreference.Vulkan` can never load on a Mac.** The Vulkan package has no macOS
  natives, so the strict setting always ends in `RuntimeUnavailableException`, and `Auto`
  always falls through to `Cpu`.

## How much it matters

`ggml-base.en`, a 21 s clip, after warm-up:

| | Per pass |
|---|---|
| `UseGpu = true` (what the app does) | 0.19 s |
| `UseGpu = false` | 0.35 s |

The very first load on this machine took 6.9 s, and every later one about 0.1 s. The
likely cause is Metal compiling its shader library once and caching it; that was not
confirmed.

## Two lines that look like a failure and are not

Every model load prints:

```text
ggml_metal_library_init_from_source: error compiling source
ggml_metal_device_init: - the tensor API is not supported in this environment - disabling
```

ggml test-compiles a small kernel to find out whether Metal's tensor API is available,
and this is the "no" answer. Metal itself is in use afterwards. To see the lines that
prove it, read the native log unfiltered: `whisper_backend_init_gpu: using MTL0 backend`
when the GPU is used, `whisper_backend_init_gpu: no GPU found` when it is not.
