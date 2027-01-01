# Security

No program can promise to be unhackable. This page says what TaskAlert can do, what it can't, and what it can't protect you from.

## Where to get it

The only official downloads are on [this repository's Releases page](https://github.com/RetchERez/TaskAlert/releases), or you can [build your own copy](README.md#build-from-source). If you find TaskAlert.exe anywhere else, don't run it.

The program has no code-signing certificate, so Windows may warn about an unknown publisher. Each release lists the SHA-256 of its files; to check yours, run `Get-FileHash TaskAlert.exe` in PowerShell and compare.

From version 1.3 on, GitHub builds the files from the source here and keeps a signed record of it. With [GitHub's command line tool](https://cli.github.com), `gh attestation verify TaskAlert.exe --repo RetchERez/TaskAlert` checks that your file is one of them.

## What it can do

- Read the names of buttons, links, sessions and chats in Claude's window, and the addresses of the page and its links to tell chats apart, through the accessibility interface Windows has for screen readers
- Read Claude Code's logs in `%USERPROFILE%\.claude\projects`
- Read the status of running Claude Code sessions, from the `.json` files in `%USERPROFILE%\.claude\sessions`. The `.key` files beside them are never opened
- Look up which window a terminal session is in, and bring it forward when you ask for it
- Read the names of browser windows, to hide names while one is sharing your screen
- Read Codex's logs in `%USERPROFILE%\.codex\sessions`, the task names in `session_index.jsonl`, and one entry of the database `.codex-global-state.sqlite` that says which task is open
- Read the names and status in the chat list of ChatGPT's window, the name of the open chat and the names of its buttons, through the same interface
- Open a session or chat in Claude, by clicking it in Claude's list (for a chat, after going to the Chat tab and opening the sidebar if need be), a chat in ChatGPT, by clicking it in ChatGPT's list (if it isn't shown, under "Show more" or in a closed folder), or a task in ChatGPT, through the `codex://` link ChatGPT registers with Windows. Only when you ask for it
- Ask Windows to say when one keyboard shortcut is pressed, if you set one. Windows tells it about that combination only, never about other keys. The box where you set it sees keys only while you're in it
- Write its own files in `%LOCALAPPDATA%\TaskAlert`, and its startup, Start menu and uninstall entries for your Windows user
- Start itself, Notepad, Explorer and Windows' taskbar settings, and Windows' command prompt to finish uninstalling
- Turn on Windows 10's "Always show all icons" option and restart Explorer, after asking you

Claude's and ChatGPT's logs contain your chats, and TaskAlert has to open them to see the status. It only looks in them for names and for signs that something started, ended or asked you a question. It opens both apps' files for reading only.

## What it can't do

- **Go online.** It has no networking code, and every build is checked for known networking code, addresses and libraries. The optional deck plugins connect only to the deck's own app on the same PC (127.0.0.1)
- **Spy.** It has no code to record your keys, read your clipboard, take pictures of your screen, or look up your hardware or network. Every build is checked against a [short list](tools/check-offline.ps1) of the only Windows functions it may use
- **Change what an app does.** It never writes to Claude's or ChatGPT's files or settings. The one app it can add something to is your deck's: the plugin, and on a Ulanzi deck a page of keys unless you untick that, only when you click **Set Up** in **Set Up My Deck...**. The plugin's files are inside TaskAlert.exe, so nothing is downloaded
- **Change things for other users.** It never asks for administrator rights

One item on that list can send mouse input. When you press a deck key, TaskAlert sends an empty mouse event, which moves and clicks nothing, because Windows otherwise won't let it bring the app to the front.

## What its files hold

- **Names** of the sessions, tasks and chats with pets, and of ones you mute or keep. Windows encrypts them for your Windows account (DPAPI), so another user, or someone with a copy of the files, can't read them
- **Your settings**, in plain text. They hold no passwords, and no setting can start a program
- **Key pictures**, only with a deck plugin installed. They show shortened names unless names are hidden. Encrypted if TaskAlert is installed and the plugin is version 1.3 or newer. The Ulanzi plugin also reads Ulanzi Studio's page files, only to find which page its own keys are on. The plugin gets the key by starting `TaskAlert.exe /deckkey`, which only works in your Windows account
- **A log**, only if you turn one on. It leaves names out unless you choose to have them there, and it turns itself off and is deleted after 7 days unless you pick another time
- **A troubleshooting report**, only if you run the scan. It has no session names or chat text, and is deleted the next time TaskAlert starts

What was said in a session or task is never saved. The [README](README.md#privacy) lists every file.

Windows may keep pop-ups, with the names in them, in its own notification history, even after you uninstall. Private Mode keeps names out of new ones; they're also left out while the PC is locked.

Windows can remember the hover text of tray icons, so each new pet first appears as "TaskAlert" and not under its name.

You can see and clear what's saved in **Settings... > Privacy**. Uninstalling deletes the whole folder.

## What it can't protect you from

- **Someone already in your Windows account.** They can change this app's files, as they can any of yours, and a program running as you can read the encrypted names, because Windows unlocks them for your account
- **A copy from somewhere else**
- **An update of Claude or ChatGPT** that changes what TaskAlert relies on. Colors can be wrong until TaskAlert is updated, so don't depend on them for anything where a mistake would do harm

## How it's tested

Every build checks that Windows' memory protections (DEP, and ASLR with high entropy) are turned on for the program. It then replays made-up logs, feeds the app damaged and hostile files, and looks for networking and spying code. Run `build.ps1` to do the same yourself.

## Report a problem

For a security problem, use [private reporting](https://github.com/RetchERez/TaskAlert/security/advisories/new). For anything else, please [open an issue](https://github.com/RetchERez/TaskAlert/issues).
