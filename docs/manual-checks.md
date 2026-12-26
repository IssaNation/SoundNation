# Hand checks for milestones M0 to M13

The automated tests and the agents' own runs covered what a program can check by itself, on virtual devices and with simulated clicks. The checks below need a person, your real headset and microphone, and a real game. Each one says why it matters, what to run, what to do and what counts as a pass. If a check fails, copy the console text (or take a screenshot) and send it in.

Run everything in PowerShell, in the SoundNation repository folder. To open it there, open the folder in File Explorer, type `powershell` in the address bar and press Enter.

## Before you start: build the Lab and the app

SoundNation Lab is the small console tool used for the audio and hotkey checks. Build it once:

```powershell
$env:PATH = "C:\Program Files (x86)\Microsoft Visual Studio\Installer;$env:PATH"; dotnet publish tools\SoundNation.Lab -c Release -r win-x64 -o artifacts\lab
```

For the window checks, build the app the same way:

```powershell
$env:PATH = "C:\Program Files (x86)\Microsoft Visual Studio\Installer;$env:PATH"; dotnet publish src\SoundNation.App -c Release -r win-x64 -o artifacts\app
```

Each takes a minute or two. The `artifacts` folder is never committed.

## 1. Audio beside a real game

### 1a. Thirty minutes with your headset and microphone

**Why:** the audio engine was only tested on virtual devices, which all share one clock. A real headset and a real microphone each run on their own clock, at slightly different speeds, and a game puts the PC under real load. This check shows whether the engine keeps the sound clean (no clicks or gaps) at its default buffer size, and so whether that size can stay.

**What it does:** it plays a quiet tone in your headset and another into the virtual cable, records both back and counts every glitch. At your headset it records only the Lab's own sound, so the game's sound is not counted. It opens your microphone, but mutes it in the mix before anything starts, so your voice never goes into the cable. Under the tones it plays your own sound files too, far too quietly to hear, and loads them again now and then, to show that this causes no gaps either.

1. Leave any voice call, and close Discord or make sure it is not using **CABLE Output** as its microphone. If something is recording from the cable, the Lab refuses to start, and if something starts recording from it during the run, the Lab stops at once; that is its safety check.
2. Find your device names:

   ```powershell
   .\artifacts\lab\SoundNation.Lab.exe devices
   ```

   Note your headset under the playback endpoints and your microphone under the recording ones. Part of the name is enough, as long as it matches only one device.
3. Put some sound files into a library for the test. Use a folder with files of your own, best with a few songs of several minutes among them, in place of `YOUR SOUNDS`:

   ```powershell
   .\artifacts\lab\SoundNation.Lab.exe library import "YOUR SOUNDS" --library artifacts\soak-library
   ```

   The files are copied; yours are not changed.
4. Turn your headset volume down a little. The tone is quiet, but it plays the whole time.
5. Start a game (a practice mode or bot match is fine), then switch back to PowerShell and run this, with your own names in place of `YOUR HEADSET` and `YOUR MIC`:

   ```powershell
   .\artifacts\lab\SoundNation.Lab.exe audio-soak --minutes 30 --verify --library artifacts\soak-library --me "YOUR HEADSET" --mic "YOUR MIC" --others "CABLE Input" --others-capture "CABLE Output"
   ```

6. Go back to the game and play normally until the 30 minutes are up. Listen to the tone in your headset for clicks, crackles or short gaps.
7. When it ends, read the last line.

**Pass:** the last line starts with `audio-soak: no glitches`, does not say that the library's sounds failed, and you heard no clicks or gaps in the tone. Copy everything from `Summary` on either way: the `microphone queue` lines show how far apart your headset's and microphone's clocks are, which is what this check is really after.

The `heard at me` count comes from a recording of everything the Lab plays, the headset tone and the cable tone together, so a gap in the cable is counted there too. That recording was only tried on virtual devices, never with a real headset beside the cable. If `heard at me` is the only count above 0 and you heard nothing wrong, say so when you send the lines in: the recording may be at fault rather than the sound.

**If it fails:** note roughly when you heard a glitch, and what was happening in the game at that moment.

### 1b. Unplugging the headset

**Why:** wireless headsets turn off and USB headsets get unplugged. What others hear must go on without a gap, and the headset must play again by itself soon after it is back. This was tested with simulated devices only.

1. Follow step 1 of check 1a (nothing may record from the cable), then run a three-minute soak:

   ```powershell
   .\artifacts\lab\SoundNation.Lab.exe audio-soak --minutes 3 --verify --expect-reconnect --me "YOUR HEADSET" --mic "YOUR MIC" --others "CABLE Input" --others-capture "CABLE Output"
   ```

2. After about a minute, unplug the headset (or turn it off). Wait 20 seconds, then plug it back in. If your microphone is part of the headset, it goes away and comes back too.
3. Listen: the tone should be back within about three seconds of the headset being ready in Windows.

**Pass:** the Lab printed the headset's changes as they happened (`Waiting`, later `Opening` and `Running`), you heard the tone again, and the last line starts with `audio-soak: no glitches` and ends with `0 counted as failed`. An `outage` line above it says how long the headset was away and how soon it ran again. Copy everything it printed after the unplug.

`heard at me` shows `-` here: the interrupted tone at the headset cannot be checked for glitches, only the one others hear.

### 1c. Devices with different sample rates

**Why:** every device the engine was measured on ran at 48 kHz. Many headsets and microphones run at 44.1 or 96 kHz or, over Bluetooth, at 16 kHz. Windows then converts the sound, and the engine must stay clean all the same. **This is the one check of milestone M1 that is still open.**

1. Run `.\artifacts\lab\SoundNation.Lab.exe devices` and look at the `format` lines of your headset and microphone. If one of them is not at 48000 Hz, go to step 3.
2. Otherwise change one: Windows **Settings > System > Sound**, click the headset, and under **Output settings > Format** pick a 44100 or 96000 Hz entry. Note the old one, to put it back afterwards.
3. Run the command of check 1a with `--expect-mixed-rates` added. If every device is at 48 kHz after all, it says so and stops at once.

**Pass:** as in check 1a. Copy everything from `Summary` on, and the `Running at ... Hz` lines from the start.

## 2. Hotkeys

All three checks use the same command. Run it in a normal PowerShell window (not "Run as administrator"):

