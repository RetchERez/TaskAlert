<p align="center"><img src="docs/media/pets.gif" width="1000" alt="The five pets, TV robot, blob, cat, dog and duck, while working (yellow), needing you (red) and done (green)"></p>
<h1 align="center">TaskAlert</h1>
<p align="center">A little pixel pet by your clock for every Claude session and every ChatGPT task or chat, so you can see which are busy, which are done, and which are waiting on you.</p>
<p align="center"><a href="#install">Install</a> · <a href="#what-the-colors-mean">Colors</a> · <a href="#privacy">Privacy</a> · <a href="#limits">Limits</a> · <a href="#features">Features</a> · <a href="#options">Options</a> · <a href="#decks-optional">Decks</a> · <a href="#troubleshooting">Troubleshooting</a> · <a href="PRIVACY.md">Privacy Policy</a> · <a href="SECURITY.md">Security</a> · <a href="CHANGELOG.md">Changelog</a></p>

**It reads** the status of your sessions and tasks from files and windows on your PC. **It keeps** a few small files, with names encrypted and no log unless you turn one on. **It sends** nothing. [Every file, and how to check](#privacy).

For Windows 10 and 11. It follows two apps, and you can switch either one off:

| Pet | App | What gets a pet |
|---|---|---|
| A TV robot, unless you pick another | Claude desktop app, or Claude Code in a terminal | Each Claude Code session |
| A blob, unless you pick another | ChatGPT desktop app from the Microsoft Store | Each Codex task, and each ordinary chat you use |

Pick a pet for each app in the settings: TV Robot, Blob, Cat, Dog or Duck.

Ordinary Claude chats don't get pets. See [Limits](#limits).

> **Unofficial.** TaskAlert is not made by, affiliated with or endorsed by Anthropic or OpenAI. See [Disclaimer](#disclaimer).

## Install

1. Download **TaskAlert.exe** from the [latest release](https://github.com/RetchERez/TaskAlert/releases/latest), or [build it yourself](#build-from-source) with one command
2. Double-click it; if Windows says "Windows protected your PC" (the app isn't code-signed), click **More info**, then **Run anyway**
3. Click **Yes** to install
4. Pick what you want in the window that opens the first time

It installs for your Windows user only, starts with Windows, and adds a Start menu entry. Pets appear as soon as a session or task starts working.

To update, run the new TaskAlert.exe the same way; your settings and pets are kept.

**Windows 10** hides new tray icons behind the ^ arrow. Right-click a pet > **Settings... > Pets > Keep All Pets on the Taskbar...** turns on Windows' own "Always show all icons" option.

**Windows 11:** go to Settings > Personalization > Taskbar > Other system tray icons and turn on TaskAlert.

### Requirements

- Windows 10 or 11
- .NET Framework 4.8, which is already part of Windows 10 (version 1903 or newer) and Windows 11
- For Claude: the Claude desktop app, in English (TaskAlert looks for its English words, like "Running"), or Claude Code in a terminal, in a recent version
- For ChatGPT: the ChatGPT desktop app from the Microsoft Store, in English for ordinary chats

### Uninstall

Settings > Apps > **TaskAlert** > Uninstall, or right-click a pet > **Settings... > General > Uninstall...**. This removes the app, its startup entry, its Start menu shortcut and its settings. Deck plugins are removed in the deck's own app.

## What It Looks Like

<p><img src="docs/media/taskbar.png" alt="Three pets on a real taskbar, enlarged and sorted by color: two need you and one is working"></p>
<p><img src="docs/media/menu.png" alt="The right-click menu: the list of sessions and tasks, each with its pet, what it's doing and for how long"></p>
<p><img src="docs/media/settings-pets.png" alt="The Pets page of the settings, with a live preview at the top"> <img src="docs/media/settings-privacy.png" alt="The Privacy page of the settings"></p>

The names in these pictures are made up.

## What the Colors Mean

![Both pets working, needing you and done](assets/pets.png)

| Color | Means | The pet |
|---|---|---|
| Yellow | Working: it's replying, or helpers and commands it started are still running | Smiles and sways slowly |
| Red | Needs you: it's waiting for an answer or an approval | Moves to get your attention for 2 seconds, holds still for 2, and repeats |
| Green | Done: the reply and everything it started have finished | Happy, and never moves; can blink until you look, if you turn that on |
| Black | The apps are closed; one black pet stands in for all | Stands still |

### Other Colors

In **Settings... > Pets**, next to **Colors**:

| Set | Working | Needs You | Done |
|---|---|---|---|
| Standard | Yellow | Red | Green |
| High Contrast | Yellow | Magenta | Blue |
| Red-Green Color Blind | Yellow | Orange | Blue |
| Blue-Yellow Color Blind | Cream | Red | Teal |
| No Color Vision | Gray | White | Dark gray |
| Your Own Colors | You pick | You pick | You pick |

The sets for color blindness were compared in a simulation of each kind of color vision, not tested with people who have it; if one doesn't work for you, please open an issue. Each state also has its own face and its own way of moving, so color is never the only sign.

## Privacy

TaskAlert is made for people who don't want one more program looking over their shoulder.

**Claude's and ChatGPT's logs contain your chats, and TaskAlert has to open them to see the status.** It looks in them for names and for signs that something started, ended or asked you a question. It never saves, shows or sends what was said.

| | |
|---|---|
| **Reads for Claude** | The names of buttons and sessions in Claude's window, through the interface Windows has for screen readers; Claude Code's logs in `%USERPROFILE%\.claude\projects`; its list of running sessions, the `.json` files in `%USERPROFILE%\.claude\sessions`; Claude's version number |
| **Reads for ChatGPT** | The names and status in the chat list of ChatGPT's window, the name of the open chat and whether it has a Stop button, through the interface Windows has for screen readers, but not the text of the chat; Codex's logs in `%USERPROFILE%\.codex\sessions`; the task names in `session_index.jsonl`; one entry of `.codex-global-state.sqlite` that says which task is open |
| **Reads in Windows** | Which of the two apps is running or in front; your Windows version; a few settings, such as whether animations are on and whether TaskAlert starts with Windows; whether a deck plugin is installed; which window a terminal session is in; the names of browser windows, to notice when one is sharing your screen |
| **Keeps** | A few small files on your PC, listed below |
| **Sends** | Nothing, to anyone; there are no accounts, telemetry, update checks or crash reports of its own |

Both apps' files are opened for reading only. Turn an app off in **Settings... > Pets** and TaskAlert stops following it.

### What It Keeps on Disk

Everything is in `%LOCALAPPDATA%\TaskAlert`, and uninstalling deletes that folder, or tells you if it couldn't. Besides these, there's only the installed program itself, its Start menu shortcut, and its startup and uninstall entries in Windows.

| File | What's in it | When it's deleted |
|---|---|---|
| `settings.ini` | Your settings; the names of sessions you mute or keep, encrypted | When you uninstall; **Clear Saved Data...** empties the names |
| `pets.txt` | The names of sessions, tasks and chats with pets, encrypted, so the pets come back after a restart | **Clear Saved Data...**; a name goes when its pet does |
| `log.txt`, `log.old.txt` | Events such as color changes, clicks and errors. **Off by default.** When on, it leaves names out unless you want them, writes a repeated error at most once an hour, and stays under about 400 KB | When you turn it off, and by itself 7 days after you turned it on (you can change that) |
| `scan.txt` | The troubleshooting report, only if you run the scan; it holds no session names or chat text | The next time TaskAlert starts |
| `deck.json` | **Only with a deck plugin.** The pictures for the keys, with shortened session and task names unless names are hidden. Encrypted if TaskAlert is installed and the plugin is version 1.3 or newer | Emptied when you exit TaskAlert; deleted by **Clear Saved Data...**, and within seconds of TaskAlert running without a deck plugin |
| `deck.lock` | Only with a deck plugin: an empty file that shows the deck TaskAlert is running | When you exit TaskAlert |
| `deck-open.txt` | Only with a deck plugin: which key you pressed, without a name | Right after the key press |

The encryption is Windows' own (DPAPI), so only your Windows account can read the names. The deck pictures use AES, with a new key at every start that DPAPI protects. **Never Save Names** keeps the names of sessions, tasks and chats out of `settings.ini`, `pets.txt` and the log; a deck plugin still gets its pictures. **Settings... > Privacy** has **See What's Saved**, which opens the folder, and **Clear Saved Data...**.

**Private Mode** replaces names with "Session 1", "Session 2" and so on in everything TaskAlert shows or says: hover text, pop-ups, the voice, the menu and deck keys. It can't hide names in the apps' own windows, or in pop-ups Windows has already listed in its notification center.

### Check It Yourself

- **Read the source.** It's all in [`src`](src), in plain C#; the deck plugin is one file, [`decks/app.js`](decks/app.js)
- **Build it** with [one command](#build-from-source) and run your own copy; nothing is downloaded
- **Run [`tools/check-offline.ps1`](tools/check-offline.ps1).** It looks inside the finished program for networking code, and for code that reads keys, the clipboard, the screen or the hardware; every build runs it and fails if it finds any. It guards against known ways, so read the source too:
  `powershell -ExecutionPolicy Bypass -File tools\check-offline.ps1 -Exe dist\TaskAlert.exe`
- **Watch it.** Windows' Resource Monitor (Network tab) shows no connections from TaskAlert.exe
- **Block it** with a firewall rule; everything keeps working

The [privacy policy](PRIVACY.md) says the same in one short page, and [SECURITY.md](SECURITY.md) says what TaskAlert can do and what it can't protect you from.

## Limits

TaskAlert reads what the two apps leave in view on your PC. Neither app has an official way to ask, so some things can't be seen.

**ChatGPT**

- Ordinary chats keep no log on your PC, so their status comes from ChatGPT's window: the chat you have open, and the ones its sidebar shows. The window can be behind others
- Clicking the pet of a chat the sidebar doesn't show looks for it under Show More and in closed folders, which can take a few seconds and leaves the part with that chat open
- A chat in a closed folder or under Show More is only seen while it's open. If you leave it while it works, its pet stays yellow until you open it again, for up to 30 minutes
- An ordinary chat gets its pet a few seconds after it starts to work, and only if TaskAlert is running at the time
- While ChatGPT is minimized or its sidebar is closed, the pet of a chat may stay as it was, and after 30 minutes a yellow one goes away until the list can be seen again
- Chats are told apart by name, so two with the same name share a pet
- Ordinary chats need the ChatGPT app in English, Codex tasks don't
- Prompts asking you to approve a shell command don't show in Codex's logs, so a task waiting for one may stay yellow instead of turning red
- A task that finished before TaskAlert started gets a pet if that was in the 3 hours before, or if it's your latest one from the last 24 hours; older ones, and any from before you signed in to Windows, don't
- Question cards turn the pet red, and so does a reply that ends with a question mark, for up to 24 hours or until you write back
- A task that writes nothing to its log for 30 minutes is taken to be finished

**Claude**

- Only Claude Code sessions get pets, ordinary Claude chats don't
- A session in a terminal gets its pet once it has something to do, and loses it when the session ends
- Clicking its pet brings the terminal window forward, but can't pick the right tab in it
- Claude Code inside WSL or on another computer isn't seen
- An approval prompt can only be seen in Claude's window, and Claude stops updating that for other programs while it's minimized; keep the window open behind others if you want to be told about approvals
- Sessions running in the cloud keep no log on your PC, so their pets catch up when Claude's session list is in view again

An update of either app can change what TaskAlert relies on. Don't depend on a pet's color for anything where a mistake would do harm.

## Features

**See everything at a glance**

- One pet per session or task on the taskbar; its shape says which app, its color says what it's doing
- Knows about helpers and background commands, so a pet only turns green when what it started has finished too
- Keeps up while the apps are minimized
- Shows what finished shortly before you started it, too
- Hover a pet for its name, its app, what it's doing and for how long
- Add a summary pet for everything, if you like (off by default)

**Get told when it matters**

- Pop-ups and soft chimes when something is done or needs you
- Finished pets can blink until you look, and the sound can repeat until then (both off by default)
- Spoken alerts, like "My Project is done", in any voice installed in Windows (off by default)
- Separate volume for the chimes and the voice
- Quiet hours, a one-hour pause, and mute for single sessions and tasks

**Get there in one click**

- Click a pet or its pop-up to open that session or task, or the terminal it runs in
- **Open the Next One That Needs You** goes straight to whatever is waiting
- Right-click any pet for a list of everything, with what each one is doing
- Put your pets on the keys of an Elgato Stream Deck, a Stream Dock or a Ulanzi deck; press one to open it

**Make it yours**

- Five pets: TV Robot, Blob, Cat, Dog and Duck; one for each app
- A live preview shows every pet, color and movement as you pick it
- While working: move gently, pulse or stay still
- When it needs you: get your attention, pulse or stay still
- Five sets of colors, three of them for color blindness, or your own three
- Sort by color, close or keep single pets, or let finished ones go away by themselves
- The pets start out still if animations are turned off in Windows, and they stop moving, on deck keys too, while your PC is locked

**Private and light**

- Never goes online: no networking code, no telemetry, no accounts, no update checks
- Private Mode shows "Session 1" instead of names, for when you share your screen
- While Chrome, Edge or a similar browser shares your screen or a window, names are hidden by themselves
- Names can be kept in memory only, and never saved
- While your PC is locked, pop-ups, the voice and deck keys leave names out by themselves
- No log unless you turn one on
- Saved names are encrypted for your Windows account
- Installs for your Windows user only, without admin rights; uninstalls cleanly

## Options

Right-click any pet for its menu; **Settings...** opens the rest. Changes are saved right away.

<!-- Screenshot of the settings window goes here (made-up session names only). -->

<details>
<summary><b>Everything in the right-click menu</b></summary>

- **Exit TaskAlert** asks before closing; it sits at the top, away from the cursor
- **Open Claude** and **Open ChatGPT**
- **Open the Next One That Needs You**: the one that has waited longest; it's the last item, right by the cursor
- **Pause Alerts for 1 Hour**: no pop-ups, sounds or voice until then; click it again to end the pause
- **Private Mode**: shows "Session 1" instead of names
- **Remove Finished Pets**
- **The list**: everything with a pet, in its color, with what it's doing and for how long; click one to open it; pets you closed are listed too, and clicking one shows it again
- **Close This Pet**: hides just that pet until its session or task changes state, for example starts working again
- **Mute This Session** or **Mute This Task**: keeps the pet and its colors, but no pop-ups, sounds or voice for it
- **Keep This Pet**: **Remove Finished Pets** leaves it alone

</details>

<details>
<summary><b>Everything in the settings window</b></summary>

- **Alerts:** show a pop-up; play a sound, with its volume; repeat it every 10 seconds until you look at what finished (off by default); say it out loud (off by default), with a choice of voice and its own volume; stay quiet while you're in that app; quiet hours between two times you pick (off by default), for the sounds only or for pop-ups too; unmute everything
- **Pets:** a live preview of everything you pick; a pet for each app; colors, ready-made or your own; how pets move while working and when they need you; which apps get pets, and whether sessions in a terminal do; blink when done until you look (off by default); sort by color, red, yellow, green from left to right (off by default); add a summary pet for everything (off by default); remove finished pets you've looked at after 1 hour, 8 hours or 1 day (off by default); on Windows 10, keep all pets on the taskbar
- **Privacy:** Private Mode; hide names while a browser shares your screen (on by default; it knows the English wording of Chrome, Edge and similar browsers, and doesn't notice other programs); never save names (off by default); keep a log for troubleshooting (off by default), without names unless you want them; it turns itself off and is deleted after 7 days, or after the time you pick; turning it off deletes it too; see what's saved; clear saved data
- **General:** start with Windows; keep up while Claude is minimized (on by default; reads Claude Code's logs); troubleshooting scan; open the settings file; uninstall

</details>

Settings are kept in `%LOCALAPPDATA%\TaskAlert\settings.ini`. TaskAlert reloads the file as soon as you save it.

## Decks (optional)

If you have a deck with picture keys, your pets can live there too, with the same colors and moves.

| Deck | File |
|---|---|
| Elgato Stream Deck (app 7.1 or newer) | `TaskAlert.streamDeckPlugin` |
| Mirabox, Ajazz, Fifine and others that use the Stream Dock app (3.10.188 or newer) | `TaskAlert-StreamDock-plugin.zip` |
| Ulanzi, with Ulanzi Studio | `TaskAlert-Ulanzi-plugin.zip` |

Download the one for your deck from the [latest release](https://github.com/RetchERez/TaskAlert/releases/latest).

1. Install TaskAlert
2. Install the plugin:
   - **Stream Deck:** double-click the file and confirm
   - **Stream Dock:** unzip it into `%APPDATA%\HotSpot\StreamDock\plugins`, then close the Stream Dock app completely (also from the tray) and open it again
   - **Ulanzi:** unzip it into `%APPDATA%\Ulanzi\UlanziDeck\Plugins`, then close Ulanzi Studio completely (also from the tray) and open it again
3. Drag **Task** onto as many keys as you like

How it works on the deck:

- Keys fill up from the top left; spare keys stay dark
- Press a key to open that session or task
- With more pets than keys, the red and yellow ones go first

The plugins are unofficial and not made or endorsed by Elgato, Mirabox, Ajazz, Fifine or Ulanzi.

## Troubleshooting

**No pets at all.** Look behind the ^ arrow by the clock, and check in **Settings... > Pets** that the app is switched on. A pet appears once a session or task is working or waiting for you.

**A Claude pet stays green while the session is clearly working, or never turns red.** A Claude update may have renamed something. Go to **Settings... > General > Troubleshooting Scan...** and make Claude reply during the 15-second scan. The report opens in Notepad. It holds no session names or chat text, so you can paste it into an issue; read it first all the same.

**A ChatGPT pet stays yellow though the task is waiting.** It's probably asking to run a command; see [Limits](#limits).

**Claude pets don't update while I'm in its Chat tab.** They follow the Code tab's session list. The right-click menu says when the list can't be seen, and how old the colors are.

**A pet turns green and then yellow again.** Work can stop for a moment between steps while helpers keep going. To make pets wait before they turn green, set `GreenAfterSeconds` in settings.ini, for example to `8`.

## Build From Source

No Visual Studio or SDK needed; Windows already includes the C# compiler this uses.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This writes `dist\TaskAlert.exe` and the deck plugins, and draws the icon and the color preview with the app's own code. It then runs the tests, including damaged and hostile files, and checks the finished program for known networking code, addresses and libraries.

Command-line options: `/install` (install without asking), `/uninstall` (add `/quiet` to skip the prompts), `/quit` (close a running copy), `/portable` (run without installing).

Bug reports, ideas and pull requests are welcome; see [CONTRIBUTING](CONTRIBUTING.md).

## Disclaimer

Unofficial; not made by, affiliated with or endorsed by Anthropic or OpenAI. Claude is a trademark of Anthropic, PBC. ChatGPT is a trademark of OpenAI. The names are used here only to say which apps TaskAlert works with.

Please report problems with TaskAlert here, not to Anthropic or OpenAI. The software is provided as is, without warranty.

## License

Free to download and use, at home or at work. The source is here for you to read, check, and build and change for your own use; all other rights are reserved, so please ask before you re-upload it or publish a changed version. The details are in [LEGAL.md](LEGAL.md).

TaskAlert contains no third-party code or art; it uses only what comes with Windows and .NET Framework.
