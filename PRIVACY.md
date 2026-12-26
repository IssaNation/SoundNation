# Privacy

> **This page describes the design SoundNation is being built to.** Nothing has been released yet. Before the first release, this page will be checked against what the app actually does, and corrected where they differ.

## Summary

- No account. You never sign up or sign in.
- No telemetry, no analytics and no crash upload.
- Your settings, sounds and logs stay on your PC.
- By itself, SoundNation makes only one kind of network request: an optional update check to GitHub. It asks you first, and you can turn it off at any time.
- The engine and the free voices of the voice changer are downloaded only when you press the button for it. Your voice is never sent anywhere.

## What is stored, and where

Everything SoundNation stores is on your own PC:

| What | Where |
|---|---|
| Settings | `%APPDATA%\SoundNation` |
| Your sound library and boards | `%LOCALAPPDATA%\SoundNation` |
| The voices you added for the voice changer | `%LOCALAPPDATA%\SoundNation` |
| The engine of the voice changer, if SoundNation downloaded it | `%LOCALAPPDATA%\SoundNation\VoiceEngine`, or a folder named `SoundNation voice engine` in the place you chose |
| Backups of your settings and the list of your sounds and boards | `%LOCALAPPDATA%\SoundNation` |
| Which apps' volume and device the mixer changed | `%LOCALAPPDATA%\SoundNation` |
| Logs | `%LOCALAPPDATA%\SoundNation` |

In portable mode, all of this is kept beside the SoundNation program file (the `.exe`) instead, and nothing is written to the folders above.

If you turn on "Start with Windows", SoundNation adds one entry with the path of its program file to your account's list of startup programs in the Windows registry. That is also so in portable mode. Turning it off, or uninstalling, removes the entry. To remove a portable copy, turn it off first.

The settings include the audio devices you chose: the ID Windows gives each one, and its name, to show it while it is unplugged. A device's name can contain a person's name, such as "Anna's headphones", and so can a name you give a device yourself. The order of your output devices is kept in the same way. The settings also include the size of the window. If the settings cannot be saved after you muted the microphone, turned it off, or turned the voice changer on, a small file named `microphone-silenced` in the settings or library folder remembers only that, and is deleted once the settings are saved.

The mixer changes the volume of other apps in Windows, and the device they play on if you choose one. The settings, and so their backups, have the file names of the programs you set a level for, moved or left alone, such as `discord.exe`. The same is so for the programs of your profiles, together with the names you give the profiles. A file named `mixer-journal.json` has the programs whose volume SoundNation has changed, with their names and folders, the name and ID of the audio device, and their volume before. It is there to give them their volume back, also after a crash. An app's entry goes some seconds after that is done, or at the next start of SoundNation if you quit in between. Beside it, a file with `.bak` at its end has what it was before its last change, for the case that it is damaged, and goes when nothing is left to give back. A journal that could not be read stays there with `unreadable` in its name, until you delete it. Both stay on this PC. A file named `mixer-devices.json` does the same for the devices: it has the names and folders of the programs you sent to another device, and the IDs of the devices they had and have. An entry goes when the program has its old device again, when you choose another one in Windows, or when you choose to keep the new one. No log and no diagnostics have the name of a program.

When you import a sound, SoundNation copies the file into its library folder. The library also stores the file's original name and the date and time you added the sound, but not the folder it came from. SoundNation never changes or deletes the original.

SoundNation backs up the settings and the list of sounds and boards by itself: at the first start of a day after something changed, before another version uses them, and before you restore a backup. It keeps up to 15 of these backups in the `Backups` folder. They hold what the settings and the list of your sounds hold, including the names of the files you imported, but not the sounds themselves.

When you remove a sound, it disappears from the library at once, but its copy stays as long as a backup names it, so that you can go back. That can be weeks. **Delete backups...** in the settings deletes all backups at once. SoundNation also keeps the previous save of the library, so the copy and the file's name stay until you have made another change to the library after removing the sound. At the first start after nothing names the copy any more, SoundNation deletes it. It deletes nothing at a start where it had to repair or recover the library. If it could not read a library file, or not take over all of its sounds, or the file was missing, it keeps a copy of the library file in the library folder with `unreadable` in its name, and deletes no copies of sounds until you delete that file. It also deletes none while the file of a sound in the library is missing or a backup cannot be read. To remove a copy sooner, close SoundNation and delete the file from the `Library\Media` folder yourself.

A sound pack is a file you make with **Export as a pack** to give sounds to others. It holds the complete files of its sounds, with everything written in them, such as titles and pictures, and the parts you cut off. The sounds have the names you see on the tiles; those are the names of the files unless you changed them. It does not hold your hotkeys, favorites, or when you added the sounds. Your name is in it only if you type it. SoundNation sends packs nowhere.

Logs record what the app did. They are never sent anywhere, and are limited to about 1 MB each.

- `app.log` has when SoundNation started and stopped, whether each of its devices works, gaps in the sound, the number of your sounds and boards, what the engine of the voice changer reports, and errors. It has no names of sounds, files or devices, no folders and no keys.
- `updates.log` has the update checks and downloads. Its errors are written as Windows and GitHub report them, so they can contain a folder or an address.

"Copy diagnostics" in Settings copies a summary to your clipboard, so that you can paste it into a bug report yourself: the versions of SoundNation, Windows and .NET, how your devices are doing without their names, the sound settings, the number of sounds and boards, and the last 100 lines of `app.log`. Your user name, the name of your PC and your profile folder are replaced should they be in it. Read it all the same before you share it.

