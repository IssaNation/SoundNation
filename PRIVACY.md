# Privacy

> **This page describes the design SoundNation is being built to.** Nothing has been released yet. Before the first release, this page will be checked against what the app actually does, and corrected where they differ.

## Summary

- No account. You never sign up or sign in.
- No telemetry, no analytics and no crash upload.
- Your settings, sounds and logs stay on your PC.
- The only network request is an optional update check to GitHub. You can turn it off.

## What is stored, and where

Everything SoundNation stores is on your own PC:

| What | Where |
|---|---|
| Settings | `%APPDATA%\SoundNation` |
| Your sound library and boards | `%LOCALAPPDATA%\SoundNation` |
| Logs | `%LOCALAPPDATA%\SoundNation` |

In portable mode, all of this is kept beside the SoundNation program file (the `.exe`) instead, and nothing is written to the folders above.

The settings include the audio devices you chose: the ID Windows gives each one, and its name, to show it while it is unplugged. A device's name can contain a person's name, such as "Anna's headphones". They also include the size of the window. If the settings cannot be saved after you muted the microphone or turned it off, a small file named `microphone-silenced` in the settings or library folder remembers only that, and is deleted once the settings are saved.

When you import a sound, SoundNation copies the file into its library folder. The library also stores the file's original name and the date and time you added the sound, but not the folder it came from. SoundNation never changes or deletes the original.

When you remove a sound, it disappears from the library at once, but its copy is not deleted at that moment. SoundNation keeps the previous save of the library as a backup, so the copy and the file's name stay until you have made another change to the library after removing the sound. The next time SoundNation starts after that, it deletes the copy. It deletes nothing at a start where it had to repair or recover the library. If it could not read a library file, or not take over all of its sounds, or the file was missing, it keeps a copy of the library file in the library folder with `unreadable` in its name, and deletes no copies of sounds until you delete that file. It also deletes none while the file of a sound in the library is missing. To remove a copy sooner, close SoundNation and delete the file from the `Library\Media` folder yourself.

Logs record what the app did, such as which audio devices it opened and any errors. They are never sent anywhere. A planned "Copy diagnostics" button copies a summary to your clipboard so that you can paste it into a bug report yourself. Read it before you share it.

Uninstalling SoundNation removes the program but keeps your settings and library, so that a reinstall finds them. To remove everything, delete the folders listed above.

## Network

The only network request SoundNation makes is the optional update check.

- **Where it goes:** to GitHub only. Each check asks `api.github.com` for the newest releases of this repository (up to 10), and then reads a small feed file (`releases.win.json`) from each of them. When an update is downloaded, the update file comes from the same releases. All of these requests go to `github.com` or `api.github.com`, which may redirect them to GitHub's own file servers.
- **What it reveals:** your IP address, and which version of SoundNation you have (the update files it downloads depend on your version). GitHub sees this in the same way as for any download from GitHub. GitHub's own [privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) applies to that request.
- **How to turn it off:** updates have three modes: Off, Notify and Automatic. The app asks you at first run, with Notify selected. With Off, SoundNation makes no network requests at all. The portable zip has no updater and makes no requests.

SoundNation does not load ads, web fonts, news or any other online content. Links in the app, such as the VB-CABLE download page, open in your web browser only when you click them.

A later version will add a voice changer. Its engine is large and will be downloaded only when you turn the voice changer on. This page will be updated to describe that download before the feature ships.

## Hotkeys

SoundNation watches the keyboard and mouse buttons through Windows Raw Input, so that hotkeys work while a game has focus. Only keys bound to an action are acted on. All other input is ignored as it arrives. No keystrokes are recorded, logged or stored. Nothing is loaded into games or other apps.

## Microphone

SoundNation opens your microphone only while a feature that needs it is on, such as sending your voice through to the virtual cable. Windows shows its microphone-in-use indicator while the microphone is open. Microphone audio is not saved. A feature to record a new sound from the microphone is planned for later; it will record only when you start it, and save only where you choose.

## Changes to this page

Changes to this page are made in this file, so the repository history shows every change.
