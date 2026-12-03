# Weikav D75 software patch

🇮🇹 [Leggi in italiano](README.it.md)

Unofficial fixes for the **Weikav D75** keyboard configuration software
(`D75 Keyboard` 1.0.0.0, Windows). The vendor software has several bugs that were never
fixed. This patch repairs them on your own installed copy. It does not touch the keyboard
firmware, and the repository contains no vendor code.

> **New: [Better D75](#better-d75-advanced-lighting)**, a new lighting app for the keyboard with reactive effects, layers and per-program profiles.

## Why this exists

I'm Italian and I use the D75 with the **US layout**, which has no accented letters
(à, è, é, ì, ò, ù). To type them I use a small program that adds the accent when I hold
**Right Alt** and press a letter, a common setup for anyone writing in a European language
on a US keyboard.

The D75 has **no Right Alt key**: after the space bar it has Fn and Right Ctrl, and the
official software cannot remap Right Ctrl because it does not even show it. This patch
makes that key remappable, so you can get a real **Right Alt** next to the space bar
(for example `Space → Right Alt → Fn`).

---

## What it fixes

### 1. The Right Ctrl key cannot be remapped

**The problem:** the software draws the bottom-right row as `Space → Alt → Fn`, but the
physical keyboard is `Space → Fn → Right Ctrl`. As a result:

- the **"Fn"** square in the software actually controls the physical **Fn** key (1st key after the space bar);
- the **"Alt"** square controls a key that **does not exist** on the board, so nothing you assign there has any effect;
- **Right Ctrl** (2nd key after the space bar) **is not shown at all**, so it can never be changed.

**The cause:** in the program's code the D75 key matrix has 102 positions, but the on-screen
layout shows only 80. The Right Ctrl position (matrix slot 96) is one of the hidden ones,
while the "Alt" square points to slot 94, which has no physical key.

**The fix:** the **"Alt"** square now controls the physical **Right Ctrl** key.

| Square in the software | Physical key it controls |
|---|---|
| "Fn"  | 1st key after the space bar (Fn) |
| "Alt" | 2nd key after the space bar (Right Ctrl) |

You can now assign Alt, Fn, Ctrl or anything else to **both** keys, for example
`Space → Alt → Fn`.

### 2. Hidden and broken Italian translation

**The problem:** an Italian translation exists inside the program, but:

- Italian **cannot be selected** in the settings (only English and Chinese are offered);
- **25 entries are shifted by one**: each label shows the translation of the previous one
  (e.g. the *Save* button reads "Annulla", *Languages* reads "Salva");
- **about 40 entries were never translated** and stay in English.

**The fix:** enables Italian and corrects **81 entries** (the shifted ones, the missing ones and
a few mistranslations).

### 3. Update checks (optional)

**The problem:** the program checks for updates against servers belonging to a different
vendor ("Glorious Core") and against a placeholder address (`https://www.com/`). An update
would also wipe this patch.

**The fix:** adds a Windows Firewall rule, **"D75 Keyboard - blocca aggiornamenti"**, that
blocks the program's internet access. The keyboard does not need it: configuration goes over USB.

---

## Requirements

- Windows 10 or 11
- **D75 Keyboard** 1.0.0.0 installed in `C:\Program Files (x86)\D75 Keyboard`
- Your keyboard must have **Space → Fn → Right Ctrl** in the bottom-right row.
  If it has an Alt key instead of Right Ctrl, **do not use this patch**: you would lose that key.
- Administrator rights (Windows will ask)

## How to use

1. Download this repository (green **Code** button → **Download ZIP**) and extract it.
2. Double-click **`Patch-D75.bat`** and accept the administrator prompt.
3. Answer the question about blocking updates (`Y` recommended).
4. Open **D75 Keyboard**, set your keys and press **Save**.

### What the script does, step by step

1. Closes D75 Keyboard if it is running.
2. Checks that `resources\app.asar` is **exactly the expected version** (SHA-256).
   If it is not, it stops without changing anything.
3. Creates a backup: `resources\app.asar.bak`.
4. Applies the Right Ctrl fix and the Italian translation fixes.
5. Switches the program language to Italian.
6. Optionally adds the firewall rule.

Running it again is safe: it detects the existing backup and rebuilds from the original.
The script **does not change any key on the keyboard** by itself.

### Options

Run from a command prompt in the extracted folder:

| Command | Effect |
|---|---|
| `Patch-D75.bat -BlockUpdates` | add the firewall rule without asking |
| `Patch-D75.bat -NoBlockUpdates` | skip the firewall rule without asking |
| `Patch-D75.bat -NoItalian` | keep the current language (translation fixes are still applied) |
| `Patch-D75.bat -Restore` | undo everything (see below) |

## Setting your keys after the patch

1. Open **D75 Keyboard**.
2. Click the key you want to change on the on-screen keyboard.
3. Pick the new function from the list below it (*Function*, *Multimedia*, *System*… tabs).
4. Press **Save** (the floppy-disk icon under the title).
   **Without this step the changes never reach the keyboard.**

Which Alt to pick:

- **RAlt (Right Alt)**: needed by accent tools that use Right Alt + letter. With the **US layout**
  it also works as a normal Alt. With many European layouts (Italian included) Windows turns
  it into **AltGr** (used for `[ ] @ #`), so it no longer works for Alt+Tab or Alt+F4.
- **LAlt (Left Alt)**: always a normal Alt (Alt+Tab, Alt+F4…).

## How to undo

Run **`Patch-D75.bat -Restore`**. It puts back the original `app.asar` from the backup and
removes the firewall rule.

To do it by hand: close D75 Keyboard, then in `C:\Program Files (x86)\D75 Keyboard\resources`
delete `app.asar` and rename `app.asar.bak` to `app.asar`. Remove the rule
"D75 Keyboard - blocca aggiornamenti" from *Windows Defender Firewall → Advanced settings →
Outbound rules*.

Keys already saved to the keyboard stay as they are until you change them.

## Known issues of the original software

- **Stuck on the loading spinner**, usually after the program was force-closed.
  Close it, delete the folder `%APPDATA%\D75 Keyboard\GPUCache` and reopen it.
  If it still spins, open `%APPDATA%\D75_3M_Series\data\DeviceDB.db` and set
  `"fnModeindex"` to `0` and the first `"fnBtnStatus"` to `[false,false]`.
- **Closing the window with X does not quit the program**: it keeps running in the background.
  Reopen it from the icon near the clock.
- **No confirmation appears when you press Save**. This is normal: test the keys directly.

## How it works (technical)

The software is an Electron 4 app. The script edits `resources\app.asar` from your own installation:

- `backend/others/SKLocation.js`: in the D75 `Matrix_KEYCode` table the entries for matrix
  slots 94 (`AltRight`) and 96 (`ControlRight`) are swapped. The UI maps each square to a
  matrix slot by name, so the "Alt" square now writes to slot 96. The edit is the same byte length.
- `components/i18n_Localization.js`: only the `IT` values listed in the script are replaced.
  The new file is appended to the archive and the asar header entry is updated.
- `%APPDATA%\D75_3M_Series\data\AppSettingDB.db`: `onUsingLangindex` is set to `3` (Italian).

---

## Better D75 (advanced lighting)

<img src="BetterD75/Assets/BetterD75.png" width="72" align="right" alt="Better D75">

**Better D75** is a new program, written from scratch, that drives the D75 lighting far more
flexibly than the vendor software, in the style of the more complete "gaming" suites. It does
not modify the vendor software and does not need the patch.

- **Layered effects**, each with its own opacity, blend mode and key selection.
- **Reactive**: the pressed key lights up and fades out over the **time you choose**
  (50 ms to 10 s), optionally staying lit while held and fading through a second colour.
- **Ripple** from the pressed key, **wave, spectrum cycle, breathing, starlight, fire**,
  **static colour** and **per-key colours** (paint the keyboard with the mouse or by pressing keys;
  painted keys can stay lit or light up only when pressed).
- **+ Add effect** also adds a whole preset's effects on top of your current ones.
- **20 ready-made presets** (classic, ambient, work, gaming): try them with one click and save them as profiles.
- **Live preview** (60 fps), **profiles** with **automatic switching** by foreground program,
  profile import/export, global brightness, pause, tray icon, start with Windows.
- **Named profiles**: save the current lighting, or a preset, as a new profile with your own name; rename any profile.
- **English or Italian** interface (Settings → Language; by default it follows Windows).
- When Better D75 closes, the keyboard keeps **static colours** (the last frame), a
  **built-in effect** of your choice, or turns off.
- **Lighting standby**: lights fade out after 1, 2, 5, 10 minutes (or a custom time up to 30)
  without keyboard or mouse input, and come back on the first touch.
- **Keys** tab: turn any key into another key, a shortcut (e.g. Ctrl+C), a media or mouse
  button, a recorded **macro**, or disable it; **Fn + key** combinations too. Everything is
  stored in the keyboard, so it works with the app closed. Up to 10 macros of 84 steps.
  The keyboard cannot report its current key map: the first change rewrites the whole map
  (by default with Right Ctrl acting as Right Alt).
- **USB cable** and **2.4 GHz receiver** (`0603:0352`). Over 2.4 GHz the keyboard shows the stored
  lighting chosen in Settings (as the vendor software does) and Better D75 changes it when the profile
  changes; key mapping, macros and standby work as on the cable (standby uses the keyboard's own timer).
  Animated effects over 2.4 GHz are an experimental option (10 updates/s). Bluetooth is not supported.

**Install:** close the vendor **D75 Keyboard** app first (both would fight over the LEDs), then
download **`BetterD75-Setup.exe`** from the *Releases* page and run it. It installs for your user only
(no administrator rights), with a Start menu shortcut and, optionally, a desktop shortcut and start with
Windows. **Updates come through the app**: when a new version is out, a banner offers «Update now»,
which downloads the setup from the *Releases* page, installs it and reopens the app (settings and
profiles are kept). Uninstall from *Windows
Settings → Installed apps*. `BetterD75.exe` is the portable version that needs no install.
On first start a **guided tour** (skippable, replayable from Settings) shows where everything is.
Windows SmartScreen may warn because the program is not signed: *More info → Run anyway*.

**With the app closed** the keyboard keeps its key mapping, macros and stored lighting (chosen in
Settings). Animated and reactive effects, automatic profile switching and Better D75's standby need
the app running (it can stay in the tray).

Effects are computed on the PC and streamed to the keyboard up to 30 times
per second, only when the colours change, while Better D75 runs (it can stay in the tray). If you
notice repeated or delayed keys while typing, lower the update rate in Settings: the LED data
shares the USB interface with the keys.

To build it you need the [.NET 10 SDK](https://dotnet.microsoft.com/download): run
`BetterD75\Build-BetterD75.bat`, which creates in `BetterD75\dist` both a single self-contained
`BetterD75.exe` and `BetterD75-Setup.exe`, the installer containing it (project in `BetterD75\Setup`,
built on .NET Framework 4.8, which ships with Windows 10 and 11).

**Protocol** (USB `0603:0351`): `FF02/0001` feature report 7 (620 bytes) sets built-in effects
(`07 02 01`) and static per-key colours (`07 07` + RGB); `FF03/0001` feature report 8 sends
`08 06` ("frame follows"); `FF55/0202` output report 6 carries the frame in 5 pages of 62 bytes,
3 RGB bytes per matrix position (6 × 17). Key presses come from Windows Raw Input, which also
tells which keyboard sent them.

---

*Unofficial patch and program, not affiliated with Weikav. Use them at your own risk and keep the backup.*