```powershell
.\artifacts\lab\SoundNation.Lab.exe hotkeys
```

It prints every key and mouse button you press, in this window only. Nothing is saved, but do not type a password while it runs. Press Ctrl+C in this window to stop it. Its sample hotkeys are F13, Ctrl+Alt+F9, Numpad5, Pause, RightCtrl, Ctrl+Alt+F10 (reserved), and the mouse buttons Mouse3 (wheel), Mouse4 (back) and Mouse5 (forward).

### 2a. In a fullscreen game

**Why:** a soundboard hotkey has to fire while the game has focus, without taking the key away from the game, and a held key must be released exactly once.

1. Start the Lab. Check that it says `SoundNation.Lab runs as administrator: no` and `Ctrl+Alt+F10 -> Reserved`.
2. Start a game in exclusive fullscreen, in a menu or practice mode (the game also gets these keys, except Ctrl+Alt+F10).
3. Hold Numpad5 for 2 seconds and let go. Then press Ctrl+Alt+F9, Ctrl+Alt+F10, Mouse4 and Mouse5, once each.
4. Alt+Tab back to the Lab and read what it printed.
5. Do it once more with the game in borderless windowed mode.

**Pass:**

- A line `in front: <the game>.exe ..., not elevated` appeared when the game took focus.
- Numpad5 shows several `key down` lines but exactly one `action pressed` and, after the `key up`, one `action released`.
- Each other hotkey shows one `action pressed` and one `action released`.
- Ctrl+Alt+F10 shows `(reserved: press reported by Windows' hotkey message)`, and the game did not react to it.
- The game reacted normally to all other keys.
- After Ctrl+C, the `Stopped.` line says `handler failures 0`.

**Fail:** no key lines while the game was in front, an `action pressed` with no `action released`, or the game missing keys.

### 2b. With a window run as administrator

**Why:** Windows can hide keys from a normal program while a program run as administrator is in front. Some games run as administrator. SoundNation needs to know what happens, so it can warn you.

1. With the Lab running normally, open Notepad with right-click, **Run as administrator**, and click into it.
2. Check that the Lab prints `in front: notepad.exe ..., elevated (administrator) -- Windows may keep keys from this console while it is in front`.
3. Press Numpad5, Ctrl+Alt+F9, Ctrl+Alt+F10 twice, and Mouse4. Note which lines appear for each. There is no right answer here; this is what we want to find out.
4. Click into a normal window, hold Numpad5, click into the administrator Notepad and let go of Numpad5 there, then click back into the Lab.
5. Stop the Lab, start PowerShell with **Run as administrator**, go to the repository folder again, and repeat steps 1 to 3.

**Pass:**

- The warning line appears in step 2.
- If the reserved Ctrl+Alt+F10 printed any line in step 3, each of the two presses shows `action pressed sample.reserved`, even when no lines appear for Ctrl, Alt or the key going up. When the `key up` line is missing, `action released sample.reserved` appears just before the second `action pressed`, and again by the time you are back in the Lab.
- After step 4, `action released sample.numpad5` has appeared by the time you are back in the Lab. No hotkey stays pressed.
- In step 5 the Lab says `runs as administrator: yes`, and the warning does not appear.

Also note whether Ctrl+Alt+F10 printed both a press and a release while Notepad was in front.

### 2c. Mouse side buttons

**Why:** side buttons are popular soundboard keys, and mouse software sometimes turns them into keyboard keys.

1. With the Lab running, click Back (Mouse4), Forward (Mouse5) and the wheel (Mouse3) once each, then hold Back for 2 seconds.
2. Click the left and right buttons once each, and move the mouse around.

**Pass:**

- Each click shows `mouse down Mouse4 (back) ... device 0x...` (a number, not `none`), then `action pressed sample.mouse4 (Mouse4)`, then the `mouse up` line, then `action released`. Exactly one pressed and one released per click, also for the 2-second hold.
- Left and right clicks print lines but no `action`.
- Moving the mouse prints nothing.

If key lines appear instead of mouse lines, your mouse software maps the side buttons to keys. That is fine; just note it.

## 3. The window and the tray icon

These checks use the app you built at the start. Start it with:

```powershell
.\artifacts\app\SoundNation.exe
```

It is the real app, so it saves its settings in `%APPDATA%\SoundNation`. At its first start it uses no audio device; choose **Skip for now** to keep it that way for these checks. To quit it, right-click its tray icon and choose **Quit SoundNation**.

**Why:** these were checked by a program sending messages to the window, not by a real mouse, keyboard or screen reader. They are about the app feeling like a proper Windows 11 app.

