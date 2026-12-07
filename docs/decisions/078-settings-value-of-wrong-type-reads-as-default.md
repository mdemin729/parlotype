---
status: accepted
date: 2026-12-01
---

# 078. A stored value of the wrong type reads as the default

## Context

`JsonFileStore` is the base of `JsonSettingsService` (`settings.json`) and
`JsonWindowStateService` (`window-state.json`). It already treats a file that does not parse
as an empty one: `LoadAsync` logs a warning and returns no keys, so every reader gets its
default.

A file that parses but holds a value of the wrong shape was not covered. `GetCoreAsync<T>`
called `JsonElement.Deserialize<T>` unguarded, so `"LlamaCppPort": 8080` read as a `string`,
or a widget position that is not an `{X, Y}` object, threw `JsonException` into whichever
caller asked. Most callers do not expect a read of a setting to throw. One of them was a
window show posted to the dispatcher with nothing awaiting it, where the exception reached
the UI thread unhandled and ended the process: a hand-edited `window-state.json` could keep
the widget from ever opening.

The file can get into that state by hand editing, or by a future version changing the type
it stores under an existing key and the user then downgrading.

## Decision

`JsonFileStore.GetCoreAsync<T>` catches `JsonException` from the per-key deserialize, logs a
warning with the key, the JSON value kind found and the type requested (never the value),
and returns `default`. A wrong-typed value is read as "not set", the same outcome as a
missing key or an unparseable file.

The read does not repair the file. The value stays where it is until something writes that
key, so a user who mistyped a value can still see and correct it, and a read never turns
into a write.

Only `JsonException` is caught. Cancellation and I/O failures keep their existing behaviour.

## Consequences

- A malformed value can no longer crash the app or fail an operation; the feature it
  configures falls back to its default and the log says which key was ignored.
- A typo in a hand-edited file is quieter than before: the setting silently reverts to its
  default instead of failing loudly. The warning in the log is the only signal.
- Callers cannot tell "not set" from "set to something unreadable". None needs to today.
- `DpapiSecretStore` is not built on `JsonFileStore` and is unaffected.
