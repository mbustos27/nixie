# Nixie keyboard and mouse shortcuts

The map below is what the app does (`ui/FluentFin.Core/Shortcuts/AppShortcuts.cs` for the global keys,
`MpvControlsViewModel.ActionFor` for the player's); `ShortcutCatalog` is the list the "?" sheet shows, and
`ShortcutsTests` checks every line of it against the two maps. Change this file, the catalog and the maps together.

## Inventory before this change (Seaglass 1.1.0)

| Where | Keys |
|---|---|
| Player (FluentFin controls) | Space, K; Left/Right 5 s, Ctrl+Left/Right 10 s, J/L 10 s; Up/Down volume; M; F; S; Shift+S (1.6); Shift+N/Shift+P; media keys; Esc (leave full screen, then leave); mouse wheel volume; click pauses, double click is full screen (each can be turned off in Settings, 1.13) |
| Shell | Alt+Left and the Back key: back (ShellPage accelerators; no forward at all) |
| Title bar | Ctrl+F: search |
| Home page | N next up, C continue (hidden accelerators) |
| Built-in player (not the MPV player) | Space, Left/Right 5 s, Ctrl+Left/Right 10 s, Up/Down, S, F (global hook, `KeyboardMediaPlayerController`) |

Gaps and conflicts found: the bar's buttons (-10 s, +30 s) had no matching key (J was -10 but nothing was +30); no
Forward anywhere, no mouse side buttons; no help; no key for subtitles or audio, percent seeks, Settings or Home; plain
letter accelerators on Home had no explicit text-input rule.

## Global keys (every page, not while typing)

| Key | Does |
|---|---|
| Alt+Left, Back key, Mouse 4 | Back (in the player: leaves it, as its Back button does) |
| B on a gamepad | Back (1.12.2), last: whatever is open closes on it first (a menu, flyout or dialog; the search box's list; Editorial's open details; a notice's way back), and in the search box it goes back where the keyboard came from while that is still on the page. A held B acts once. In the player it is the player's: one thing per press, then out of it (1.12.3, see "Gamepad") |
| Alt+Right, Forward key, Mouse 5 | Forward. The player and dialogs are never forward targets |
| Ctrl+F, Ctrl+E, / | Search |
| Y on a gamepad | Search (1.12.2): the keyboard into the search box; B goes back where it was. Not while typing, in a menu or dialog, or in the player |
| Alt+Home | Home |
| Ctrl+, | Settings |
| ? (Shift+/), F1 | The shortcut sheet; pressed while it is open, they close it (1.3.1), as Esc does, and the keyboard goes back where it was |
| Ctrl+Z, X on a gamepad | Undo, while a notice offers it (1.12; the gamepad's was Y until 1.12.2): Home's after a removal or a hide, or the window's (a watchlist change, a season marked, a reset). With two up, the newest one first; a held key undoes one. Not while typing (Ctrl+Z is the text box's), in a menu or dialog, or in the player. D-pad Down (or Down) from the bottom row goes onto the notice's Undo; on it, Left and Right move between Undo and Close, and Up, B or Esc go back where the keyboard came from |
| R, F5, Ctrl+R | Refresh the page from the server (1.3.1): Home, a library, a See all grid, an item, series or season page, search results, the Journal. The page loads again in place (the item the keyboard was on and each row's first item kept) and Narrator says "Refreshed". Not while typing, in a dialog or menu, in the player or over a trailer; nothing on pages without server data (Settings). 1.4.0: once per press (a held R or F5 refreshes once); a second R while the page is still loading joins the first; the keyboard goes back to the button it was on (Trailer stays Trailer) unless you moved first; on a closed list box (Audio, Subtitles) R is the box's letter, and F5 and Ctrl+R refresh; in a grid, within a second of another letter typed on it, R is a letter of the title, and on the A to Z R is the letter (see Library grids) |

A held key acts once, but Back and Forward step on while held (1.4.0).

**Over a trailer** (the theatre, 1.3.1; modal since 1.4.0): Esc, Alt+Left, the Back key, Mouse 4 and a gamepad's B close it, from wherever
the keyboard is; Tab and Shift+Tab move between Close and the video and stay inside; Enter and Space press Close. Every other
key, global or a page's own (Ctrl+F, /, R, F1, Alt+Home, Ctrl+, N, C, Ctrl+Z), does nothing. A click on the dimmed page,
its top band included, closes it.

Home page only: N goes to the Next Up row, C to the Continue Watching row (they ignore typing too). Since 1.1.4 they no
longer play anything: a single letter must never start a video (Enter on the focused card does). 1.5: Settings > Home >
"Letter keys on Home" (under About before 1.23) turns N and C off (WCAG 2.1.4), and Ctrl+Z (undo the last removal from Continue Watching, while its
notice shows) is on the "?" sheet. 1.12: Ctrl+Z is every notice's (see the global keys), and the gamepad's Y with it (X since 1.12.2).

**Continue watching plays on a press (1.12.2, F1).** A Continue watching card plays its title from the saved spot, as Play on
the item's page does, on a click, Enter, Space, a gamepad's A or Narrator's Invoke (Narrator hears "Resume <title>" as its
help): Classic's and Drive-in's cards, Cinematic's stills of Continue watching in its Up next shelf, Editorial's Continue
watching lines, and the cards of Continue watching's See all. Until 1.12.2 they opened the item's page, though this file said
Enter played. Its details are one step away: the first entry of its menu ("Details", or "Episode details") from the menu key,
a gamepad's Menu, a right click or More options. Up next's cards and lines, and every other row, open the page as before. A
title that can't play shows the player's can't-play words, as Play on its page does.

## Gamepad (1.12.2)

Microsoft's design for Xbox and TV apps: A presses, B goes back, Y searches, Menu opens the focused item's menu.
1.13 (qol #21): while a gamepad is in use, a footer at the bottom right of a browsing page says so ("A Select · B Back · Y Search ·
Menu More options"; B only with a page to go back to, X Undo while a notice offers it); it sits above any notice, goes at the next mouse
move or keyboard key, and never shows over the player.

| Button | Does |
|---|---|
| A | Presses what has the keyboard (a card: its page, or Continue watching's: plays) |
| B | Back, after whatever is open closes on it (see the global keys). WinUI hands B to the page as Esc, so whatever Esc closes closes on B first: over a trailer the theatre (1.4.0), on a notice the way back to where the keyboard came from (1.12). The player keeps its own keys, and there B (1.12.3, the window hunt's W-M3) steps back one thing per press, the way Esc does, and only then leaves: an open dialog (F1's sheet), menu or flyout closes (their own Esc; under one, B never ends full screen or leaves the player); with the keyboard on the Skip pill or its X, the pill hides; a theme's panel or the Playback stats close, and "Skip this every episode?" is answered Not now; the countdown to the next episode stops, as Esc stops it (1.13); full screen ends, as Esc ends it; with the keyboard on the bars or a prompt, it comes off them onto the player and the bars hide; hidden bars show; and then, with the bars shown and the keyboard on the player, B leaves the player as its Back button does. Only that last press stops the video; a held B acts once |
| Y | Search (the keyboard into the search box) |
| X | Undo, while a notice offers it (it was Y in 1.12 and 1.12.1). In the player: subtitles on or off, as C (1.22), one press where the menu took 14: the same track, the same line over the video ("Subtitles: English", "Subtitles: off") and the same words for Narrator; a held X acts once. Not from inside an open menu or list, Cinematic's panel or a dialog, or while typing: there X does nothing. It works in the mini player. With the keyboard on a notice itself, X is that notice's Undo, in the player too (the notice's own key); anywhere else in the player X is the subtitles, also while a notice left over from browsing still shows: its Undo then names no key (its tooltip says "Undo", pressed by the mouse or by A on it), and names Ctrl+Z and X again when the player closes |
| Menu | The focused item's menu |
| D-pad, shoulders | Move; a row's page sideways (1.7.4). In the player, see the next row |
| D-pad, A, shoulders and triggers in the player | 1.12.3 (the window hunt's W-M3; until then the D-pad was the arrows there, seek and volume, and nothing on the bars but Play/Pause could be reached). The D-pad (or the left stick) moves the keyboard, never the video: from the player any direction shows the bars and puts the keyboard on Play/Pause; on the bars it goes to the nearest control that way (Up through the seek bar to the player's Back at the top, and More (...) in a narrow window); on the seek bar Left and Right seek, as the arrows do there. A presses the control the keyboard is on (on the player itself, play and pause). LB and RB seek 10 seconds back and forward, LT and RT turn the volume down and up; held, they repeat. The keyboard's arrows are unchanged. While a prompt shows (1.12.3: Keep watching or Watch credits, Next, the Skip pill and its X, in their row at the bottom right), Up from the player puts the keyboard on the prompt nearest the row's right edge (Skip, else Next), Left and Right move along the row, Down goes back to the player, and A presses the prompt the keyboard is on, once however long it is held (Keep watching stops the countdown, Next plays it, Skip skips, the X hides the pill); B hides the Skip pill from it or its X. "Skip this every episode?" above them is a row of its own, the same way (1.12.3, the buttons stream's finding: a gamepad never reached it): Up from the prompts' row, or from the player when the question shows alone, lands on its Yes (never on Never for this show), Left and Right reach Not now and Never, Down comes back to the prompts (or the player), and A answers. While a prompt or the question shows, Up from the player goes to it rather than to the bars |

What moved in 1.12.2: a notice's Undo from Y to X, so Y is search. Before, B was only what WinUI makes of it, Esc: it closed
what Esc closes (a menu, flyout or dialog, the trailer's theatre, a notice (its way back), Editorial's open details on Home and in
a library) and was the player's Esc, and did nothing anywhere else. All of that stays, and comes before the window's Back.

## Library grids (1.4.0)

| Key | Does |
|---|---|
| Arrows, Home, End, Page Up, Page Down | Move in the grid (as before) |
| Letters typed on a poster | Go to the first title they start (sort name or name), each letter within a second of the last; the same letter again goes on to the next |
| R on a poster | **R refreshes; while you're typing a title, R is a letter; R titles: the A to Z bar.** R alone refreshes the library, as on every page. Within a second of another letter it is part of the title ("m", "a", "r" goes to "Mar…"). Titles that start with R: the A to Z's R |
| A letter (or a digit) on the A to Z | Presses that letter (# for a digit): its row goes to the top, its first title gets the keyboard. R there is the letter, not Refresh |
| Enter on a letter of the A to Z | That letter's row goes to the top, its first title gets the keyboard |
| Ctrl+Up on a Cinematic still | The stage's Play |
| Up from Cinematic's A to Z (1.12.2) | The section shown (All, Unwatched...), then Right along the sections and on to the toolbar (Unwatched, Sort, its direction, Filter, View); Left from the toolbar's first button comes back. Down from the stage's Play or More info goes to the sections too, and so does Up from the grid's top row when there is no A to Z. The arrows and a gamepad's D-pad alike: before, the D-pad never reached Sort, Filter or View |
| Up from a section (1.13) | Classic, Drive-in and Editorial: Sort, then Right along the toolbar to its direction, Filter and View. Editorial: Right from the last section goes on to the genres (Left from the first genre comes back), Right from the last genre to More filters, and Up from a genre is Sort too. The arrows and a gamepad's D-pad alike: before, Sort took about 20 presses in Classic and Drive-in and wasn't reached in Editorial |

## Search box (1.13)

| Key | Does |
|---|---|
| Down in the empty box (or a click into it) | Your recent searches, newest first, then Clear recent searches; Enter on one searches it again |

## Settings (1.13)

| Key | Does |
|---|---|
| Esc in Find a setting, with words in it | Empties it: every setting shows again (the next Esc is the page's, as before) |

## Search results (1.5)

| Key | Does |
|---|---|
| Left, Right, Home, End on a chip | Move between the chips (All, Shows, Movies, Episodes, Collections, People); they stop at either end |
| Space, Enter on a chip | Shows that kind only (All shows every group again). The chip stays lit after Back and R; a new search starts on All |
| Space, Enter on "Show N more" | Opens the group's weaker matches; on "Show fewer" folds them again |

## Top bar (1.6)

| Key | Does |
|---|---|
| Tab | Lands on the lit tab (the first when none is), then search and the account |
| Left, Right, Home, End on a tab | Move between the tabs (round) |
| Enter, Space on Libraries ▾ | Opens its menu, the keyboard on All libraries |
| Up, Down in the Libraries menu | Move between All libraries and the libraries (round); Home and End go to the first and last |
| Right, Left in the Libraries menu | Between a library and its star |
| Enter, Space on a star | Adds the library to the top bar or takes it off; the menu stays open. A fourth is refused, and the line under the list says so |
| Enter on a library | Opens it; the keyboard goes to the page |
| Esc | Closes the menu; the keyboard goes back to Libraries ▾ |
| Shift+F10, the Menu key on a tile of the Libraries page | The tile's menu: "Add Movies to the top bar" or "Remove Movies from the top bar" |

The Journal and other plugin sections are in the account menu (Enter or Space on the account button, then Tab to them).

## Player keys (only while the video is shown)

| Key | Does |
|---|---|
| Space, K | Play / pause (also with a button of the bar focused: Enter presses that button) |
| Left, Right | 5 s back / forward |
| J, Ctrl+Left | 10 s back (the bar's -10 s button) |
| L, Ctrl+Right | 10 s forward (the bar's +10 s button; it was +30 s until 1.2.0) |
| Shift+Right | 30 s forward |
| Shift+Left | 30 s back |
| 0 to 9 (also the number pad) | Jump to that tenth of the video; 0 is the start |
| Home | Start |
| S | Skip intro or credits (or an extra a skip rule marks), while offered; also after the pill's X hid it (1.12.3) |
| Shift+S | Skip a part every episode (1.6): opens the sheet that marks a part of this episode (pre-filled from your last forward seek) to skip in every episode of the show, from the start or before the end; Esc closes it. Episodes only |
| Shift+N, Shift+P, media keys | Next / previous item (also the bar's Previous and Next buttons) |
| [, ] | Speed a step down / up: 0.5×, 0.75×, normal, 1.25×, 1.5×, 1.75×, 2× (the bar's speed button shows any speed but normal) |
| Backspace | Normal speed |
| Up, Down, mouse wheel | Volume (by Settings' volume step). A gamepad's D-pad moves the keyboard instead, and its triggers are the volume (1.12.3, see "Gamepad") |
| M | Mute |
| C | Subtitles off, or back on to the last track |
| X on a gamepad | Subtitles on or off, as C (1.22): the same action, so the same track and the same line over the video. Once per press. Not from inside an open menu or list, Cinematic's panel or a dialog, or while typing (see "Gamepad") |
| V | Next subtitle track (off, each track, off ...) |
| B | Next audio track |
| Z, X | Subtitle timing: 0.1 s earlier / later (Audio and subtitles has the same, with Reset timing) |
| Shift+Z, Shift+X | Subtitle timing: 1 s earlier / later (1.22), once per press. The line over the video says where it is ("Subtitles 1.5 s later"), and "(the most)" at 30 s either way |
| I | Playback stats (1.6): the panel over the video opens or closes (mpv's own stats key). It works with or without Settings' "Show the Playback stats button"; Esc, the panel's Close and the button close it too |
| Still watching? | 1.15. After 3 episodes in a row, or 2.5 hours without a press (a key, a click, a gamepad press, a control; the pointer only moving is not one), the Next pill gives way to "Still watching?" with Continue and Stop. The episode plays on; 3 seconds before its end the video holds on its last picture and 30 seconds run. Enter, Space or A (Continue is focused) plays the next episode now and starts the count again; any other key or click does too. Esc, a gamepad's B, 0 or the Stop button end playback there, and the app shows the next episode's page. The arrows, Tab and the D-pad move between the two buttons. Before the end (the episode still plays) only Esc, B and 0 are the prompt's: any other key is the player's and withdraws the question. Settings > Playback > "Ask if I'm still watching" turns it off |
| P | Mini player (1.18): the window becomes a small always-on-top player; P, Esc, a gamepad's B or its Back to full button return it, always with one press (1.21: a countdown to the next episode runs on, and shows again in the full window); its Close button leaves the player. Playback stats don't open in it, and close on the way in |
| W | Watch together (1.19, beta): opens its screen over the video, to start a party or join one with an invite. Esc and Close put the screen away and leave a running party alone |
| T, Ctrl+Plus, Ctrl+Minus | Mini player size (1.21), only while the mini player is on: T goes to the next size (Small, Medium, Large, the last size you dragged to, then Small again); Ctrl+Plus and Ctrl+Minus (also the number pad's) make it a step bigger or smaller, as Ctrl and the mouse wheel does. Dragging any edge or corner resizes it with the picture's shape kept; Alt or Shift held while dropping it turns the snap to the screen's edges off. In the full window they change nothing (the size is only for the mini player) |
| F, F11, Alt+Enter | Full screen (Alt+Enter since 1.2.0, the classic Windows players' key) |
| Esc | One thing per press, the innermost first (1.6). With the keyboard on the Skip pill or its X (Tab reaches the pill, then the X), it hides the pill for the rest of that part without skipping, as the X does (1.12.3; S still skips it, and the next part's pill shows). Otherwise: an open menu or flyout closes (Audio and subtitles, Quality, volume, speed, chapters, the "Skip a part every episode" sheet); if none is open, the Playback stats panel closes, or the Sync and find subtitles panel (1.21; the two share a place); if that isn't open either, a panel of the theme closes (Cinematic's tabs panel); only when none of these is open does Esc answer "Skip this every episode?" with Not now; then, while the countdown to the next episode runs ("Next episode in 8"), it stops the countdown, as Keep watching does (1.13; the prompt stays, without the count, and a press still plays the next episode); after that, it leaves full screen. In a window it only shows the controls: it never stops the video or leaves the player (1.2.0; Back, Alt+Left, the Back key and Mouse 4 leave). On the loading screen it cancels the start, as its Cancel does. |

The mouse: a click on the video pauses or plays at once (1.2.0; 1.1.3 waited the double-click time), a double click is full
screen and puts the play state back to what it was before its first click, the wheel is volume, Mouse 4 / 5 are back /
forward. Every button of the player names its key in its tooltip. The Skip pill's X (1.12.3) hides the pill for the rest of
its part and skips nothing; a seek back into the part keeps it hidden. Its tooltip names no key: pointing gives it no focus,
so an Esc then is the player's (full screen); Esc hides the pill with the keyboard on it. Its target is 44 square around
its 32 circle, so a click just outside the circle still hides the pill. With another app in front (1.12.2), moving the mouse over
the player shows its controls (taking no focus), and one click on a control does what it says and brings Nixie to the front;
a click on the video pauses or plays then too. A drag from the other app across the player (a file, a text selection)
leaves the controls hidden.

## How the player's keys are routed (1.3.1)

One router takes every key that reaches the window while the video is shown, before the focused control can
(`PlayerKeyRouter` in FluentFin.Core decides, `MpvPlayerKeys` and the player page's root key handler apply it). It works the
same in every layout theme (Classic, Drive-in, Cinematic, Editorial), playing or paused, windowed or full screen: themes
restyle and re-lay out the controls and never change a key (`PlayerKeysContractTests`).

| The keyboard is on | Space | Arrows | Home | End, Page Up/Down | Enter | Every other player key |
|---|---|---|---|---|---|---|
| The video, nothing, the title bar, a control the mouse clicked | play / pause | seek (Left/Right), volume (Up/Down) | the start | not the player's | the focused control's | the player's |
| A button of the bars (Tab put it there, or a menu that closed gave it back) | play / pause | seek, volume | the start | not the player's | presses the button | the player's |
| The seek bar | play / pause | seek, volume | the start | nothing (the bar would move its thumb and seek nowhere) | | the player's |
| A list, tab strip or panel of a theme (Cinematic's player tabs and its panel) | its own (picks) | move within it | its own | its own | picks | the player's, but a gamepad's X (1.22: subtitles on or off), which does nothing in a list, a panel or an open menu |
| An open menu, flyout or dialog (speed, volume, audio and subtitles, the "?" sheet) | its own | its own | its own | its own | its own | its own: Esc closes it, then the player's keys work again |
| A text box | the text's | | | | | |

- **The mouse never takes the keyboard from the player.** The bars' controls, the Skip and Next pills and Cinematic's player
  tabs take no focus from a click (Tab and Narrator still reach each one), and after any click, drag or wheel notch on the
  player the keyboard is the player's again if it was elsewhere (the title bar, nothing, a theme panel's button). Every key
  works at once after a click, while the controls are still showing.
- **A held key** repeats only the seeks, the volume, the speed steps and the subtitle timing's 0.1 s step; a held Shift+Z or Shift+X, Space, K, M, F, F11,
  Alt+Enter, Shift+N, Shift+P, S, C, V, B, I, Home, a digit or Backspace does its job once. On the loading screen (1.12.2:
  with Nixie's controls it stays until the item plays) a held Enter or Space presses its Cancel once: the Enter held from the
  film's Play no longer repeats onto Cancel and calls the start off. Space does nothing there at all (it is play and pause,
  and a viewer pressing it to pause was sent back); Enter, Esc and the Back keys still cancel the start. While the loading
  screen covers them, the player's controls are out of reach: Tab, the D-pad and Narrator meet only the screen's button.
- **Escape** stays the page's, one thing per press (1.6): with the keyboard on the Skip pill or its X, the pill hides (1.12.3,
  `MpvPlayerControls.HideSkipFromKeyboard`); otherwise an open menu or flyout (its own Esc), then the Playback stats
  panel, then a theme's panel, then "Skip this every episode?" as Not now, then full screen ends; in a window it shows the
  controls. With the keyboard in Cinematic's panel the order is the same (`MpvControlsViewModel.ClosePanels`).
- **A dialog over the player** (F1's sheet, a confirmation) has every key (1.4.0: the router sees the open dialog itself,
  `PlayerFocus.Modal`; in 1.3.1 F, M, the digits, K and Shift+N still acted under the sheet). Esc and F1 close the sheet.
- **Not in the key matrix, by design** (`tools\ui-harness\keys-matrix.ps1` checks every other context in all four themes):
  paused with the controls auto-hidden (a paused player always shows its controls; they hide only while playing), and the
  keyboard on Previous on a first episode (disabled there, so it cannot hold the focus: the matrix plays the second episode).
- Before 1.3.1 the player listened on its own grid and a focused button kept Space and Enter: after the volume, speed or
  tracks menu closed (by a click or Esc), Space opened it again; with the focus on Full screen Space left full screen; with
  the focus in the title bar no player key worked until the controls hid. While paused the controls never hide, so it stayed.

## Click and double click (1.3.1)

Each habit here has a switch in Settings > Playback > In the player (1.13), on by default. With "Click the video to pause or
play" off, a click on the video only shows the controls. With "Double-click the video for full screen" off, a double click
counts as one click: its first click plays or pauses (when clicks do), the second adds nothing, and full screen stays as it is.
With "Change the volume with the mouse wheel" off, the wheel does nothing over the player. The keys and buttons below work
either way.

A click on the video plays or pauses at once. A double click on the video toggles full screen and leaves the play state as it
was before it: the second click undoes the first one's pause or play (the picture holds for the moment between the two clicks,
as on YouTube and in MPC-HC). The system's double-click time decides what is a double click. The bars' scrims, where they only
fade into the picture (the bottom bar's top edge, the top bar's bottom edge), are the video: in 1.3.0 a double click there did
nothing, and a double click whose first click showed the bars under the pointer neither paused nor went full screen. A theme's
solid console (Drive-in's) is a control. A double click on a control is two clicks on it (a button pressed twice, the seek bar
seeked twice) and never toggles full screen. The keys work straight after either.

## Rules

- Every key does one thing; the global and player maps never share a key (tested).
- No shortcut fires while the focus is in a text box, password box, search box, number box or editable combo box, except the
  keys that type nothing: the Back and Forward keys (1.7.5) and a gamepad's B (1.12.2), when the box doesn't take it. The
  mouse buttons are not keys and always work. A dialog or menu being open also stops them (Esc and the open control's own
  keys are theirs).
- A quick second press (Enter, Space or a gamepad's A, 1.12.2) while the page the first one opened arrives is held back, with
  its key-up: within 400 ms of the page coming (ArrivalFocus's grace), or a held press's repeats on the page it opened. Before,
  it pressed whatever held the keyboard for that moment (the title bar's Back, a top-bar tab, the new page's Play): the page
  opened and went straight back, or the film started. Only a page a press opened arms it (a page a click, Back or a refresh
  brought holds back nothing); not in a text box.
- No CapsLock or Insert chords (Narrator's keys); no Windows-reserved chords (Win, Alt+Tab, Alt+F4, Ctrl+Shift+Esc).
- Back and Forward use the page history of the window's frame. Back from the player drops the player from the forward
  history, a player page replacing another keeps one entry, and Forward never starts playback.

## Considered and left out

- Frame step (`,` `.`) and End: the bridge has no command for them (`docs/BRIDGE.md` §4). Speed and subtitle timing got
  theirs in 1.2.0 (`set_speed`, `set_subtitle_delay`), with mpv's own keys (`[` `]` Backspace, `z` `x`): with mpv's
  controls mpv's default bindings answer the same keys (its `[` and `]` change the speed by 10 % rather than a step).
  `<` `>` (YouTube's) were the other candidate; they are Shift chords on most layouts, and `[` `]` match mpv.
  `[` and `]` are the keys of a US layout (VK_OEM_4, VK_OEM_6): on others the key in that place.
- Backspace as Back: too close to text editing and it would add nothing to Alt+Left and Mouse 4.
- F11 outside the player: a full-screen window without the title bar has no use on the browsing pages.
- The built-in player's own global key hook keeps its keys as they are (Space, arrows, S, F, Up/Down); it is not the player
  Nixie ships with.