| Check | What to do | Pass |
|---|---|---|
| Tray icon | Click the arrow at the right of the taskbar that shows hidden icons. Right-click the SoundNation icon and choose **Open SoundNation**. Then right-click it again and choose **Quit SoundNation**. What a left click does is in [section 12](#12-the-small-mixer-the-mixers-hotkeys-and-the-bar-on-the-screen). | **Open SoundNation** opens the window or brings it to the front. The right-click menu has **Open SoundNation**, **Open the mixer**, **Mute microphone**, **Hotkeys**, **Stop all sounds** and **Quit SoundNation**. While the microphone is off, **Mute microphone** is grey. Quit closes the app within five seconds. |
| Close to tray | Open **Settings** in the app and turn on **Keep running in the notification area when the window is closed**. Close the window with its X button. Then open it again from the tray and close it with Alt+F4. | Both times the window disappears and the tray icon stays. **Open SoundNation** in the menu of the tray icon brings the window back. With the switch off, X closes the app. |
| Signing out | With that switch on and the app running, sign out of Windows and sign back in. | Signing out is not held up by SoundNation, and the app is no longer running afterwards. |
| Snap and drag | Hover the maximize button. Drag the window by its title bar. Double-click the title bar twice. | The snap layout panel appears on hover. Dragging moves the window. Double-click maximizes, and the second one restores it. |
| Light and dark | While the app runs, change Windows **Settings > Personalization > Colors**: switch between light and dark, and pick another accent colour. Put them back afterwards. | The window follows light and dark straight away, without restarting. It keeps its own blue accent whatever Windows' accent is. |
| Contrast theme | Press Left Alt+Left Shift+Print Screen and confirm. Look at every page. Press the same keys again to go back. | All text, sliders and switches are easy to see in the contrast theme's colours, and the old look comes back afterwards. |
| Window size | Make the window smaller, quit and start the app again. Maximize it, quit and start it again, then restore it. | It opens in the middle of the screen with the size it had, then maximized, and restoring gives the size from before. |
| Muting from the tray | Do this in no call. On the **Devices** page choose your microphone, then turn it on and unmute it on the **Microphone** page. Mute it from the tray menu, quit straight away and start the app again. Turn the microphone off afterwards. | The page shows the mute at once, and after the restart the microphone is still muted. Once it is off, Windows' microphone symbol in the taskbar goes away. |
| Low-impact mode | In **Settings**, turn on **Low-impact mode**. Quit from the tray and start the app again. Turn it off afterwards. | After the restart the window background is solid, without the see-through Mica tint. Everything else looks and works the same. |

If you have a Windows 10 PC, start the app there once: its background should be solid, as Windows 10 has no Mica.

## 4. The soundboard

**Why:** the pages were tested by a program, with simulated clicks and drops, and once in the real window through Windows' accessibility interface. Real drags, the Windows emoji panel and a real headset, microphone and call need a person.

Run the setup for real first: start the app and go through its four steps (or press **Run setup again** on the **Devices** page). The test tone in step 4 goes into the cable, so people in a call hear it.

| Check | What to do | Pass |
|---|---|---|
| Setup | Go through all four steps with your headset, microphone and cable. In step 2 press **Turn on and test** and speak. In step 4 press **Play the test tone**. | You hear the test sound in step 1. The meter moves when you speak. The tone is reported as heard. Nobody hears your voice before you finish the last step. |
| A real call | Choose **CABLE Output** as the microphone in Discord, join a call with a friend, speak and play sounds. | Your friend hears both, without echo or clicks. Note whether the texts of step 4 match the names in Discord's settings. |
| Headset off | While a sound plays, turn off or unplug the headset, wait 10 seconds and turn it on again. | The player says what is wrong, and you hear the sounds again by themselves within a few seconds. |
| Drop files | Drag a few sound files, then a folder, then a text file from File Explorer onto the board. | The sounds are added. The text file is named with a reason why it was not. |
| Reorder | On a board of your own, drag a tile to another place, also past the edge of the visible part. Drag a tile onto another board's tab. | The other tiles make room, the board scrolls, and the order is still there after a restart. |
| Editor | Right-click a sound, choose to edit it, and change its name and colour, and its volume on the **Playing** tab. Pick an emoji with Win+period, then a picture, then paste a picture from the clipboard. Press **Save**. | The preview shows each change, and the tile shows them after **Save**. |
| Two screens | If you have screens with different scaling, drag the window from one to the other. | Text and tiles stay sharp and in proportion. |

## 5. Hotkeys and play modes in the app

**Why:** the tests press simulated keys and play into a simulated engine. Whether a hotkey feels right in a game, and whether choosing one takes every key, needs a real keyboard and mouse. Section 2 checks the listener alone; do it first.

Give a few sounds hotkeys: right-click a tile and choose **Hotkey and playing...**.

| Check | What to do | Pass |
|---|---|---|
| Choosing a hotkey | On the **Hotkeys** page, press **Set** and then, one after the other in new tries: F6, Space, Enter, Tab, Alt+F4, F10, a mouse side button and the wheel button. Then press the Windows key by itself. | Each one is shown as the hotkey, and does nothing else: no other button is pressed, the window stays open, and the page does not scroll. The Windows key by itself is never taken: it opens the Start menu, and the box goes back to what it showed. |
| Not choosing one | Press **Set**, then Escape. Press **Set**, then click somewhere else. Press **Set**, then Alt+Tab to another program or minimize the window. | Each time the box goes back to what it showed, and your hotkeys work again. |
| In a game | In a game, press the hotkeys of a few sounds, and the ones for muting and for stopping all sounds. | The sounds play, the game goes on getting its keys, and the tones tell you whether you are muted. |
| Kept from the game | Give a sound a function key and turn on **Keep it from other programs**. Press it in the game, also in one that runs as administrator. | The sound plays, and the game does not react to the key. |
| Play modes | Try each choice of **When pressed again** with a sound of at least ten seconds, with its hotkey and with a click. For **Play while held**, hold the key in the game and let go. | Each does what the line below the choice says. A held sound stops when you let go, also if you Alt+Tab before that. |
| Who hears it | In a call, play a sound for **Only me**, one for **Only others**, and one with **Mute my microphone while others hear it** while you speak. | Your friend hears only the second and third, and not your voice during the third. Your voice is back as soon as it ends. |
| Listen | In a call, press **Listen** in the editor, change the volume and press it again. Close the editor while it plays. | Only you hear it, each time as loud as chosen, and it stops with the editor. |
| Off and on | Turn **Hotkeys** off in the tray menu, press a few, and turn them on again from the line at the top of the window. | While they are off, only the hotkey that turns them on again works, if you gave it one. All do afterwards. |
| Another keyboard layout | If you use one, switch Windows to another layout and press the hotkeys again. | The same physical keys still work. |

## 6. Trim and fades

**Why:** the tests measure the samples and move the handles with a simulated mouse. How a fade sounds, and how the handles feel and are read aloud, needs a person.

Right-click a sound of a few seconds, choose to edit it, and open the **Trim** tab.

| Check | What to do | Pass |
|---|---|---|
| Handles | Drag both handles and both round knobs, also quickly and past the ends of the picture. | They follow the mouse, never cross, and the times below follow. The dialog keeps its size. |
| Fades | Give the sound a fade in and a fade out of about a second each and press **Listen**. Stop it in the middle of a fade, then let it play to its end. | Both fades sound even, without a click, also when you stop. The line in the picture is where you hear the sound to be. |
| A trimmed sound that repeats | Cut a part out of the middle, turn on **Repeat until stopped** on the **Playing** tab, save, and play it. Then do it with short fades. | It goes back to the start of the part without a pause. With fades, each round fades. The progress on the tile and in the player is that of the part. |
| Remove silence | Press **Remove silence** for a recording with silence at both ends, and **Listen**. | The silence is gone, and neither the beginning nor the last of the sound is cut off. |
| A long sound | Open the tab for a sound of ten minutes or more, and drag a handle. | The picture is there within a few seconds, and the handle does not lag. |

## 7. Updates, starting with Windows and diagnostics

**Why:** the tests use a pretend updater and a pretend registry, and never sign in to Windows. Most of this needs an installed copy. Use a test build, which has its own data, its own startup entry and its own feed: [releasing.md](releasing.md#test-an-update-without-github) says how to make versions 0.0.1 and 0.0.2, install the first and start it with the feed.

| Check | What to do | Pass |
|---|---|---|
| The question | At the first start press **Skip for now**. Then run the setup from the **Devices** page. | After skipping, the line at the top asks whether SoundNation may look for updates. The last step of the setup asks the same if you have not answered yet. |
| An update | Choose **Tell me** in **Settings**, press **Check now**, then **Download** in the line at the top. Quit and start the app again. | The line and the page agree at each step. SoundNation never restarts by itself, and the version in **Settings** is the new one after you quit. |
| Start with Windows | Turn on **Start with Windows**, sign out of Windows and sign in again. Then turn off **Start hidden in the notification area** and do it once more. | The first time only the tray icon appears and your hotkeys work. The second time the window opens. |
| Turned off in Windows | Press Ctrl+Shift+Esc, open **Startup apps**, and disable the entry. Go back to the app's **Settings** page. | The page says that it is turned off in Windows, and its button opens Windows' startup settings. After you enable it there, the note goes away. |
| As administrator | Quit, and start SoundNation with **Run as administrator**. Open **Settings**, then start SoundNation normally a second time. | The switch is grey and says why. The second start opens the running window, or a message box says after some seconds that SoundNation is already running. Note which. |
| Uninstall | With **Start with Windows** on, uninstall the test build in Windows' settings. | The entry is gone from **Startup apps**. |
| Diagnostics | Press **Copy diagnostics** in **Settings** and paste into Notepad. Press **Open the log folder**. | You find no name of yours, of your sounds or of your devices in the text. The folder opens. |

## 8. Sound packs and backups

**Why:** the tests make packs and restore backups in temporary folders, without the Windows file pickers, and they do not start the program again. Restoring is about your own library, so it has to be tried once with the real program.

The app uses your real sounds and settings here. The checks take nothing away, but have a few sounds on a board first.

| Check | What to do | Pass |
|---|---|---|
| Export | On a board of your own, press **...** at the right and choose **Export as a pack...**. Read the dialog, press **Choose where to save...** and pick the desktop. Export once more to the same file. | The dialog names the number of sounds, the size, and trimmed sounds if there are any. The file has the board's name and ends in `.snpack`. The second time Windows asks before it replaces the file. |
| Import | Drag the file from the desktop onto the window and press **Import**. Then import it again with **Add sounds > Import a pack...**, and press **Cancel** while it runs, if you are fast enough. | A new board opens with the same sounds, order, pictures and colours. After a cancel nothing new is there. |
| Somebody else's pack | Give the file to a friend who has SoundNation too, or use another PC. | It works there as well, and your hotkeys and favorites are not in it. |
| Restore | Quit SoundNation and start it again tomorrow, or on the day after a change, so that there is a backup. Delete a sound, then open **Settings**, select the newest backup under **Backups** and press **Restore...**. Keep **Sounds, boards and settings** and press **Restore and start again**. | SoundNation closes and is back within a few seconds, in front of the other windows. The sound is there again and plays. The line at the top says that the microphone is off, and it is. |
| Going back | In **Backups**, restore the newest backup, which is called **Made before a backup was restored**, with **Only sounds and boards**. | The library is as it was before the check above. The line at the top says nothing about the microphone. |

## 9. The mixer and your own apps

**Why:** the automated checks change the volume of a silent program of their own, never of yours. Real apps set their own volume, start helpers and close in their own ways.

Open Windows' volume mixer beside SoundNation (Windows' settings, **System > Sound > Volume mixer**) to see what Windows has. Note the volumes before you start.

| Check | What to do | Pass |
|---|---|---|
| Nothing by itself | Start SoundNation with music, a browser and a voice chat open. Move nothing. | No volume in Windows' mixer has changed. |
| Levels | Move the fader of a channel, then of one app, and put both back to 100 %. | You hear it at once and without clicks. At the end Windows shows the volumes from before. |
| Your change wins | Turn an app down in SoundNation. Then change the same app in Windows' mixer. | It stays where you put it in Windows, until you move something here that affects it. |
| A game | Start a game that is not in a folder of Steam or another store, in full screen, with sound. | It is under Game, at that channel's level. |
| A device that goes | Turn an app down and unplug the headset it plays to. Plug it in again. | The app has the same level on the other device and again on the headset. |
| Quit | Turn three apps down, close one of them, and quit SoundNation. Open the closed app after ten seconds. | Windows shows all volumes from before, also for the app you opened again. |
| A crash | Turn an app down and end SoundNation in Task Manager. Start it again, then quit. | After the quit the app has its volume from before. |
| Signing out | Turn an app down and sign out of Windows without quitting. Sign in and look at the app in Windows' mixer. | It has its volume from before. |
| Uninstall | With the test build of section 7, turn an app down, end the test build in Task Manager, and uninstall it. Leave the app running. | The app has its volume from before. |

## 10. Keyboard and Narrator

**Why:** the tests press Tab through every page and dialog and check that everything has a name. What Narrator makes of it can only be heard.

Put the mouse aside. Turn Narrator on and off with Ctrl+Win+Enter; the last three rows are without it. Note anything that is read twice or in English words that are not ours, such as the names of the minimize, maximize and close buttons.

| Check | What to do | Pass |
|---|---|---|
| Pages | Press Tab until the list at the left has the focus. Go through it with Up and Down, press Enter on a page, and Tab through that page. Do this for every page. | Each control is read once, with its name, what it is, and its state. You always see where the focus is. |
| Tiles and tabs | Move through the tiles with the arrow keys, play one, and open its menu with Shift+F10. Do the same on a tab. | A tile is read with its name, its hotkey and whether it plays. Escape closes the menu, and you are back on the tile. |
| Dialogs | Press Delete on a tile, then Escape. Open the editor with F2 and go through its three tabs. In **Settings**, choose a backup and press **Restore...**. | The question is read with its title and text. Escape changes nothing, and you are back where you were. |
| Trim handles | On the editor's tab **Trim**, go to both handles and move them with the arrows, with Shift and with Ctrl. | Each is read as a slider with its name and time, and the new time after each step. |
| What comes by itself | Add two sound files. Search for something that is not there. Choose a hotkey and clear it. In **Settings**, press **Check now** (only an installed copy has it). Unplug your headset. | Narrator says how many sounds were added, that nothing was found, the new hotkey, what the check found, and that the headset is gone, without you going there. It says nothing while sounds start or play. |
| A message with a button | On a board, press Delete on a tile and then F6. Wait 15 seconds, and press Enter on **Put back**. | The message stays while the focus is in it, and the sound is back. |
| Writing | Give a sound the hotkey K. Write a word with K into the search box, and then into Notepad. | In SoundNation's own text boxes K only writes. In Notepad it also plays the sound, as it does in a game. |
| Contrast | Turn on a contrast theme with Left Alt+Left Shift+Print Screen and press Tab through two pages. | The focus is as easy to see as before. |

## 11. Mixer page

**Why:** the tests use the page with a mixer that only pretends, and check its pictures. How it feels in your hand, and what Narrator makes of it, needs a person.

Play music in a browser, and start a game and a voice chat. Every app that makes a sound is on the page **Mixer**, in one of the four strips.

| Check | What to do | Pass |
|---|---|---|
| Icons | Compare the apps on the page with Windows' volume mixer (**...** > **Open Windows' volume mixer**). | Each app has its own icon and a name you know, sharp also with Windows' scaling at 150% or more. |
| Faders | Drag a fader slowly, then fast. Click above and below its handle, and use the arrow keys. | The handle stays under the mouse, and the sound follows at once. |
| Meters | Let the music play, pause it, and minimise the window for a moment. | The meter beside the fader and the one of the app move with the music. They are empty soon after the pause. |
| Drag an app | Drag an app to another strip with the mouse. Do it again with the window as small as it gets, and with a finger if you have a touch screen. | The strip under the app has a frame, and the app is in it after you let go. A finger scrolls instead; a tap opens the app. |
| Narrator | Turn Narrator on with Ctrl+Win+Enter and press Tab through the page. Mute an app, open it with Enter, and choose another channel. | Each fader is read with its channel, its level and "Muted" if it is. The meters are never read. After the move you are on the same app in its new channel. |
| Mute everything | Press **Mute everything**, and once more. | Everything is silent, and it is impossible to miss. Afterwards your microphone is still muted, as the line at the top said. |