Uninstalling SoundNation removes the program but keeps your settings and library, so that a reinstall finds them. The engine of the voice changer is deleted if SoundNation downloaded it, wherever you put it; one that you brought yourself stays. If it was in use at that moment, or the disk was too slow, something of it can be left: then delete the folder `VoiceEngine` or `SoundNation voice engine` yourself. It also gives the apps their volume back, and their device to those that have sound at that moment. It cannot reach an app that was closed after a crash of SoundNation; set its volume in Windows' volume mixer. An app that was not running, or whose old device was not connected, keeps the device you chose for it; change that in Windows' settings under **System > Sound > Volume mixer**. To remove everything, delete the folders listed above.

## Network

SoundNation makes network requests for two things: the optional update check, and downloading the engine and voices of the voice changer when you ask for it.

### Updates

- **Where it goes:** to GitHub only. Each check asks `api.github.com` for the newest releases of this repository (up to 10), and then reads a small feed file (`releases.win.json`) from each of them. When an update is downloaded, the update file comes from the same releases. All of these requests go to `github.com` or `api.github.com`, which may redirect them to GitHub's own file servers.
- **What it reveals:** your IP address, and which version of SoundNation you have (the update files it downloads depend on your version). GitHub sees this in the same way as for any download from GitHub. GitHub's own [privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) applies to that request.
- **You decide first:** nothing is checked until you have answered whether SoundNation may look for updates. The last step of the setup asks it, with "tell me when there is a new version" selected. If you skipped the setup, or your settings had to be reset because their file could not be read, a line at the top of the window asks.
- **How often:** once you have said yes, at most once a day, and never in the first minute after SoundNation starts. Changing the update channel also checks at once.
- **How to turn it off:** choose Off under Updates in Settings. SoundNation then makes no network requests by itself at all. The buttons "Check now" and "Download" work in every mode, also before you have answered, and make the requests described here when you press them.
- The portable zip has no updater and never makes these requests.

### The engine and voices of the voice changer

The voice changer needs a program that is not part of SoundNation. If you do not have it, SoundNation can download it, and free voices as well.

- **When:** only after you press **Download** in the window that says what is downloaded, from where and how much. If the download is stopped, or SoundNation is closed, it goes on only when you press **Continue**. Without that, the voice changer makes no requests.
- **Where it goes:** to the places where the makers of the parts publish them. For the engine these are `www.python.org`, `download.pytorch.org`, `files.pythonhosted.org` (the Python packages), `raw.githubusercontent.com` (GitHub) and `huggingface.co`. The voices come from `huggingface.co`. These may redirect the requests to file servers of their own.
- **What it reveals:** your IP address, that the request comes from SoundNation, and which files you download, so also which voices. There are no cookies and there is no number that belongs to you or your PC. Each of these places has its own privacy policy.
- **What is checked:** SoundNation knows the size and the SHA256 of every file, and uses none that differs.
- **On your PC:** SoundNation asks the driver of your graphics card which card you have and whether it is good enough. That is not stored and not sent.

### Nothing else

SoundNation does not load ads, web fonts, news or any other online content. Links in the app, such as the VB-CABLE download page, open in your web browser only when you click them.

## Voice changer

The voice changer works on your PC. Your voice goes from SoundNation to the engine's process and back, is not saved, and is sent nowhere. Windows runs that process shut off from the network and from your files. It can read the engine's folder, for which you give the permission when you choose or download it, and the files of the voice that is in use. Only once, right after a download, the engine's Python runs outside of that, to prepare the scripts it came with; none of these scripts runs then. SoundNation takes the permission back when you remove the engine, choose another one, or uninstall SoundNation. An engine that SoundNation downloaded is deleted when you remove it. If you put files of your own into its folder, they are moved into a folder named `Your files` beside it.

When you add a voice, SoundNation copies its files into its own folder, together with its name, how it is used, and where it is from if you write that down. The copy stays until you delete the voice. No backup and no sound pack has it. A free voice also has its license there. The settings have the folder of the engine, the place you chose for a downloaded one, which voice is chosen, and how you changed the use of each voice. "Copy diagnostics" says whether the voice changer is on and how it is doing, without the names of voices or folders.

## Hotkeys

SoundNation watches the keyboard and mouse buttons through Windows Raw Input, so that hotkeys work while a game has focus. Only keys bound to an action are acted on. All other input is ignored as it arrives. No keystrokes are recorded, logged or stored. Nothing is loaded into games or other apps.

## Programs and games

Once one of your profiles has a program, SoundNation looks at which program has the window in front, to turn the profile on and off with its game. The mixer does so too, while an app makes sound of which it does not know whether it is a game. SoundNation looks at the program's file, the size of its window, and whether the program still runs. It does not read what a window shows. The windows that are open are only looked through for the list from which you choose a program for a profile. None of this is logged or stored, except for the programs you choose, and nothing of it leaves your PC.

## Microphone

SoundNation opens your microphone only while a feature that needs it is on, such as sending your voice through to the virtual cable. Windows shows its microphone-in-use indicator while the microphone is open. Microphone audio is not saved. The voice effects, noise suppression included, work on your PC and need no internet. Their settings, and the presets you save with their names, are part of the settings. A feature to record a new sound from the microphone is planned for later; it will record only when you start it, and save only where you choose.

## Changes to this page

Changes to this page are made in this file, so the repository history shows every change.
