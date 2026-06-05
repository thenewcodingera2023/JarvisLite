# JarvisLite

An always-on, low-latency **voice controller for Claude Desktop and Claude Code on Windows**.
Say **"Hey Claude"**, then a short command, to open Claude Code in a project folder, focus an
existing Claude window, open Claude Desktop, or dictate / paste / send a prompt into the current
Claude window.

It is deliberately narrow. It is **not** a general computer agent: no arbitrary app launching, no
browser automation, no email/files, and it **never executes dictated text as a shell command**.
Project awareness comes from a small, editable local registry plus live window discovery.

---

## What it does

| You say | It does |
| --- | --- |
| "Hey Claude, **open Claude Code in VietAlpha**" | Opens a terminal in the project folder and runs `claude` |
| "Hey Claude, **switch to Claude Code in OpenSource**" | Focuses the existing VietAlpha Claude Code window |
| "Hey Claude, **open Claude Desktop**" | Focuses the running Claude Desktop window (or launches it) |
| "Hey Claude, **type this in:** audit the latest run" | Pastes the text into the current Claude window (no Enter) |
| "Hey Claude, **paste this into Claude:** revise the outline" | Pastes the text (no Enter) |
| "Hey Claude, **send this to the current Claude window:** run tests" | Pastes the text **and presses Enter** |
| "Hey Claude, **show projects**" | Opens the panel and lists configured projects |
| "Hey Claude, **list Claude windows**" | Opens the panel and lists detected Claude windows |
| "Hey Claude, **show microphones**" | Opens the panel and lists input devices (default / comms / selected) |
| "Hey Claude, **refresh microphone**" | Re-scans input devices (e.g. after connecting AirPods) |
| "Hey Claude, **use AirPods microphone**" / "**use laptop microphone**" | Switches capture to that device |

Everything is also clickable in the panel and tray — the tool is fully usable without a microphone.

---

## Workflow layer — external working memory + Claude routing

Beyond launching Claude, JarvisLite acts as a fast, low-friction **working memory**. These commands are
either **local** (instant, no window switch) or **Claude-routed** (a structured prompt is pasted into
your Claude window — **never auto-sent**; you review and press Enter).

| You say | It does | Where |
| --- | --- | --- |
| "Hey Claude, **capture this:** …" / "**log idea:** …" / "**note this:** …" | Appends a timestamped idea | local → `notes/captures.md` |
| "Hey Claude, **add to my reading list:** …" | Appends an unchecked reading item | local → `notes/reading-list.md` |
| "Hey Claude, **I just realized:** …" | Appends a realization | local → `notes/realizations.md` |
| "Hey Claude, **clean up my clipboard**" | Normalizes whitespace/formatting and **replaces** the clipboard | local (prev. saved to history) |
| "Hey Claude, **summarize my clipboard**" | Pastes a summarize prompt + clipboard text into Claude | Claude-routed |
| "Hey Claude, **translate my clipboard to Vietnamese/English**" | Pastes a translate prompt + clipboard text | Claude-routed |
| "Hey Claude, **rewrite / improve / make my clipboard concise**" | Pastes a rewrite prompt + clipboard text | Claude-routed |
| "Hey Claude, **think through this with me:** …" | Pastes a thinking-partner prompt | Claude-routed (+ `thinking-log.md`) |
| "Hey Claude, **push back on this** / **challenge this:** …" | Pastes a skeptical-critique prompt | Claude-routed |
| "Hey Claude, **what am I missing about:** …" | Pastes a blind-spot prompt | Claude-routed |
| "Hey Claude, **steelman this:** …" | Pastes a steelman prompt | Claude-routed |
| "Hey Claude, **is my tone okay** / **draft this more politely** / **make this message clearer:** …" | Pastes a tone-check prompt | Claude-routed |
| "Hey Claude, **draft a reply to my last email about** …" | Pastes a reply-draft prompt (uses clipboard if it looks like an email) | Claude-routed (+ `drafts.md`) |
| "Hey Claude, **write a message to** *person***:** …" | Saves a draft and copies it to the clipboard (never sends) | local → `notes/drafts.md` |
| "Hey Claude, **start working on** / **set current task:** …" | Sets your current task | local → `notes/state.json` |
| "Hey Claude, **log what I just finished:** …" | Logs a done item, advances current→last | local → `notes/done-log.md` |
| "Hey Claude, **what was I working on?**" | Shows current task + context | local |
| "Hey Claude, **what did I finish today?**" | Lists today's done items | local |
| "Hey Claude, **morning briefing**" | Local briefing: current task, finished today, open captures, reading list | local (no calendar/email) |