## 12. The small mixer, the mixer's hotkeys and the bar on the screen

**Why:** the tests open these windows without a screen. A program has checked on one screen that the bar takes no focus and lets clicks through. Real games, more screens and a held key need a person.

Play something in a browser and start a game. On the **Hotkeys** page, give **Game louder**, **Game quieter**, **Balance towards Chat** and **Mute everything, or end that** a key each.

| Check | What to do | Pass |
|---|---|---|
| Opening and closing | Left-click the tray icon, also when it is among the hidden icons. Click it again. Open it again and press Escape. Open it again and click somewhere else. | The small mixer appears at the icon, whole and beside the taskbar, and goes away each time. A second click never closes and opens it at once. |
| Taskbar elsewhere | If you use the taskbar at another edge, or let it hide by itself, do the check above there. | It appears at the icon and is whole. |
| Small mixer | Move each fader and the balance, and press each button. Look at the **Mixer** page afterwards. | You hear each change, and the page shows the same. **Open the mixer** and **Open SoundNation** open the window. |
| Keyboard | Press Win+B, go to the icon with the arrows and press Enter. Go through the small mixer with Tab and the arrows, with Narrator on. | The first fader has the focus, and Shift+Tab goes to the output. Each control is read with its name and its state. |
| Holding a key | Hold **Game quieter** for three seconds and let go. Hold it again and press Alt+Tab, let go, and come back. | The volume goes down in steps after a moment, and stops when you let go. It never goes on by itself. |
| In a game | In a game in a borderless window, press the four hotkeys, and the ones for the microphone. Press a mouse button in the game where the bar is. | A small bar near the bottom shows each change for a moment. The game keeps the keyboard and the mouse, does not minimize, and the click reaches it. |
| Exclusive full screen | Do the same in a game in exclusive full screen. | The volumes change and the game is not disturbed. The bar may not be seen. |
| Alt+Tab | Press Alt+Tab and look at the taskbar while the bar is shown. | The bar is in neither of them. |
| Two screens | If you have screens with different scaling, press a hotkey with a window in front on one, then on the other. Open the small mixer from the taskbar of each. | Both appear on the right screen, sharp, whole and in proportion. |
| Low-impact mode | Turn on **Low-impact mode** in **Settings**, start the app again, open the small mixer and press a hotkey. | Both look as before, without a black or see-through edge. |
| Turned off | On the **Hotkeys** page, turn off **Show changes on the screen** and press a hotkey. | The volume changes and no bar appears. The tones of the microphone's mute are still there. |

