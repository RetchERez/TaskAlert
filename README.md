<p align="center"><img src="docs/media/pets.gif" width="1000" alt="The five pets, TV robot, blob, cat, dog and duck, while working (yellow), needing you (red) and done (green)"></p>
<h1 align="center">TaskAlert</h1>
<p align="center"><b>Little pixel pets by your Windows clock that show what Claude and ChatGPT are up to.</b><br>Yellow is working, red needs you, green is done.</p>
<p align="center"><a href="https://github.com/RetchERez/TaskAlert/actions/workflows/build.yml"><img src="https://github.com/RetchERez/TaskAlert/actions/workflows/build.yml/badge.svg?branch=main" alt="Build and test status"></a></p>
<p align="center"><a href="https://github.com/RetchERez/TaskAlert/releases/latest"><b>Download</b></a> · <a href="#install">Install</a> · <a href="#features">Features</a> · <a href="#privacy">Privacy</a> · <a href="#security">Security</a> · <a href="#limits">Limits</a> · <a href="#troubleshooting">Help</a> · <a href="CHANGELOG.md">Changelog</a></p>

Start a few Claude Code sessions and ChatGPT tasks, go do something else, and look at your taskbar to see which one is waiting for you. One click takes you there.

- **One pet for each session, task or chat**, so you don't have to keep checking windows
- **Turns red when it needs you**, with a pop-up and a soft chime if you like
- **Turns green when it's really done**, helpers and background commands included
- **Never goes online**: no account, no telemetry, no update checks
- **Free**, small, and installed without admin rights

| App | What gets a pet |
|---|---|
| Claude desktop app | Each Claude Code session, and each ordinary chat that answers you |
| Claude Code in a terminal | Each session |
| ChatGPT desktop app | Each Codex task, and each ordinary chat you use |

You can switch off anything you don't use.

