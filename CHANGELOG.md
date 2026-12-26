# Changelog

## 1.1.5

### Added
- Ctrl+Z in Asian Mode takes back changes to the steps: delete, clear all, move, copy, batch edits and typed values. Each script keeps its last 50 changes while the app is open.
- Wait Color Change, and If steps that repeat themselves, can give up after a number of seconds and go on, jump to a step or stop. 0 waits forever, as before.
- Test button in the image options: says whether the image is found, how alike it is and where, or what comes closest.

### Changed
- Image search is much faster (a full 1920x1080 screen: usually under 0.2 s instead of 2 to 3 s) and finds the same spot as before.
- Changes are saved in bursts instead of on every key press, and always before a run and on close.

### Fixed
- Opening the app could empty the saved scripts and points, and their backup, before they were read.
- An If step set to Repeat this Step turned into Next Step after switching scripts or loading a file.
- F6 and F7 did not stop a long hold, drag, scroll, delay or slow typing until it was over. They now stop at once and let go of keys and buttons.
- Colors and images of a covered window were read off by its border and title bar. A covered window that cannot be read no longer gives the color of the window on top.
- Searching the whole screen for an image gave the wrong spot when the target window was covered, and only looked at one window while the app itself was in the middle of the screen.
- A recorded scroll played back about 100 times as far. Scripts recorded before keep their old number: set their scroll steps again or record them again.
- Random Jitter moved points on a screen left of or above the main one to its edge.
- Press & Click lost Ctrl and Shift in browsers, emulators and Explorer with Free Mouse.
- Starting again right after Stop could release the keys of the new run. Ending a Free Mouse run no longer releases keys you hold yourself.
- Scroll with Free Mouse moved Chrome and Edge twice as far as asked. A page fully covered by another window still does not scroll: the browser refuses it.
- Closing a script tab to the left of the open one jumped to another script.
- Add Step forgot which of several equal windows the script uses. Copying a script lost its default window.
- Loop count, jitter, interval and speed were only saved with the next other change.
- With Free Mouse, Type Text garbled Vietnamese and other non-Latin letters ("khớp giả" arrived as "khÛp gi£").
- With Free Mouse, a game window behind other windows did not react to clicks. The window is now told it is active and the pointer hovers the spot before the press, without changing the window in front.
- With Free Mouse, Chrome and Edge brought the clicked window to the front on every click. The window you work in is put back, unless you switched on purpose (Alt, Win, or a click elsewhere).
- With Free Mouse, Drag, Scroll, Key Press, Type Text and Press & Click still used the real mouse and keyboard. They now go to the step's window in the background. Keys need a step bound to a window; with All Screens they still go to the window in front.
- A tab started with the real mouse kept using it after a second tab started. Both now click in the background.

## 1.1.4

### Added
- Warn when another app already holds F6 or F7.
- Keep a `.bak` of the settings, and write unexpected errors to `error.log`.
- Vietnamese text for the color picker, Move & Scale, file messages and the image menu.
- New popup frame for messages and dialogs.

### Changed
- App icon rebuilt from the vector logo, with 16, 32, 48 and 256 px sizes.
- The hotkey guide at the bottom of Simple and Asian Mode now matches the other cards.
- Only open update links on `https://tranthangminh.github.io`.

### Fixed
- Settings were overwritten after a failed read. A damaged file is now kept as `.corrupt-*` and restored from `.bak`.
- Very fast scripts could freeze the window and block F7.
- A script error could close the app. It now stops that tab, releases the keys and mouse, and shows a message.
- Out-of-range values in a script file are limited when the file is read.
- A window title containing `&` showed the wrong text in target menus.