## 13. Switching the output

**Why:** switching the default device changes the sound of the whole PC, so no test and no try has ever done it. The tests pretend to be Windows. They only checked that the part of Windows that does it can be created and that its description agrees with other open programs. Do the first check before all others. If it fails, tell us and leave out the rest.

You need two devices on which you can listen, such as a headset and speakers. Leave any call. Note what Windows' **Settings** > **System** > **Sound** shows as the output, to choose it again if something goes wrong.

First, with nobody listening and quiet music in a browser. This moves the sound of every program to the device you name for two seconds and then puts it back:

```powershell
.\artifacts\lab\SoundNation.Lab.exe output show
.\artifacts\lab\SoundNation.Lab.exe output try --device "YOUR SPEAKERS" --yes-move-all-sound
```

| Check | What to do | Pass |
|---|---|---|
| The first switch | Run the two commands above with the headset as Windows' output. | The music moves to the speakers and comes back. The Lab says that Windows has the new device when read back at once, and at the end that everything is as it was. A virtual cable as the device is refused. |
| Interrupted | Run the second one again and press Ctrl+C while the music is on the speakers. Run it once more and close its window then. | Both times the music is back on the headset, and `output show` shows the same devices as before. |
| Choosing | At the top of the page **Mixer**, choose the speakers under **Output**. Open Windows' sound settings. | The music moves, and Windows shows the speakers. On the page **Devices**, **Your output** shows them too. |
| Going back | Press the arrow beside **Output**. | The music is on the headset again, and the arrow is gone. |
| Use now | On the page **Devices**, add both devices under **Quick switching** and press **Use now** at the speakers. Press **Stop using** there. | The music moves to the speakers and back. Both devices stay in the list. |
| SoundNation's sounds | Under **SoundNation's sounds** choose **Same as your output**, and choose the speakers in Windows' sound settings. Play a sound. Then choose the headset for them, and switch the output. | The first time you hear the sound on the speakers. After that the sounds stay on the headset. |
| Calls | In Windows, choose another device for calls (**More sound settings** > right-click > **Set as Default Communication Device**). Switch. Unplug the device for calls, switch again, and plug it in. Then make both the same and switch once more. | The device for calls stays the first time, and Windows gives calls back to it when it is plugged in. The last time it goes along. |
| Hotkey | Give **Switch output** a key on the **Hotkeys** page, and press it several times in a game, also fast. | The sound moves each time, and the small bar shows the name of the device. The game keeps the keyboard and the mouse. After fast presses the last name shown is the device in use. |
| Small mixer | Click the tray icon and choose the other device at the top. Do it with the keyboard too. | The list opens and the small mixer stays open. The sound moves. |
| Hearing yourself | Hear yourself on the headset, with **SoundNation's sounds** on **Same as your output**, and switch to the speakers. | Nothing howls. A message says that you no longer hear yourself. |
| Follow this order | Take all devices but one off the list, and look at **Follow this order**. Add the others again, put the headset first and turn it on. Unplug the headset, wait, and plug it in again. Do it with a Bluetooth headset too. | With one device the switch is grey. About two seconds after each change the sound is on the speakers, then on the headset, and a message says so. It does not jump back and forth. |
| Your choice stays | With the order on and the headset in use, choose the speakers by hand and wait a minute. | They stay, until a device comes or goes. |
| Your choice in Windows stays | With the order on and a third device, unplug the one in use and at once choose the third one in Windows. | It stays. If you were slower than two seconds, SoundNation may have switched before you, and your choice stays then too. |
| A wireless headset | Turn a headset with a USB receiver off and on. | If Windows still shows it as connected, nothing is switched, as the page says. |
| Another audio app | If you have SteelSeries Sonar, Wave Link, Razer Synapse or FxSound, open the page and switch. | One line names the app. If it switches back, SoundNation leaves it so. |
| After the quit | Switch, and quit SoundNation. | Windows keeps the device. |
| Your names | Rename the headset. Look at the page, the small mixer, the bar at the bottom of the soundboard, the setup, and Windows. | Your name is everywhere in SoundNation, but the setup and Windows still show Windows' name. **Use Windows' name** in the same dialog brings the old one back. |
| Narrator | Go through the card with Tab, open the menu of a device, move it down, and rename it. | Each button is read with its device. After the move you are on the same device. |