> **Unofficial.** TaskAlert is not made by, affiliated with or endorsed by Anthropic or OpenAI. See [Disclaimer](#disclaimer).

## What It Looks Like

<p><img src="docs/media/taskbar.png" alt="Three pets on a real taskbar, enlarged and sorted by color: two need you and one is working"></p>
<p><img src="docs/media/menu.png" alt="The right-click menu: the list of sessions and tasks, each with its pet, what it's doing and for how long"></p>
<p><img src="docs/media/settings-pets.png" alt="The Pets page of the settings, with a live preview at the top"> <img src="docs/media/settings-privacy.png" alt="The Privacy page of the settings"> <img src="docs/media/settings-general.png" alt="The General page of the settings, with the keyboard shortcut and Set Up My Deck"></p>

The names in these pictures are made up.

## Install

1. Download **TaskAlert.exe** from the [latest release](https://github.com/RetchERez/TaskAlert/releases/latest), or [build it yourself](#build-from-source) with one command
2. Double-click it
3. If Windows says "Windows protected your PC" (the app isn't code-signed), click **More info**, then **Run anyway**. You can [check your download](#check-your-download) first
4. Click **Yes** to install, then pick your pets in the window that opens

TaskAlert installs for your Windows user only, starts with Windows, and adds a Start menu entry. Pets appear as soon as a session or task starts working.

**Keep the pets in view.** Windows hides new tray icons at first:

- **Windows 10:** right-click a pet > **Settings... > Pets > Keep All Pets on the Taskbar...**
- **Windows 11:** go to Settings > Personalization > Taskbar > Other system tray icons and turn on TaskAlert

**Update:** run the new TaskAlert.exe the same way. Your settings and pets are kept.

**Uninstall:** go to Settings > Apps > **TaskAlert** > Uninstall. This removes the app, its startup entry, its Start menu shortcut and everything it saved. Deck plugins are removed in the deck's own app.

### Requirements

- Windows 10 or 11, with .NET Framework 4.8 (already part of Windows 10 version 1903 and newer, and of Windows 11)
- For Claude: the Claude desktop app in English, or a recent version of Claude Code in a terminal
- For ChatGPT: the ChatGPT desktop app from the Microsoft Store, in English for ordinary chats

## What the Colors Mean

![Both pets working, needing you and done](assets/pets.png)

| Color | Means | The pet |
|---|---|---|
| Yellow | Working: it's replying, or helpers and commands it started are still running | Smiles and sways slowly |
| Red | Needs you: it's waiting for an answer or an approval | Moves for 2 seconds, holds still for 2, and repeats |
| Green | Done: the reply and everything it started have finished | Happy, and holds still |
| Black | The apps are closed, and one black pet stands in for all | Stands still |

Each state has its own face and its own way of moving, so color is never the only sign. You can also pick other colors:

<details>
<summary><b>Color sets, three of them for color blindness</b></summary>

In **Settings... > Pets**, next to **Colors**:

| Set | Working | Needs You | Done |
|---|---|---|---|
| Standard | Yellow | Red | Green |
| High Contrast | Yellow | Magenta | Blue |
| Red-Green Color Blind | Yellow | Orange | Blue |
| Blue-Yellow Color Blind | Cream | Red | Teal |
| No Color Vision | Gray | White | Dark gray |
| Your Own Colors | You pick | You pick | You pick |

The sets for color blindness were compared in a simulation of each kind of color vision, not tested with people who have it. If one doesn't work for you, please open an issue.

</details>

## Features

**See everything at a glance**

- One pet per session, task or chat, where the shape says which app and the color says what it's doing
- Hover a pet for its name, what it's doing and for how long
- Right-click any pet for a list of everything
- Keeps up with Claude Code sessions and Codex tasks while the apps are minimized
- Shows what finished shortly before you started it, too

**Get told when it matters**

- Pop-ups and soft chimes when something is done or needs you
- Spoken alerts, like "My Project is done", in any voice installed in Windows (off by default)
- Separate volume for the chimes and the voice
- Quiet hours, a one-hour pause, and mute for single sessions and tasks
- Finished pets can blink, and the sound can repeat, until you look (both off by default)

**Get there in one click**

- Click a pet or its pop-up to open that session, task or chat, or the terminal it runs in
- **Open the Next One That Needs You** goes straight to whatever has waited longest, also with a keyboard shortcut of your own
- Press a key on an Elgato Stream Deck, a Stream Dock or a Ulanzi deck to open it from there

**Make it yours**

- Five pets, one for each app: TV Robot, Blob, Cat, Dog and Duck
- A live preview of every pet, color and movement as you pick it
- Six choices of color, with sets for color blindness and your own colors
- Gentle movement, a pulse or none at all
- Sort by color, close or keep single pets, or let finished ones go away by themselves
- Starts out still if animations are turned off in Windows

**Keep it private**

- Private Mode shows "Session 1" instead of names, for when you share your screen
- Names are hidden by themselves while Chrome, Edge or a similar browser shares your screen
- Pop-ups, the voice and deck keys leave names out while your PC is locked
- Names can be kept in memory only, and never saved

## Privacy

TaskAlert is made for people who don't want one more program looking over their shoulder.

| | |
|---|---|
| **Sends** | Nothing, to anyone. There are no accounts, ads, telemetry, update checks or crash reports |
| **Saves** | Your settings, and the names of sessions, tasks and chats with pets, encrypted for your Windows account |
| **Never saves** | What you or the AI wrote |
| **Logs** | Nothing, unless you turn a log on. Then it leaves names out, and deletes itself after 7 days |
| **Changes** | Nothing in Claude's or ChatGPT's files, which it opens for reading only |

**What you should know:** Claude's and ChatGPT's logs on your PC contain your chats, and TaskAlert has to open them to see the status. It looks in them for names and for signs that something started, ended or asked you a question. It never saves, shows or sends what was said.

You stay in control in **Settings... > Privacy**: see what's saved, clear it, never save names, or turn on Private Mode. Private Mode can't hide names in the apps' own windows, or in pop-ups Windows has already listed in its notification center.

The [privacy policy](PRIVACY.md) is one short page.

<details>
<summary><b>Everything it reads</b></summary>

| | |
|---|---|
| **For Claude** | The names of buttons, sessions and chats in Claude's window, which chats are running, and the number in a chat's address, through the interface Windows has for screen readers, but not the text of the chat. Claude Code's logs in `%USERPROFILE%\.claude\projects`. Its list of running sessions, the `.json` files in `%USERPROFILE%\.claude\sessions`. Claude's version number |
| **For ChatGPT** | The names and status in the chat list of ChatGPT's window, the name of the open chat and the names of its buttons, through the same interface, but not the text of the chat. Codex's logs in `%USERPROFILE%\.codex\sessions`. The task names in `session_index.jsonl`. One entry of `.codex-global-state.sqlite` that says which task is open |
| **In Windows** | Which of the two apps is running or in front. Your Windows version. A few settings, such as whether animations are on and whether TaskAlert starts with Windows. Whether a deck plugin is installed. Which window a terminal session is in. The names of browser windows, to notice when one is sharing your screen |

Turn an app off in **Settings... > Pets** and TaskAlert stops following it.

</details>

<details>
<summary><b>Everything it keeps on disk</b></summary>

All of it is in `%LOCALAPPDATA%\TaskAlert`. Uninstalling deletes that folder, or tells you if it couldn't. Besides these, there's only the installed program itself, its Start menu shortcut, and its startup and uninstall entries in Windows.

| File | What's in it | When it's deleted |
|---|---|---|
| `settings.ini` | Your settings, and the names of sessions you mute or keep, encrypted | When you uninstall. **Clear Saved Data...** empties the names |
| `pets.txt` | The names of sessions, tasks and chats with pets, encrypted, so the pets come back after a restart | With **Clear Saved Data...**, and a name goes when its pet does |
| `log.txt`, `log.old.txt` | Events such as color changes, clicks and errors. **Off by default.** When on, it leaves names out unless you want them, and stays under about 400 KB | When you turn it off, and by itself 7 days after you turned it on (you can change that) |
| `scan.txt` | The troubleshooting report, only if you run the scan. It holds no session names or chat text | The next time TaskAlert starts |
| `deck.json` | **Only with a deck plugin.** The pictures for the keys, with shortened names unless names are hidden. Encrypted if TaskAlert is installed and the plugin is version 1.3 or newer | Emptied when you exit TaskAlert. Deleted by **Clear Saved Data...**, and within seconds of TaskAlert running without a deck plugin |
| `deck.lock` | Only with a deck plugin: an empty file that shows the deck TaskAlert is running | When you exit TaskAlert |
| `deck-open.txt` | Only with a deck plugin: which key you pressed, without a name | Right after the key press |

The encryption is Windows' own (DPAPI), so other users of your PC can't read the names. The deck pictures use AES, with a new key at every start that DPAPI protects. **Never Save Names** keeps names out of `settings.ini`, `pets.txt` and the log, but a deck plugin still gets its pictures.

</details>

## Security

- **No networking code.** Every build is checked for it and fails if any turns up. The optional deck plugins talk only to the deck's own app on the same PC. The Ulanzi one also looks in Ulanzi Studio's page files for which page its own keys are on, and keeps nothing else from them
- **No spying code.** It has no code to record your keys, read your clipboard or take pictures of your screen, and every build is checked for that too
- **No admin rights.** It installs for your Windows user only
- **No third-party code.** It uses only what comes with Windows
- **Signed build record.** GitHub builds the release files from this source and signs a record of it
- **Tested with damaged and hostile files** on every build

No program can promise to be unhackable. [SECURITY.md](SECURITY.md) says what TaskAlert can do, what it can't, and what it can't protect you from. Found a problem? [Report it privately](https://github.com/RetchERez/TaskAlert/security/advisories/new).

### Check Your Download

Only download TaskAlert from [this page's releases](https://github.com/RetchERez/TaskAlert/releases). With [GitHub's command line tool](https://cli.github.com), this confirms GitHub built your file from this source:

```powershell
gh attestation verify TaskAlert.exe --repo RetchERez/TaskAlert
```

Without it, compare the SHA-256 on the release page with the one this shows:

```powershell
Get-FileHash TaskAlert.exe
```

### Check the App Yourself

- **Read the source.** It's all in [`src`](src), in plain C#, and the deck plugin is one file, [`decks/app.js`](decks/app.js)
- **Build your own copy** with [one command](#build-from-source), which downloads nothing
- **Run the same check as every build** with [`tools/check-offline.ps1`](tools/check-offline.ps1). It looks for known ways to go online or spy, so read the source too
- **Watch it** in Windows' Resource Monitor (Network tab), which shows no connections from TaskAlert.exe
- **Block it** with a firewall rule, and everything keeps working

## Options

Right-click any pet for its menu. **Settings...** opens the rest, and changes are saved right away.

<details>
<summary><b>Everything in the right-click menu</b></summary>

- **Exit TaskAlert** asks before closing
- **Settings...** opens the settings window
- **Pause Alerts for 1 Hour** stops pop-ups, sounds and voice until then, and a second click ends the pause
- **Private Mode** shows "Session 1" instead of names
- **Remove Finished Pets** clears away the green ones
- **The list** shows everything with a pet, what it's doing and for how long. Click one to open it. Pets you closed are listed too, and a click shows them again
- **Close This Pet** hides just that pet until its session or task changes state, for example starts working again
- **Mute This Session** or **Mute This Task** keeps the pet and its colors, without pop-ups, sounds or voice
- **Keep This Pet** makes **Remove Finished Pets** leave it alone
- **Open Claude** and **Open ChatGPT** bring that app to the front
- **Open the Next One That Needs You** opens the one that has waited longest

</details>

<details>
<summary><b>Everything in the settings window</b></summary>

**Alerts**

- Show a pop-up
- Play a sound, with its volume
- Repeat the sound every 10 seconds until you look at what finished (off by default)
- Say it out loud, with a choice of voice and its own volume (off by default)
- Stay quiet while you're in that app
- Quiet hours between two times you pick, for the sounds only or for pop-ups too (off by default)
- Unmute everything

**Pets**

- A live preview of everything you pick
- A pet for each app
- Colors, ready-made or your own
- How pets move while working and when they need you
- Which apps get pets, and whether sessions in a terminal do
- Blink when done until you look (off by default)
- Sort by color: red, yellow, green from left to right (off by default)
- Add a summary pet for everything (off by default)
- Remove finished pets you've looked at after 1 hour, 8 hours or 1 day (off by default)
- Keep all pets on the taskbar, on Windows 10

**Privacy**

- Private Mode
- Hide names while a browser shares your screen (on by default). It knows the English wording of Chrome, Edge and similar browsers, and doesn't notice other programs
- Never save names (off by default)
- Keep a log for troubleshooting (off by default), without names unless you want them. It turns itself off and is deleted after 7 days, or after the time you pick
- See what's saved
- Clear saved data

**General**

- Start with Windows
- Keep up while Claude is minimized, by reading Claude Code's logs (on by default)
- A keyboard shortcut of your own for the next one that needs you (blank until you press one)
- Troubleshooting scan
- Set Up My Deck, which installs the plugin for a Ulanzi deck or a Stream Dock
- Open the settings file
- Uninstall

</details>

## Decks (optional)

If you have a deck with picture keys, your pets can live there too, with the same colors and moves.

| Deck | File |
|---|---|
| Elgato Stream Deck (app 7.1 or newer) | `TaskAlert.streamDeckPlugin` |
| Mirabox, Ajazz, Fifine and others that use the Stream Dock app (3.10.188 or newer) | `TaskAlert-StreamDock-plugin.zip` |
| Ulanzi, with Ulanzi Studio | `TaskAlert-Ulanzi-plugin.zip` |

<p><img src="docs/media/deck-setup.png" alt="The Set Up My Deck window, with a box to add a page of TaskAlert keys"></p>

**Ulanzi and Stream Dock**

1. Install TaskAlert
2. Go to Settings... > General and click **Set Up My Deck...**
3. Close your deck's app when it asks you to, click **Set Up**, then open the app again
4. Drag **Task** onto as many keys as you want, on any page. On most Ulanzi decks, TaskAlert can add a ready-made page after your last one instead

**Stream Deck**

1. Install TaskAlert
2. Download `TaskAlert.streamDeckPlugin` from the [latest release](https://github.com/RetchERez/TaskAlert/releases/latest), double-click it and confirm
3. Drag **Task** onto as many keys as you want, on any page

<details>
<summary>Installing the Ulanzi or Stream Dock plugin by hand</summary>

Download the zip for your deck from the [latest release](https://github.com/RetchERez/TaskAlert/releases/latest), close the deck's app completely (also from the tray), unzip the file into this folder and open the app again:

- **Ulanzi:** `%APPDATA%\Ulanzi\UlanziDeck\Plugins`
- **Stream Dock:** `%APPDATA%\HotSpot\StreamDock\plugins`

</details>

How it works on the deck:

- Keys fill up from the top left, and spare keys stay dark
- Use more than one page if you like. Each page shows all your pets, and a key you drag keeps its pet while that chat is there
- Press a key to open that session or task
- With more pets than keys, the red and yellow ones go first

The Stream Deck and Stream Dock plugins passed automated tests, but haven't been tried on every device. The plugins are unofficial and not made or endorsed by Elgato, Mirabox, Ajazz, Fifine or Ulanzi.

## Limits

Neither app has an official way to ask what it's doing, so TaskAlert reads what they leave in view on your PC. The main things to know:

- An ordinary Claude chat is seen while Claude's Chat tab is open. On the Code tab, a busy chat's pet turns black after 30 seconds, because nothing there says if it's done
- An ordinary ChatGPT chat is seen while it's open or its row shows in ChatGPT's sidebar
- A Codex task waiting for you to approve a command may stay yellow
- Claude's approval prompts can't be seen while its window is minimized, so keep it open behind other windows
- Claude Code inside WSL or on another computer isn't seen
- An update of either app can break something until TaskAlert is updated

Don't depend on a pet's color for anything where a mistake would do harm.

<details>
<summary><b>More about Claude chats</b></summary>

- A chat gets its pet when Claude starts to answer, and only if TaskAlert is running at the time. Chats you only open or read don't get one
- It can be any chat in Claude's list of recent ones, not only the open one
- Black means it was busy when it was last seen. Click the pet to go to the chat, and it shows yellow or green again. After 30 minutes a black pet goes away
- While Claude is minimized, chats can't be followed
- Chats need the Claude app in English

</details>

<details>
<summary><b>More about ChatGPT</b></summary>

- Ordinary chats keep no log on your PC, so their status comes from ChatGPT's window, which can be behind others
- An ordinary chat gets its pet a few seconds after it starts to work, and only if TaskAlert is running at the time
- If a chat is in a closed folder or under Show More and you leave it while it works, its pet stays yellow until you open it again, for up to 30 minutes
- Clicking the pet of such a chat looks for it under Show More and in closed folders, which can take a few seconds and leaves the part with that chat open
- While ChatGPT is minimized or its sidebar is closed, the pet of a chat may stay as it was. After 30 minutes a yellow one goes away until the list can be seen again
- Chats are told apart by name, so two with the same name share a pet
- Ordinary chats need the ChatGPT app in English, Codex tasks don't
- A task that finished before TaskAlert started gets a pet if that was in the 3 hours before, or if it's your latest one from the last 24 hours. Older ones, and any from before you signed in to Windows, don't
- Question cards turn the pet red, and so does a reply that ends with a question mark, for up to 24 hours or until you write back
- A task that writes nothing to its log for 30 minutes is taken to be finished

</details>

<details>
<summary><b>More about Claude</b></summary>

- A session in a terminal gets its pet once it has something to do, and loses it when the session ends
- Clicking its pet brings the terminal window forward, but can't pick the right tab in it
- Sessions running in the cloud keep no log on your PC, so their pets catch up when Claude's session list is in view again

</details>

## Troubleshooting

**No pets at all.** Look behind the ^ arrow by the clock, and check in **Settings... > Pets** that the app is switched on. A pet appears once a session or task is working or waiting for you.

**A ChatGPT chat has no pet.** Open the chat or ChatGPT's sidebar, and send a message while TaskAlert is running. See [Limits](#limits).

**A ChatGPT pet stays yellow though the task is waiting.** It's probably asking to run a command. See [Limits](#limits).

**A Claude pet stays green while the session is clearly working, or never turns red.** A Claude update may have renamed something. Go to **Settings... > General > Troubleshooting Scan...** and make Claude reply during the 15-second scan. The report holds no session names or chat text, so you can paste it into an issue, but read it first all the same.

**Claude pets don't update while I'm in its Chat tab.** They follow the Code tab's session list. The right-click menu says when the list can't be seen, and how old the colors are.

**A pet turns green and then yellow again.** Work can stop for a moment between steps while helpers keep going. To make pets wait before they turn green, set `GreenAfterSeconds` in the settings file, for example to `8`.

Still stuck? [Open an issue](https://github.com/RetchERez/TaskAlert/issues), and please leave out session names and anything private.

## Build From Source

No Visual Studio or SDK needed. Windows already includes the C# compiler this uses.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This writes `dist\TaskAlert.exe` and the deck plugins, runs the tests, and checks the finished program for networking and spying code.

Command-line options: `/install` (install without asking), `/uninstall` (add `/quiet` to skip the prompts), `/quit` (close a running copy), `/portable` (run without installing).

Bug reports, ideas and pull requests are welcome. See [CONTRIBUTING](CONTRIBUTING.md).

## Disclaimer

Unofficial: not made by, affiliated with or endorsed by Anthropic or OpenAI. Claude is a trademark of Anthropic, PBC. ChatGPT is a trademark of OpenAI. The names are used here only to say which apps TaskAlert works with.

Please report problems with TaskAlert here, not to Anthropic or OpenAI. The software is provided as is, without warranty.

## License

Free to download and use, at home or at work. The source is here for you to read, check, and build and change for your own use. All other rights are reserved, so please ask before you re-upload it or publish a changed version. The details are in [LEGAL.md](LEGAL.md).

TaskAlert contains no third-party code or art.
