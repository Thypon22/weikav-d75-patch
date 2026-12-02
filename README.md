# Weikav D75 software patch

🇮🇹 [Leggi in italiano](README.it.md)

Unofficial fixes for the **Weikav D75** keyboard configuration software
(`D75 Keyboard` 1.0.0.0, Windows). The vendor software has several bugs that were never
fixed. This patch repairs them on your own installed copy. It does not touch the keyboard
firmware, and the repository contains no vendor code.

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

*Unofficial patch, not affiliated with Weikav. Use it at your own risk and keep the backup.*