## 14. The device of an app

**Why:** the automated checks send a silent program of their own from one device to another. Real apps follow in their own ways, and some choose their device themselves.

You need two playback devices, such as a headset and speakers. Play music in a browser. Keep Windows' volume mixer open (Windows' settings, **System > Sound > Volume mixer**).

| Check | What to do | Pass |
|---|---|---|
| Choosing | Open the browser on the page **Mixer** and choose the other device under **Plays on**. Choose Windows' default again. | The music moves within about a second, both times. Windows shows the same device. |
| Dropping | Drag the browser on a device in the bar that appears. Do it again with the window as small as it gets, and from a strip further down. | The bar is never under the mouse when the drag begins. The music moves, and the app's card opens. |
| A game and a voice chat | Do the same with a running game, and with Discord. | They move, or the card says that they still play on the old device and what to do. After a restart they play on the new one, unless their own settings name a device. |
| It stays | Quit SoundNation. Restart the browser, then the PC. | The browser still plays on the device you chose. |
| Changed in Windows | Choose a device in SoundNation, and then another one in Windows' volume mixer. Open the app's card again. | The card shows the one from Windows, and it stays. |
| Unplugging | Send the browser to the headset and unplug that. Open the card. Plug the headset in again. | The card shows the headset as not connected, and the music goes on elsewhere. It comes back to the headset by itself. |
| Putting back | Send two apps to another device and close one of them. Press **...** > **Restore Windows audio...** and read the question. Open the closed app again. | The question says that one app gets its device back later. The other one moves at once. The closed app plays on its old device soon after it starts. |
| Uninstall | With the test build of section 7, send an app to another device and uninstall the test build while the app plays. | The app plays on its old device again. |

## 15. Voice effects

**Why:** the automated checks show that the effects do what their numbers say and that nothing said while muted comes out of them. Whether a voice sounds good, and how a real microphone behaves, only ears can tell.

You need your headset and your real microphone. Record on the cable's output ("CABLE Output") with Windows' Sound Recorder, or ask a friend in a Discord call to listen. In Discord, turn off its own noise suppression first (**User Settings > Voice & Video**), so that you do not hear that instead.

| Check | What to do | Pass |
|---|---|---|
| Each preset | Read the same few sentences with the effects off, and then with each preset. | Every preset sounds like you, and clearer than without. Nothing crackles, pumps or cuts off the start or end of a word. |
| Noise | With the preset **Clear voice**, type on your keyboard, let a fan run, and say nothing. Then speak while you type. | The noise is almost gone in the pauses. While you speak, your voice stays whole. |
| Gate | With the preset **Noisy room**, whisper, speak softly, and end sentences quietly. | Everything you say is heard to its end. Between sentences it is silent. |
| Loud | Shout, laugh and blow into the microphone. | It gets loud, but does not crackle. |
| Moving a slider | Speak without a pause and move every slider slowly and fast. | You hear the change and no clicks. |
| Turning effects on and off | Speak without a pause. Turn all effects off and on, then only noise suppression. | The voice stops for about a tenth of a second and comes back. No click, and no word from before is repeated. |
| Mute | With noise suppression on, count aloud, mute at "three", unmute at "six" and count on. Do it ten times, also with a wireless microphone. | Nothing between the mute and the unmute is heard. A wireless microphone may let through the last quarter of a second before the unmute. |
| Hearing yourself | Hear yourself with noise suppression on, and then off. | Your voice comes a little later with it, but you can still talk normally. |
| In a game | Play a demanding game for half an hour with **Clear voice** on, in a call. Then look at the glitch count in the settings. | Nobody hears gaps, and the count grows no faster than without effects. |

