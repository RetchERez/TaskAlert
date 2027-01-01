# Changelog

## 1.6.1 - January 1, 2027

- The pet of a busy Claude chat keeps its color on the Code tab, where it turned black before. Hover it and it says "when last seen", because Claude only shows how its chats are doing on the Chat tab

## 1.6.0 - January 1, 2027

- Ordinary Claude chats get pets too: yellow while Claude answers, green when it's done. That's any chat in Claude's list of recent ones, and clicking its pet opens it
- On the Code tab, Claude doesn't say how its chats are doing. A chat that was busy then gets a black pet until the Chat tab is open again
- Clicking a pet goes to the right tab in Claude first: Code for a session, Chat for a chat
- A new ChatGPT chat gets its pet before it has a name, also when ChatGPT's sidebar is closed

## 1.5.2 - December 31, 2026

- New **Set Up My Deck** button in Settings... > General. It puts the plugin for a Ulanzi deck or a Stream Dock in place, with nothing to download or unzip. For a Stream Deck it tells you which file to double-click
- On a Ulanzi deck it can also add a page of TaskAlert keys after your last page
- Deck keys no longer get stuck after TaskAlert is updated or restarted. Install the new deck plugin to get this
- Deck pictures that don't change are sent again every 10 seconds, so a key that went blank fills itself again
- On a Ulanzi deck, each page with TaskAlert keys now shows all your pets by itself. For this, the plugin looks up its own keys in Ulanzi Studio's page files
- On a Ulanzi deck, a key you drag somewhere else no longer leaves a pet behind, and it keeps its pet while that chat is there

## 1.5.0 - December 31, 2026

- Press your own keyboard shortcut in Settings... > General. It's blank until you do, and a shortcut picked in 1.4 is kept
- It says so if another program already has the keys you press
- The settings now say what keeps up while ChatGPT is minimized

## 1.4.0 - December 31, 2026

- New keyboard shortcut for Open the Next One That Needs You, off until you pick one in Settings... > General

## 1.3.0 - December 31, 2026

- Ordinary ChatGPT chats get pets too, also old ones you go on with: yellow while ChatGPT writes, green when it's done
- Their status comes from ChatGPT's window: the chat you have open, and the ones its sidebar shows. The text of the chat isn't read
- Click the pet of a chat to open it, also when it's under Show More or in a closed folder
- Claude Code sessions in a terminal get pets, and clicking one brings its terminal window forward
- Names are hidden while Chrome, Edge or a similar browser shares your screen or a window
- New option Never Save Names: names stay in memory only, apart from the encrypted pictures for a deck
- The pictures for deck keys are now encrypted, with the 1.3 plugin. Older plugins keep working without it
- GitHub now builds the release files and keeps a signed record, so you can check a download came from this source
- The program's own file details now name the same license as LEGAL.md

## 1.1.1 - December 30, 2026

- Going on with an old ChatGPT task gives it a pet again, however long ago it began

## 1.1.0 - December 30, 2026

- After a restart or a power cut, only what's really open gets a pet. Pets from before no longer come back, except the ones you keep
- A question from before you signed in no longer keeps a pet red, unless Claude still lists that session as waiting
- A step, question card or background job that ended with Claude or the PC no longer counts as running
- A ChatGPT question that a reply was waiting on no longer keeps its pet red after ChatGPT closes or crashes
- After a power cut, deck keys no longer show the pets from before
- Claude touching its old logs when it starts no longer makes old sessions look busy

## 1.0.0 - December 29, 2026

First release.

- A pixel pet by the clock for each Claude Code session and each Codex task in the ChatGPT desktop app. Each app has its own switch and its own pet: TV robot, blob, cat, dog or duck
- Yellow while it works, red when it needs you, green when it's done, or one of four other sets, three of them for color blindness, or your own colors
- Working pets smile and sway slowly, pets that need you call and then hold still, and finished ones are happy and never move. You can also choose pulse or stay still
- Pets start out still if animations are turned off in Windows, and stop moving while the PC is locked
- While the PC is locked, pop-ups, the voice and deck keys leave names out
- Hover text with the name, the app, the state and for how long
- Click a pet or its pop-up to open the session or task. "Open the Next One That Needs You" goes to whatever is waiting
- Pop-ups, soft chimes and a spoken voice, each with its own switch, plus quiet hours, a one-hour pause, and mute for single sessions and tasks
- A settings window with a live preview of the pets, colors and movements you pick
- Finished pets can blink until you look (off by default)
- Plugins for Ulanzi, Stream Deck and Stream Dock keys
- Never goes online. No log unless you turn one on, and then it deletes itself after a week. Saved names are encrypted. Private mode hides names on screen
- Installs for your Windows user only, without admin rights