**Local vs Claude-routed:** local actions are honest about what they did ("saved", "clipboard cleaned").
Claude-routed actions say "routed to Claude (paste only — review and send)" — JarvisLite never claims to
have an answer it didn't capture, and never auto-sends a routed prompt. If **no Claude window is open**,
it opens Claude Desktop, waits for it, then pastes (falling back to copying the prompt to the clipboard).

### Where notes live

All local working memory is under **`%APPDATA%\JarvisLite\notes\`** (open it from the panel's *Notes
folder* button or tray → *Open notes folder*):

```
notes/
  captures.md          reading-list.md      realizations.md
  done-log.md          drafts.md            thinking-log.md
  state.json           journal.jsonl        clipboard-history.jsonl
```

The markdown files are the human-readable views; **`journal.jsonl`** is a queryable append-log (the spine
that state-awareness and the briefing read). Everything is plain text — edit it by hand any time.

### Clipboard recovery

"Clean up my clipboard" replaces the clipboard in place, but the **previous** clipboard text is appended
to `notes/clipboard-history.jsonl` first (when `clipboardHistoryEnabled` is on), so a clean is never a
silent loss. Claude-routed clipboard commands (summarize/translate/rewrite) **do not** alter the clipboard
— they paste a prompt into Claude.

### Recording / status HUD

Pressing the push-to-talk hotkey or triggering the wake phrase shows a small **recording HUD** — a thin
instrument capsule (bottom-right by default) that never steals focus from the app you're typing in. It
moves through *listening → capturing (live level meter) → transcribing → recognized*, then flashes the
result (**saved** / **→ Claude** / **error**) and auto-hides. Press **Esc** (or click the HUD's *Esc ✕*
chip) to cancel a capture.

Overlay settings (panel toggles + `settings.json` → `workflow`):

| Key | Default | Meaning |
| --- | --- | --- |
| `overlayEnabled` | `true` | Show the recording HUD. |
| `overlayPosition` | `"bottom_right"` | `"bottom_right"`, `"bottom_center"`, or `"top_center"`. |
| `clipboardHistoryEnabled` | `true` | Save replaced clipboard text to `clipboard-history.jsonl`. |
| `notesFolder` | `null` | Override the notes folder (null = `%APPDATA%\JarvisLite\notes`). |

---

## Requirements

- Windows 10/11.
- **.NET 8 SDK** (to build) — <https://dotnet.microsoft.com/download/dotnet/8.0>. The built app
  only needs the .NET 8 Desktop Runtime.
- A microphone and the Windows speech recognizer (ships with Windows; the app reports its status).
- **Claude Code** and/or **Claude Desktop** installed. Windows Terminal (`wt.exe`) is used if present.

No API keys. No cloud. No admin rights.

---

## Build & run

```powershell
# from the repo root
dotnet build JarvisLite.sln -c Release
dotnet run --project src/JarvisLite.App -c Release
```

The app starts in the **system tray** (no main window). Double-click the tray icon, or right-click →
**Open panel**, to show the status/diagnostics panel. Right-click the tray icon for toggles and actions.

To run the built executable directly:

```powershell
.\src\JarvisLite.App\bin\Release\net8.0-windows\JarvisLite.exe
```

Console diagnostics snapshot (prints projects, windows, engine status, recent commands and exits):

```powershell
.\src\JarvisLite.App\bin\Release\net8.0-windows\JarvisLite.exe --diagnostics
```

---

## Configuration

On first run, config is created under **`%APPDATA%\JarvisLite\`**:

- `projects.json` — your project registry (copied from `config/projects.example.json`).
- `settings.json` — app settings (copied from `config/settings.example.json`).
- `logs\jarvislite-YYYYMMDD.log` — daily log.

Edit these files directly (tray → **Open config file**), then tray → **Reload config** to apply
without restarting.

### Project registry (`projects.json`)

```json
{
  "vietalpha": {
    "displayName": "VietAlpha",
    "folder": "C:\\Users\\Harry T\\Desktop\\OpenSource",
    "aliases": ["vietalpha", "viet alpha", "open source", "opensource"],
    "defaultCommand": "claude"
  },
  "csi-page": {
    "displayName": "CSI Page",
    "folder": "C:\\Users\\Harry T\\Desktop\\csi-page",
    "aliases": ["csi", "csi page", "cs inspiration page"],
    "defaultCommand": "claude"
  }
}
```

- **key** (the JSON object key) — stable id, used in window tags.
- **displayName** — shown in the UI and spoken back.
- **folder** — absolute path opened when launching Claude Code (must exist).
- **aliases** — spoken variants that resolve to this project. Matching is case-insensitive and
  tolerant of minor mis-hearings (alias / substring / edit-distance).
- **defaultCommand** — the command run in the project terminal. The only thing executed; **never**
  dictated text. Use `"claude"` or an absolute path to a launcher.

Add projects by adding entries — no code change, no restart (just reload config).

### Settings (`settings.json`)

| Key | Default | Meaning |
| --- | --- | --- |
| `wakePhrase` | `"hey claude"` | The wake phrase. |
| `alwaysOnListening` | `true` | Listen continuously for the wake phrase. |
| `autoSendEnabled` | `true` | Global kill-switch. If `false`, Enter is **never** pressed, even for "send …". |
| `pushToTalkEnabled` | `true` | Register a global push-to-talk hotkey. |
| `pushToTalkHotkey` | `"Ctrl+Shift+Enter"` | The hotkey (e.g. `Ctrl+Alt+J`, `Ctrl+Shift+F9`). |
| `confidenceThreshold` | `0.4` | Below this command confidence, text injection is refused. |
| `fullTranscriptLogging` | `false` | If `false`, dictated text is redacted from logs. |
| `targetPreference` | `"last_active_claude"` | Injection target: last-active Claude window, or `"claude_desktop"`. |
| `stt.culture` | `"en-US"` | Recognizer culture. |
| `stt.wakeConfidenceThreshold` | `0.6` | Confidence required for the wake phrase to fire. |
| `stt.captureTimeoutSeconds` | `7.0` | How long to wait for a command after wake. |
| `stt.selectedInputDeviceId` | `null` | Preferred input device id. `null`/empty = follow Windows (see *Microphone selection*). |

---

## How commands reach Claude

- **Wake phrase** (primary): "Hey Claude" → a short beep of attention → speak the command.
- **Push-to-talk** (complement): press the global hotkey to capture a command without the wake phrase.
  If the hotkey can't be registered (already in use by another app), use the **Push to talk** button
  in the panel/tray instead — the wake phrase is unaffected.
- **Manual** (no mic): type a command in the panel's command box, or click **Open / Focus** on a
  project, or **Focus** on a detected window.

### Window discovery

- **Claude Desktop** is detected as the `claude` process that owns a visible, titled window.
- **Claude Code** is detected as a terminal (Windows Terminal / PowerShell / cmd / conhost) whose
  title contains `claude`, a project name, or the `[jarvislite:<key>]` tag we stamp on windows we
  launch. Tagging launched windows is what makes "switch to …" reliable later.

---

## Microphone selection

JarvisLite captures from a **specific Windows input device** (via WASAPI), not a mystery default. The
panel's **Microphone** section and the diagnostics both show exactly which device is selected and why,
e.g. `Headset (AirPods Pro) — Windows default communications device`.

**Selection order** (logged on startup and every change):

1. Your **saved preference** (`stt.selectedInputDeviceId`), if that device still exists.
2. The **Windows default *communications*** input device (this is what AirPods/headsets usually become).
3. The **Windows default** input device.
4. The **first active** input device.
5. If a chosen device can't be opened, the **next active device** is tried automatically, and the
   diagnostic line says which device failed and why (so it never fails silently).

**Changing the microphone**

- Panel → **Microphone** section → **Use** on a device, **Auto** to follow Windows, or **Refresh** to
  re-scan after plugging in AirPods. Speak to see the **input-level meter** move (mic test).
- Or say "Hey Claude, **use AirPods microphone**" / "**use laptop microphone**" / "**refresh microphone**".
- The choice is saved to `stt.selectedInputDeviceId` and survives restarts (it reverts to communications
  default if that device is later gone).

**Device changes are live.** Connect or disconnect AirPods and the capture stream re-attaches to the new
effective device automatically — no restart needed.

**AirPods / Bluetooth notes**

- Only **capture** endpoints are listed; the AirPods stereo *output* endpoint is never selectable.
- AirPods expose a **Hands-Free** microphone endpoint; selecting it puts the AirPods into headset mode
  (Windows drops output to call quality, as it does for any app using the AirPods mic).
- If the AirPods mic endpoint is asleep/unavailable, JarvisLite falls back to the next active mic and
  shows the failure in diagnostics rather than going deaf.

---

## Safety behavior

- **Enter is pressed only for an explicit "send …" command**, and only when `autoSendEnabled` is true.
  "type this" / "paste this" paste but never send.
- **The paste/Enter is aborted unless the intended Claude window is actually in the foreground.** If
  Windows refuses to focus it, nothing is typed into whatever window you happen to have focused.
- **Empty or low-confidence** transcripts are refused (never pasted/sent).
- A bare lead-in with no payload (e.g. just "send this to Claude") does **nothing** — it never auto-sends
  stray words.
- **Dictated text is never run as a shell command.** Only the registry's `defaultCommand` is executed.
- The clipboard is **saved and restored** around a paste (text content only; non-text content is left
  as the pasted text and the restore is skipped — see limitations).
- Dictated text is **redacted from logs** unless `fullTranscriptLogging` is enabled.
- Every paste/send is logged with its target and whether Enter was pressed.

---

## Manual test script

1. `dotnet run --project src/JarvisLite.App -c Release`. Tray icon appears; double-click to open the panel.
2. Confirm the header shows **Sleeping** (or **Disabled** if no recognizer) and the engine line shows a recognizer.
3. Say **"Hey Claude, show projects."** → the panel surfaces, Projects lists VietAlpha + CSI Page.
4. Say **"Hey Claude, open Claude Code in VietAlpha."** → a terminal opens in `…\Desktop\OpenSource` and runs `claude`.
5. Say **"Hey Claude, paste this into Claude: summarize the current repo."** → the text appears in the
   current Claude window but is **not** submitted.
6. Say **"Hey Claude, send this to the current Claude window: give me a short project status."** → the
   text is pasted **and** Enter is pressed.
7. Click **Diagnostics** (or run `JarvisLite.exe --diagnostics`) → confirm projects, detected windows,
   active window, engine status, and recent commands.

If the wake phrase is unreliable in your environment, use the **Push to talk** button (or hotkey) and
repeat steps 3–6.

### Manual microphone checklist

1. Start the app with your **laptop mic** as the Windows default input. Open the panel.
2. Confirm the **Microphone** section / diagnostics show the correct selected mic + reason.
3. Say the wake phrase and confirm it captures speech (the input-level meter moves).
4. Connect **AirPods**; set them as the Windows default **communications** input.
5. Click **Refresh** in the Microphone section (or just wait — hot-plug auto-detects).
6. Confirm the panel now shows the **AirPods** mic selected ("Windows default communications device").
7. Say the wake phrase and confirm capture works **through AirPods**.
8. Disconnect AirPods → confirm it falls back to the laptop mic without crashing.
9. Click **Use** on a specific mic, then restart the app → confirm the preference **persists** (if the
   device still exists; otherwise it reverts to the communications default).

### Manual workflow checklist

**Capture**
1. Say "Hey Claude, **capture this:** I should separate solver failure from ambiguous annotation." →
   the HUD flashes **saved**; `notes/captures.md` + `journal.jsonl` gain a timestamped entry.
2. Say "Hey Claude, **add to my reading list:** Kant Lectures on Ethics." → `reading-list.md` updates.
3. Say "Hey Claude, **I just realized:** the bridge argument is the weak point." → `realizations.md` updates.

**Clipboard**
4. Copy messy text → "Hey Claude, **clean up my clipboard**" → paste elsewhere, confirm it's cleaned, and
   confirm the prior clipboard is in `notes/clipboard-history.jsonl`.
5. Copy a long paragraph → "Hey Claude, **summarize my clipboard**" → confirm Claude receives a structured
   summarize prompt containing the clipboard text (the clipboard itself is **not** changed).

**Thinking**
6. "Hey Claude, **push back on this:** this feature should become a full Jarvis." → Claude receives a
   push-back prompt; `thinking-log.md` records it.
7. "Hey Claude, **what am I missing about:** building this as a Windows app first." → blind-spot prompt.

**State**
8. "Hey Claude, **start working on:** recording overlay animation." → then "**what was I working on?**" →
   the HUD/panel shows the current task.
9. "Hey Claude, **log what I just finished:** microphone selection fix." → `done-log.md` updates; then
   "**what did I finish today?**" shows today's items; "**morning briefing**" prints a local briefing.

**Overlay**
10. Press the record hotkey → the HUD appears immediately (bottom-right) and does **not** steal focus.
11. Speak → watch it move through listening → capturing (level meter) → transcribing → recognized → result.
12. Press **Esc** mid-capture → the HUD cancels and disappears. Trigger an empty transcript → red error state.

---

## Known limitations

- **Terminal working directory** can't be reliably read from outside the process on Windows, so Claude
  Code windows are matched by title + the `[jarvislite:…]` launch tag, not by their actual folder.
- **System.Speech free-form dictation** accuracy is moderate. Structured commands (wake + the fixed
  command set) are reliable; long dictated prompts may need a re-say. See *Swapping the speech engine*.
- **Launching a closed Claude Desktop** (an MSIX/Store app) is best-effort via its AppUserModelID;
  focusing an already-running Claude Desktop is reliable.
- **Clipboard restore** only round-trips text. If your clipboard held an image/files, it is not restored.
- The **global push-to-talk hotkey** may collide with another app's hotkey; pick a free combination in
  settings, or use the panel/tray button.

---

## Swapping the speech engine

Speech lives behind `IWakeWordService` + `ISpeechCaptureService` (in `JarvisLite.Core/Abstractions.cs`),
implemented by `SystemSpeechEngine` (offline, in-box, no key). To use a higher-accuracy engine
(e.g. Whisper.net or Vosk) for command dictation, add a new implementation and wire it in
`JarvisLite.App/Bootstrap.cs`. The wake phrase can stay on System.Speech (cheap, always-on) while a
heavier engine handles the captured command.

---

## Project layout

```
src/
  JarvisLite.Core/       Pure logic (no OS deps): parser, registry, classifier, injection policy, settings, abstractions
  JarvisLite.Platform/   Windows services: System.Speech engine, Win32 window discovery/focus, launcher, injection, hotkey
  JarvisLite.App/        WPF tray app: orchestrator (AppController), status/diagnostics panel, tray, logging
tests/
  JarvisLite.Tests/      xUnit tests for the Core logic (registry, parser, injection policy, classifier)
config/                  Example configs shipped next to the exe and seeded to %APPDATA% on first run
tasks/                   Agent codebase map, todo, lessons, implementation spec
```

Build: `dotnet build JarvisLite.sln`  ·  Test: `dotnet test`  ·  Lint: `dotnet format --verify-no-changes`