## 16. The Microphone page

**Why:** the automated checks look at every number and every call, but on a fake engine. Whether others really hear nothing during **Only for me**, and whether the sliders are easy to set by ear, only people can tell.

You need a microphone, headphones, a virtual cable, and a second person in a call, or a recording of the cable's other end. Do the setup first and put on the headphones.

| Check | What to do | Pass |
|---|---|---|
| Turning on | On the page **Microphone**, turn on **Voice effects**. | The preset is **Clear voice**, and the other person hears the difference. |
| Only for me | Say to the other person that you will be gone, and turn on **Only for me**. Speak, and change presets and sliders. | You hear each change at once. The other person hears nothing, not even a click or a word at the beginning. The top of the page says that only you hear yourself. |
| Its end | Turn it off. Turn it on again and go to another page. Then the same with the window minimised, and closed to the tray. | Each time the other person hears you again, and you no longer hear yourself. |
| Its end while muted | Mute yourself, turn on **Only for me**, speak, and turn it off. | The other person never hears you. |
| Mute | Turn it on and press the hotkey for the microphone while you speak. Then the same with **Mute everything**. Do both again after muting yourself first. | Each time it ends and you are muted. Only one more press of the hotkey unmutes you. |
| A lost device | Turn it on and unplug the headphones. Plug them in again. Do the same with the microphone, and with a wireless headset that you turn off. | A message says that you are muted now. The other person hears nothing until you unmute. |
| Switching the output | Turn it on and press the hotkey that switches the output. | The same. Nothing howls on the speakers. |
| Noise gate | Turn on **Noise gate** and speak as you usually do, then be silent. Set the slider as its text says. | The bar moves with your voice, and it is easy to see where to put the slider. Your room is not heard between the words, and no word loses its beginning. |
| Own preset | Change a slider, press **Undo the changes**, change it again and save it as a preset. Restart SoundNation. Rename the preset and delete it. | Everything is as you left it after the restart. After deleting, your voice sounds the same. |
| Narrator | Go through the card with Tab, with **Gain, low cut and equalizer** open, and move each slider with the arrow keys. | Each slider is read with its name and its value with the unit, such as "The noise gate opens at, -48 dB", also after each step. |

## 17. Profiles for games

**Why:** the automated checks use made-up programs and pretend to be Windows. Whether real games are recognised, and whether the sound of the PC really goes to a profile's device and back, only a person can try. Do section 13 first.

You need two games, one of them in full screen, a browser with quiet music, and two devices on which you can listen. Make a profile for each game on the page **Profiles**. Both have their own volumes. Give the first one the other device under **Play on**.

| Check | What to do | Pass |
|---|---|---|
| On | Start the first game and wait. | About a second after its window is in front, the page **Mixer** shows its profile. If it does not, look at how the game was started: a launcher or a store app can have another program in front. |
| Its own volumes | In the game, set the browser lower with the mixer's hotkeys. Quit the game and wait five seconds. Start it again. | The browser is as loud as before after the game, and lower again in it. |
| Switching away | Alt+Tab to the browser and back, fast and slowly. | The profile stays on. Neither the game nor the sound stutters. |
| Two games | Start the second game while the first one runs. Quit the second one. | Its profile takes over. After it, **Everyday** is on until you go back to the first game. |
| By hand | In the game, choose **Everyday** at the tray icon. Switch to the browser and back. Quit the game and start it again. | **Everyday** stays until the game has ended. The next time its profile goes on again. |
| Its device | Watch Windows' sound settings while the first game starts and after it has ended. Do it with calls on the same device, and on one of their own. | The sound of the PC moves to the profile's device, and after the game back to the one before. Calls and **You hear** go along only if they were on the same device. A message says so each time. |
| Your choice stays | While the game runs, choose another output in Windows. Quit the game. | Your choice stays. |
| Unplugged | Start the game with the profile's device unplugged. Then plug it in. | Nothing is switched by SoundNation, and the game has sound. |
| Unplugged later | Unplug the profile's device while the game runs, and plug it in again. Quit the game. | Everything plays on the device from before the game. |
| Quitting in between | Quit SoundNation while the game runs. Quit the game, and start SoundNation. | From the start the volumes are those of **Everyday**, and the sound is on the device from before. |
| A crash | While the game runs, end SoundNation in the Task Manager. Quit the game, and start SoundNation. | The same. |
| Hearing yourself | Hear yourself, with **SoundNation's sounds** on **Same as your output**, and start the first game. | Nothing howls, and you no longer hear yourself. |
| Another microphone | Give a profile its own microphone. Unplug the everyday one, unmuted, and start the game. | You are muted, and a message says why. After you unmute, others hear you through the profile's microphone. |
| Another microphone at the start | Unmute, quit SoundNation while the game runs, quit the game, and start SoundNation. | You are muted, and the line at the top of the window says why. |
| The board | Give a profile its own sound board, open one in the game, and search for a sound while the game ends. | The search stays. After it the board from before is open. |
| A protected game | Do the first check with a game that has an anti-cheat program. | The profile goes on, or it does not and nothing else happens. The game does not complain. |
| The log | Open `app.log` after these checks. | One line for each switch, with the reason. No name of a game, a profile or a device. |

## 18. The Profiles page

**Why:** the automated checks press every button, but on made-up programs. Whether somebody finds their game, and understands what a profile is without being told, only people can tell.

You need a game, a second program with a window, and Narrator for the last check. Best is somebody who has not seen the page before.

| Check | What to do | Pass |
|---|---|---|
| First look | Open the page **Profiles** without any profile. | It is clear what a profile is good for, and there is one button to press. |
| Finding the game | Start the game, go back to SoundNation with Alt+Tab and press **New profile**. | The game is at the top or close to it, with its own name and icon. SoundNation and Explorer are not in the list. The window does not freeze while it looks. |
| A file | Press **Choose a file...** and choose the game's program. | Windows' own dialog opens in front and shows only programs. The game is then first in the list and chosen. |
| Turning it on by hand | Press **Use now**, move sliders on the page **Mixer**, and choose **Everyday** in the list at the top. Then choose the profile again, there and at the tray icon. | The sliders jump to what they were each time, and what you hear follows. Page, mixer and tray icon show the same profile. |
| Keeping it on | Start the game and open the page. Press **Keep on after the game**, and quit the game. | The profile stays on. |
| Turning on a part | While music plays, turn on all five switches of the profile that is on. | Nothing that you hear changes at that moment. |
| From the mixer | While the game has sound, click it in the channel **Game** and press **New profile for this app**. | The page opens on the new profile, which has the game's name. |
| Another program's game | Add the game to a second profile. | The list says which profile it belongs to and that it moves. Afterwards only the second one has it. |
| A missing device | Choose a Bluetooth headset at **Play on** and turn it off. | It stays chosen and says that it is not connected. |
| Narrator | Go through the page and through **New profile** with Tab and the arrow keys only. Delete a profile. | Each profile is read with its name, its games and whether it is on; each switch with its explanation. After deleting, Narrator reads the profile that is selected now. |

## 19. The voice changer

**Why:** the automated checks used a made-up voice changer that makes no sound, and folder windows that nobody sees. How the changed voice sounds, whether the tones can be told apart in a game, and whether somebody understands the card without help, only a person can tell.

You need a PC with an NVIDIA graphics card, the folder of RVC, two voices of which one has an index, headphones, and somebody in a voice call who listens. Best is somebody who has not seen the card before.

| Check | What to do | Pass |
|---|---|---|
| First look | Open the page **Microphone** without an engine. | It is clear what the voice changer does, what it needs, and what to press. |
| The wrong folder | Press **Choose the engine's folder...** and choose a folder with something else. | Windows' own window opens in front. The message says what was looked for, and nothing has changed. |
| The engine | Choose the folder of RVC, or the one it is in. Read the question before you press **Allow**. | You can say in your own words what is allowed. A ring turns until the engine is ready, and the window does not freeze. |
| Adding voices | Press **Add a voice...** and add one from its file, and several from a folder. Press **Cancel** while a large one is copied. | The file window shows only .pth files. The bar moves. After Cancel, the voices that were complete are there, and no part of another one. |
| Turning it on | Turn it on in the call and speak at once. Turn it off again. | The listener hears nothing at first, then the changed voice, and your real one only after you turned it off. The card and the line at the top of the page say the same at each moment. |
| The tones | Set the hotkey **Changed voice on or off** and use it in a game, without looking at SoundNation. Mute and unmute too. | You can tell the four tones apart, and they are equally loud. The listener hears none of them. The bar on the screen shows **Loading...** when you turn it on, and **Off** afterwards. |
| The engine ends | While you speak, end the engine (python.exe) in the Task Manager. | You hear the falling tone, and a message says that nobody hears you. The listener never hears your real voice. After a few seconds the engine is back by itself, with the tone for the changed voice, and the message is gone. |
| The sliders | Speak while you move **Pitch**, **Accent** and, under **More settings**, **Voice size** and **Loudness**. Then press **Undo the changes**. | Each does what the words below it say. To the right, **Voice size** sounds like a larger person. Afterwards it sounds as before. |
| Too much to do | Speak while a game takes all of the graphics card, with **Shorter delay** on. Look at the page **Microphone** after the listener has heard gaps. | The card says that parts of your voice are missing, and what to do. It goes back to **Ready** by itself some seconds after the last gap. |
| The costs | Play a game with **Shorter delay** off and on, and look at the graphics card and the memory in the Task Manager with **Keep it ready** off and on. | The delay, the load and the memory are about what the card says. |
| Removing the engine | Press **Remove...** while the voice changer is on. | You are muted. The files of RVC and your voices are still there. |
| Narrator | Go through the card with Tab and the arrow keys only, while the voice loads and after an error. Add, rename and delete a voice. | Each slider is read with its name and unit, such as "+3 semitones". Loading, ready and errors are read without moving there. After each dialog the focus is back in the card. |

## 20. Getting the engine and voices

**Why:** the automated checks used a server and an engine that were made up. Whether the real download works on another PC and in another network, whether the time that it says is about right, and whether somebody knows what they agree to, only a person can tell.

You need a PC with an NVIDIA graphics card, an internet connection, and 9 GB of free space on an SSD. A second PC without such a card is good for the first check.

| Check | What to do | Pass |
|---|---|---|
| No suitable card | Press **Get the engine...** on a PC without an NVIDIA graphics card. | A message says what is needed. Nothing is downloaded. |
| What you agree to | Press **Get the engine...** and read the window. Open **Where it comes from and its licenses**. | You can say in your own words what is downloaded, from where, how much, and where it goes. The links open in the browser. |
| Another place | Press **Change...** and choose, one after the other, a folder on a USB stick or a network drive, one in OneDrive, and one on another drive of this PC. | The window says why the first ones do not do, and **Download** cannot be pressed. The last one is taken. |
| The download | Press **Download**. Play a game or watch a video meanwhile. | The bar moves, and the time that is left is about right after a minute. The PC stays as fast as before. The connection has something left for others. |
| Stopping | Press **Pause** in the middle and **Continue** some minutes later. Quit SoundNation in the middle and start it again. | It says how much is there. It goes on from there, and never by itself. |
| No connection | Turn the network off for a minute, and then for five. | After the short one it goes on by itself. After the long one it says that there is no connection, and **Try again** goes on from where it was. |
| Free voices | Press **Free voices...** while the engine is still being downloaded, and choose two. | The window says whose voices they are. The bar moves, and both are in the list afterwards. |
| Ready | Look at another page, or leave SoundNation in the tray until the download is done. | A message says that the engine is ready. The voice changer can be turned on, and the changed voice is right ([check 19](#19-the-voice-changer)). |
| Removing it | Press **Remove...**. | The question says that the engine is deleted and how much space that frees. Afterwards the folder is gone, and the voices are still there. |
| Uninstalling | Get the engine once more and uninstall SoundNation. | The engine's folder is gone, also from another drive. |
| Narrator | Go through both windows and the download with the keyboard only. | The place, the reason why a folder does not do, and the end of each step are read. The bar is not read all the time. |
