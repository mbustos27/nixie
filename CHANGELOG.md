# Changelog

## 1.26.1 - 2027-01-02

Fixes for credits, rewatching and short plays.

- **Player**
  - The first Play after Nixie starts freezes the window for less time.
  - On the loading screen, a gamepad's A presses Cancel again.
  - An episode with a scene after its credits no longer moves on during the credits. Next episode is still there to press,
    and the next one starts after the scene. A preview of the next episode that the server marks is not waited for,
    unless "Ads and previews the server marks" is off.
- **Shows**
  - On Jellyfin, Play on a show you are watching again goes on with the next episode of your rewatch, as it does on Silo. It
    starts with the second episode you watch again. "Include shows I'm rewatching" in Settings turns it off.
- **Continue watching**
  - On Jellyfin, a film or an episode you stop after half a minute or more keeps its place, as it does on Silo. The server
    forgets a place in the first 5 percent. This works when you close Nixie too. A place another device left since, and a
    watched title, stay as they are.

## 1.26.0 - 2027-01-02

Watch something only together with a friend, and start a show over.

- **Watch only together**
  - You and a friend can agree to watch a film or show only together. Choose "Only watch with" and their name in its menu;
    nothing is locked until they say yes. For a show it covers every episode.
  - It then plays for either of you only in a watch party together. Play shows a panel with one press to invite them, or to
    join them when they have invited you.
  - If your friend leaves, it pauses. If their connection drops, it pauses after 2 minutes.
  - Ending it takes both of you. With no answer for 3 days, you can end it alone.
  - Play all and Shuffle skip titles you watch only with a friend, and say so.
  - The Friends page lists what you watch only together, and the questions that wait for you.
  - Both of you need Nixie 1.26 or newer.
- **Start over**
  - Clear the watched marks and resume points of a show or one season, to watch it again. Undo is there for 30 seconds, and
    one that is cut off when Nixie closes is finished at the next start.
  - On Silo, Up next goes to the first episode of what you started over.
- **Shows**
  - "Go to series" from an episode opens the show on its first season.
  - On Silo, marking an earlier season or episode unwatched no longer moves Play back to it: Play goes on after what you
    watched last. To watch a season again from its start, use Start season over.
- **Updates**
  - Fixed: with two Nixie windows open, an update download could fail just as the other window finished.
- **Playing**
  - Fixed: on a busy PC, a video could play with a black picture.
- **Closing**
  - Fixed: closing Nixie right after something played could end in a crash once the window was gone. Nothing was lost by it.

Known: the lock holds in Nixie only; another app still plays the title. On Jellyfin, Up next can still point past a season
you started over. A list sent from another device that starts at a title you watch only with a friend waits there.

Not checked: the lock between two real homes, and Start over on a real server of someone's own.

## 1.25.3 - 2027-01-02

Fixes for watching a show again, commentary tracks and short plays.

- **Watching a show again, on Silo**
  - Up next and the show's Play go on with the next episode of your rewatch, not with the first one you haven't seen,
    seasons later. It starts with the second episode you watch again. "Include shows I'm rewatching" in Settings turns it
    off.
  - A show you hide from Home stays hidden until you watch it again.
- **Short plays, on Silo**
  - A film or episode you watched for only a minute keeps its place and shows in Continue watching.
- **Audio**
  - A film or episode starts with its normal audio, not the commentary, also when the file has the two names mixed up.
  - A commentary you pick is remembered for that film or episode only. The next episode starts with the normal audio.
- **The log**
  - It says more when something goes wrong: skips, watched and favorite marks, lost connections, how the last run ended
    and why a track was chosen. It no longer holds the server's address when a sign-in fails.

Known: a show watched to its end and hidden on another device can still show in Up next. When a file's stereo sound is
the normal audio, its surround sound is a commentary and nothing else tells them apart, the commentary can still start.

Not checked: these fixes on a real server of someone's own; they ran against stand-ins and a test Silo.

## 1.25.2 - 2026-12-30

A fix for Our list.

- **Friends**
  - A title a friend added to Our list just before you turned Friends off is there when you turn it on again.

Not checked: two homes through the real friend server.

## 1.25.1 - 2026-12-30

Fixes for Friends and Home.

- **Friends**
  - A title a friend added to Our list while you had Friends off shows up within seconds of turning it on, not up to an
    hour later.
  - Lists come back sooner when their file is damaged or in use by another program, and the page says so when they can't
    be read.
  - When the age-limit check for suggestions gets no answer, Nixie asks again by itself.
  - "Make a new key" says that your lists and what you share go too.
- **Home**
  - After you play a title from the top of Home and go back, Play still names that title, and Resume shows where you
    stopped.
  - A Home page that couldn't be refreshed no longer replaces a newer saved one.
- **Show pages**
  - Back to a show's page puts its episodes at the same height as before.
- **Dates and times**
  - Dates are month first, and update times are 12-hour.

Not checked: two homes through the real friend server.

## 1.25.0 - 2026-12-30

Friends, redone as one page, with a list you and a friend share.

- **Friends**
  - Friends has its own place in the top bar, with a count of what is waiting.
  - The page is new in all four themes: your friend large, with the poster and backdrop of what they watch.
  - One switch turns on Friends. What the server sees is said beside it. When something you shared before is shared again,
    Nixie says so.
  - A new friend's card asks once what they see. Nothing is shared until you choose.
  - Suggestions show the poster and the note, and say when a title isn't in this library.
  - During a watch party, "Watch party" on the Friends page opens it.
- **Our list**
  - Titles you and a friend both want to see. Your friend is asked once, and either of you can add and remove.
  - "Add to our list" is in a title's menu and on a suggestion.
- **Kept safe**
  - What you share and your lists are kept when their file is damaged or in use by another program.
  - A friend's question about a list waits for your answer, also after turning Friends off and on.
- **Fixed**
  - After Dismiss, Enter no longer opens the next suggestion.
- **Good to know**
  - Our list needs 1.25.0 on both PCs.
  - Going back to an older Nixie loses the lists on that PC.

Not checked: two homes through the real friend server, a copy of an older Nixie on the other side, a real gamepad, 150%
scaling, the light theme, a screen reader. The TV app does not have the new Friends page.

## 1.24.1 - 2026-12-30

Fixes from a review of Home and of the film, show, season and episode pages.

- **Film, show, season and episode pages**
  - After you stop a film or episode part way, its page offers Resume and Play from start right away.
  - Marking a film or episode watched, or resetting its progress, clears Resume on its page.
  - A show whose seasons couldn't be loaded says so and offers Try again.
  - A page that couldn't be loaded no longer shows a Play button, and the keyboard is on Try again.
  - In narrow windows, episode menus (Classic), the Cast & crew link (Editorial) and the cast names (Drive-in) are no
    longer cut off.
  - A refused delete or progress reset now says so.
- **"No longer on the server"**
  - Nixie says this only when the server itself says it about that title, not when the server is busy, refuses the
    request or is down.
- **Home**
  - Going Back to a Home that couldn't load everything tries again, and the message goes away once the rows load.
  - Try again on New films and New shows works after you leave Home and come back.
  - Going Back to Home no longer shows an older Continue watching row.
  - Home no longer says there is nothing to watch when its New rows couldn't be loaded.
  - Editorial: the keyboard stays on its Up next title when Home refreshes, and returns to it with Back and after Undo.
  - Home reads less from the server after you mark or favorite something and go back.
- **Dates**
  - Episode and update dates are month first, as everywhere else: "Mar 28, 2022".

Known: after Back from the player to Home in Classic and Cinematic, Play can name another title. In Editorial, Back to Home
can put the keyboard on Full details. In Drive-in, Back to a show can land a little off from where you were. These were
there before 1.24.1.

Not checked: a real server, a real mouse or gamepad, 150% scaling, high contrast, a screen reader. The TV app does not have
these fixes yet.

## 1.24.0 - 2026-12-30

Watch together, reworked: pressing play is enough.

- **Watch together**
  - Once you are in a party, a film or episode one of you starts opens and plays on the other's PC at the same place, when
    their library has it. The next episode follows. If something else is playing there, Nixie asks first.
  - Either of you can pause, play and move, and whoever starts a title leads, no matter who sent the invite.
  - A party bar on every page says who you are with and what is happening, with Leave. It is there in all four themes.
  - When one PC is still loading, the other waits for it, up to 15 seconds.
  - A short connection drop through Nixie's relay reconnects by itself, and a party that ends says why.
  - A title that isn't in the other library is said plainly. Silo episodes are matched by their show, season and episode.
  - The log says what a party did, without names or titles.
- **Good to know**
  - Both PCs need 1.24.0 for this. With an older Nixie on one side, a party works as it did before.
  - It needs Nixie's own player controls, not mpv's.
  - Signed in to Silo through its Jellyfin address? Sign in to Silo in Settings too, so Nixie can start what a friend plays.

## 1.23.11 - 2026-12-28

Fixes for 1.23.10's three known issues, and for problems found in a review of Home and its rows.

- **Home**
  - Home no longer says "Nothing to continue or up next" when the server could not be read. It keeps the saved rows, says
    a part of Home couldn't be loaded, and reads again when Home is opened after a short wait.
  - Keyboard focus stays on the same title when a Home row updates, in Classic, Cinematic and Drive-in.
  - On Silo, Home shows the new position right after you stop playing.
  - After you mark an episode watched in Continue watching, the next episode shows in Up next. Titles marked watched in
    the app show as watched the next time Home opens.
  - A row whose library could not be read keeps its saved titles, and a card removed from a row stays removed.
  - When every title in Continue watching is older than the hide-after limit, Home says so and names the setting.
- **Libraries (Silo)**
  - A library that the server asked to wait now says so, and until when, instead of looking stuck. After repeated waits
    a large library loads in smaller steps.
  - A library that stopped loading on an error now offers "Load the rest".
  - The Unwatched count updates at once when a title is marked watched elsewhere.
- **Seasons, episodes and collections**
  - One that is no longer on the server is said to be gone, not refused.
- **Watchlist and watch parties**
  - Removing a watchlist title while Silo can't be reached says why, every time.
  - A watch party that ends no longer shows "Connecting…" for a moment, and its last line stays.
- **Under the hood**
  - A damaged saved file's backup copy is kept when another sign-in is removed.
  - Pages no longer open seconds late when another Nixie window is frozen.
  - The release check keeps a crash's module, code and stack, and repeats the play-and-leave path. The crash seen once
    while 1.23.10 was checked did not come back in 300 rounds and 60 cold starts.

Not checked: a real server, a real mouse, wheel or gamepad, 150% scaling, high contrast, the light theme, a screen reader.
The Home fixes were seen off-screen in Classic, Cinematic and Drive-in, not in Editorial. The new library and "gone"
messages were tested as text and not seen on screen. The TV app does not have these fixes yet.

## 1.23.10 - 2026-12-27

Fixes from a review of libraries on Silo, and the small problems the 1.23.9 reviews left.

- **Libraries (Silo)**
  - A library that could not be read now says why: the server refused, is busy, asked Nixie to wait, or no longer has the
    title. Before, every failure said to check this PC's connection.
  - A big library no longer stops part way when the server asks for a pause: Nixie waits (up to 2 minutes a pause) and
    goes on. If the read still stops, the count says the rest didn't load and a "Load the rest" button reads on from there.
  - "Date played" and "Play count" are no longer offered on a Silo library page, where they could not sort. A genre page
    keeps both, and Jellyfin is unchanged.
  - Marking a title watched updates the Unwatched count and titles not drawn yet. Clear filters goes over the library once.
  - A library's view (size, layout) is kept for each server and user.
- **Collections and pins**
  - A failed collections read is no longer asked 8 times at start, shows after a second, and is forgotten when you
    switch profile or enter your PIN.
  - A damaged pins file is kept aside before it is written over, and two windows saving pins at once no longer lose a save.
  - A Silo collection page opened early no longer keeps Watched and Favorite.
- **Watchlist (Silo)**
  - A title with a request under way can be removed while the list is refused: the first press says the request may stay,
    the second removes it.
- **Seasons**
  - Coming Back to a page left mid-scroll, the first wheel notch or arrow counts again. A press on Editorial's scroll bar
    that moves nothing no longer lingers.
- **Under the hood**
  - A start where the player's helper exits early reports its exit code every time.

**Known issues:**
- A long wait asked by the server looks like a load that is stuck; nothing on the page says Nixie is waiting.
- A season, episode or collection that is gone is said to have been refused.
- A library read that stops on an error (not a pause) gets no "Load the rest" button; R reloads it.

Not checked: a real server, a real mouse, wheel or gamepad, 150% scaling, high contrast, the light theme, a screen reader.
The "Load the rest" button was seen in Classic and Editorial only. Most Collections, pins and watchlist fixes were tested
in code and not seen on screen. There is no matching TV release yet.

## 1.23.9 - 2026-12-27

Fixes for 1.23.8's known issues, and for problems found in a review of ratings, the watchlist and collections.

- **Seasons (Drive-in and Editorial)**
  - Drive-in: if you pick a season, move the mouse away, come back and scroll the strip while that season's episodes are still
    loading, the strip now stays where you put it.
  - Editorial: with the arrow keys, Down from the top bar goes back to the season you left with Up. Once you move along the
    bar, Down does what it did before.
  - Scrolling right after a pick, while the list is still gliding, now counts as your scroll and is kept.
  - Drive-in: seasons you scrolled to no longer leave an empty gap before Season 1.
- **Ratings (Silo)**
  - A rating made just before Nixie closes, or changed while the first one was still being sent, is sent at the next sync.
    Before, the next sync could remove it from this PC.
- **Collections**
  - A collection list that could not be read now says so, with Try again. Before, it showed "No collections yet".
    A refusal by the server is called a refusal, not a connection problem.
  - Silo: a collection's page no longer shows Watched and Favorite, which could never work there. Jellyfin keeps both.
  - Save no longer makes a second copy of a collection when the list could not be read.
- **Pins and saved filters**
  - A save that failed now says so. A pins file that could not be read is no longer written over, and a pin made in a second
    window is kept.
- **Watchlist (Silo)**
  - A refused Watched no longer stays lit, a slow read no longer brings back a title you just removed, and removing a
    title whose request was already sent says the request stays.

**Known issues:**
- A touchpad swipe or a finger pan that joins a glide right after a pick can still be undone when the mouse leaves.
- Two windows saving pins in the same instant can still lose one save.

Not checked: a real mouse, wheel, touchpad, pen or finger (a test hook stands in), 150% scaling, high contrast, the light
theme, a real gamepad, a screen reader, a real server. The new notices were tested in code and not seen on screen, except
the collections one. Cinematic and Classic were not rerun after the last season fix. There is no matching TV release yet.

## 1.23.8 - 2026-12-27

Fixes for 1.23.7's known issues: picking and browsing seasons with the mouse in Drive-in and Editorial.

- **Drive-in**
  - After you pick a season with the mouse, the season strip settles as soon as the mouse leaves it (a moment after a tap).
    Before, a season number at its edge could stay cut until you used the keyboard.
  - Clicking a season no longer shifts the season tubes under the mouse, so a double click stays on one season.
  - On shows with many seasons, a season number in the middle is no longer cut at the strip's edge at some window widths.
    At those widths the strip shows up to about 23 px less at its far end.
- **Editorial**
  - After you pick a season with the mouse, the picked line is shown whole as soon as the mouse leaves the list.
  - Pressing Enter on a season and moving on at once with the arrow keys no longer jumps the keyboard back.
  - In a window 1400 px wide or wider, Up from the first season now goes to the top bar.
- **Both**
  - Seasons you scroll to after a pick stay where you put them.

**Known issues:**
- Drive-in: if you pick a season, move the mouse away, come back and scroll the strip while that season's episodes are still
  loading, the strip can move back to the picked season when they arrive.
- Editorial: with the arrow keys, Down from the top bar does not return to the season list; Tab and a gamepad's Down do.

Not checked: a real mouse, pen or finger (a test hook stands in for the mouse), 150% scaling, high contrast, the light theme,
a real gamepad, a screen reader, a real server. Cinematic and Classic are unchanged and were not rerun. There is no matching
TV release yet.

## 1.23.7 - 2026-12-26

Fixes for 1.23.6's known issues: season lists in Editorial and Drive-in.

- **Editorial**
  - Up and Down now leave the season list from its first and last line, with a gamepad or the arrow keys, so the episodes can
    be reached in a narrow window too.
  - A season picked with a screen reader while the keyboard is on another season is scrolled into view.
  - The focus ring on the first poster of a row is no longer cut off at its top and left.
  - In a narrow window Home's top picture is no longer dimmed past the end of its title.
- **Drive-in**
  - The first and the last season of a long show no longer leave a season number cut so that it reads as another number, at
    any window width.
  - When a show gains a season while its page is open, the season you are on stays in view in the season strip.
- **Changed by this**
  - Drive-in: with the first season current, the first number can sit up to about 55 px right of the "SEASON" label at some widths.
  - Drive-in: a season picked with the keyboard or a screen reader now gets the strip settled around it. After a mouse click
    nothing moves.

**Known issues:**
- Editorial: in a window 1400 px wide or wider, Up from the first line of the season list stays there (nothing is above it);
  Left and Tab leave it.
- Drive-in: after a season is picked with the mouse, the strip stays where it is, also when the window is resized, until the
  keyboard leaves it; a season number at its edge can be cut then.
- Drive-in: a season in the middle of a long show can still show a cut number at some window widths.

Not checked: real mouse clicks, 150% scaling, high contrast, the light theme, a real gamepad, a screen reader itself, a real server. There is no
matching TV release yet.

## 1.23.6 - 2026-12-25

Fixes for words over pictures: titles, tabs and season lists stay readable and in view over a bright picture, in narrow windows
too.

- **Words over a bright picture**
  - Titles and descriptions over a bright backdrop stay readable in narrow windows, and on Drive-in's screen at any size. The
    shade behind them now reaches as far as the words do.
  - Classic: the top bar's tabs stay readable when you scroll a movie or show page, in the dark and light themes.
  - Cinematic: minimize, maximize and close stay visible on a scrolled page.
  - Editorial: an episode's big number and the player's episode line stay readable over bright pictures.
- **Shows with many seasons**
  - The season you are watching is in view in the season list when the page opens (Drive-in, Cinematic, Editorial).
  - Seasons you scrolled to stay where they are when you mark an episode watched. The list moves to another season only when
    you pick one or the window's width changes.
  - Drive-in: a season number at the edge of the strip is cut less often so that it reads as another number.
  - Editorial: a show with many seasons no longer pushes its episodes off the first screen. The season list scrolls on its own
    and opens on a whole line; Up, Down, Home, End, Page Up and Page Down move along it, and Tab leaves it.
- **Also fixed**
  - See all pages open with the keyboard on the first card, not on Back.
  - Drive-in: a long episode name ends in "…" on a card, and all letters A to Z fit the library's letter row in a narrow window.
- **Changed by this**
  - Where a title or description runs far across a picture, more of that picture is shaded than in 1.23.5. The shade is set to
    the lightest that keeps the words readable over an all-white picture. On Drive-in's screen the shade fades out past the
    words, so the rest of the picture stays close to its brightness in 1.23.5.
  - Editorial: in a window under 1400 px wide, a show with 5 or 6 seasons now has a season list that scrolls (3.5 lines show);
    in a wider window the list scrolls from 7 seasons (5.5 lines show).
- **Tests only**
  - The release build's tests that sometimes failed for no reason were made reliable. Nothing in the app changes by this.

**Not checked:** a 2K window and 150% scaling, high-contrast mode, the light theme beyond Classic's top bar, and a real server:
this was verified on simulated servers with generated pictures, at 1920 and 1100 px wide.

**Known issues:**
- Editorial: the keyboard's focus ring on the first card of a row is cut off at its top and left.
- Drive-in: the first and last seasons of a long show can still show a cut number at some window widths.
- Editorial: in a narrow window a gamepad's D-pad does not leave the season list (the same in 1.23.5). Tab does.

## 1.23.5 - 2026-12-24

One change for 1.23.4: Nixie's memory no longer grows with each page you open.

- **Memory**
  - Nixie now uses Windows' newer memory heap (Windows 10 version 2004 and later; older Windows ignores the setting). Nixie's
    memory no longer grows with each page you open, and it holds about 100 to 200 MB less after an evening of plays.
  - Cause found by measurement: the old heap kept memory Nixie had already freed; nothing was leaking.

**Not checked:** hardware-decoded video, 4K or HDR, and plays longer than a few seconds on this heap; measured with short
software-decoded plays on a simulated server. If Nixie closes by itself during playback after this update, 1.23.4 stays on the
releases page: uninstall, install 1.23.4, settings and data are kept.

## 1.23.4 - 2026-12-24

Small fixes for 1.23.3: the friend inbox comes back after sleep in more cases, Home on Silo says the right thing when one row
can't be read, and Nixie's logs mask secrets in more shapes of text.

- **Sleep and waking**
  - After sleep the friend inbox comes back by itself even if something went wrong as the PC went to sleep. Before, it could
    stay off until Nixie was restarted.
  - Going to sleep twice in quick succession no longer lets the first sleep's check undo the second one's pause.
- **Home on Silo**
  - When only Continue watching couldn't be read and the rest of Home loaded, Home says "Some of Home couldn't be loaded"
    again, not "Can't reach the server". A server that answers nothing still reads "Can't reach".
- **Logs**
  - A token or a play's id in a quoted value that is cut off before its closing quote is now masked too, in the player
    backend's log and in Nixie's own; so are a bare key with a quoted value (`token="..."`) and, in Nixie's own
    log, a `headers` object that is cut short.
  - Secrets inside escaped JSON (text where every quote has a backslash before it) are masked too.

**Not checked:** a real sleep or wake, and a real server: this was verified against a simulated Silo server and stand-ins only.

## 1.23.3 - 2026-12-24

One fix for 1.23.2: Up next is no longer empty on Silo profiles that mix next episodes into Continue watching.

- **Fixed**
  - Up next was always empty on Silo profiles that mix next episodes into Continue watching. Home now shows those episodes in
    Up next: Drive-in's sign no longer says "Nothing up next", and Classic gets its Up next row.
  - On those profiles Continue watching keeps only what is part-way through, so in-progress titles that were cut at the row's
    limit get their places back.
  - "Include shows I'm rewatching" turned off now leaves the next episode of a show you're watching again out of Up next on
    Silo, also on profiles with a separate Next Up row, where the switch was never read.
- **Changed by this**
  - This reverses what 1.12.3 did: Continue watching used to hold both kinds in one row, as Silo's own Home shows them.
  - On such profiles Cinematic's and Editorial's Up next list runs in-progress first, then next episodes. Editorial's five
    lines beside the hero keep two places for next episodes, as they do on other servers.
  - "Hide after N days" applies to Continue watching only, not to next episodes, the same as on profiles with a separate
    Next Up row.
  - On a profile with many next episodes, opening Home can make up to five more requests to the server than before. The
    number is bounded, and Nixie's hourly limit on requests stops them.

**Not checked:** a real Silo server: this was verified against a simulated Silo server only. Hiding a next episode sends the same
request as 1.23.2.

## 1.23.2 - 2026-12-23

Fixes for 1.23.1: an episode resumed or moved into its credits no longer jumps to the next one, Nixie now hears the PC going to
sleep and waking (it never did), and Nixie's log no longer holds the ids of your plays.

- **Up next**
  - An episode resumed, or moved, more than ten seconds into its marked credits no longer moves on to the next episode at once.
    The prompt (in Drive-in, the Up next board too) appears with a full ten-second countdown from where you landed, in all four
    themes, on Jellyfin and on Silo. Moving again while it counts starts the count again; moving back out of the credits ends it.
  - Playing into the credits counts from their start, as before. With auto-play off nothing is counted and nothing advances, as before.
  - A countdown no longer starts again at ten when playback stalls and the position is corrected backward by a few seconds.
- **Sleep and waking**
  - Nixie's two steps for a PC going to sleep were never run: Windows' notice was asked for in a way that never delivered it,
    in 1.23.1 and in the releases before it. It is delivered now. Going to sleep, a watch party is ended and your friend is told
    before Windows is given the go-ahead (Nixie waits one second at most), an invite that is out is taken back, the friend
    inbox's connection is let go, and the player lets go of the frames it holds. Waking, the friend inbox connects again.
  - The friend inbox connects again after a sleep also when Windows does not say the PC is back, as on a PC woken over the
    network and used from afar: Nixie notices by itself that the PC slept, within a few seconds of the wake (up to 30 seconds after a sleep shorter than about five seconds). A sleep that was
    called off holds the inbox 30 seconds at most.
  - Limits: a sleep ends a watch party however short it is (a lid closed for a moment too); Nixie does not start it again.
    All of this is proven by sending this PC's Nixie the notice Windows sends, and with a test clock. It was not tried with
    a real sleep.
- **Privacy**
  - Nixie's log names a play by a short name made from its id (p- and eight characters), not by the id itself: in its own lines,
    in the player's error lines, in the addresses of a Silo server (where the id is part of the address), and in the log of the
    player's own process. What Nixie tells the server is unchanged.
  - A log line of many backslashes inside an unclosed quote could hold up logging for a minute or more, in Nixie's log and in
    the log of the player's own process. The patterns that did this no longer do.
- **Fixes**
  - Back from the player puts the keyboard on Play when Play was what you pressed, also after a touch or a pen moved a row by one
    of its posters first, and when the mouse wheel was turned after a poster was pressed. The poster could get the keyboard instead.
  - A page you came back to within a moment of leaving keeps reacting to changes (a row whose card is added or removed, a setting
    that changes). Read in the code in 1.23.1, not seen happening; the same fix Home's rows had there.

**Checked:** on the final build: 2,917 app tests passed, 0 failed; 11,637 Core tests passed, 0 failed (three full runs in a row
before the last changes; after them one run failed a single port-opening test, a fault of the test, and the rerun passed; the friend-test row that failed in full runs of 1.23.0 was the tests' own fault: they read
a result before the step that sets it had finished); 963 of the player's bridge, window, token and sign-in tests passed.
The end-to-end run of crashes, closes and sign-outs against the real player process and a test server passed, every scenario.
Off-screen on the final build, against test servers and a copy of the relay on the build PC: a resume and a move into the
credits on a test Jellyfin in Cinematic and Editorial, and on a test Silo in Classic and Drive-in; Play's start in Classic and
Drive-in; Watch together in Classic and Drive-in; resuming from Continue watching on a test Silo in Drive-in; memory after six
plays in Classic and Editorial. Play's start showed one slow answer of the window in both themes while the test suites ran
beside it, and none when run alone.
On the build before the last changes (the friend inbox's wake, and how the standby notice is asked for), not repeated: a
resume and a move into the credits on a test Jellyfin in Classic and Drive-in; Up next and the countdown in Classic and
Drive-in; Back during a start in Drive-in; a clicked poster and Back in all four themes (in Editorial: the details that open
in place, Full details, and Back to them); memory after six visits in Classic and Editorial.
On earlier builds of this release only: the credits on a test Silo in Cinematic and Editorial; Play's start in Cinematic and
Editorial; Back during a start in the other three themes; resuming from Continue watching on a test Silo in Classic.

**Not checked:** a PC really going to sleep or waking: the steps above run for the first time on real PCs with this release.
Real servers, a real gamepad, a real touch screen or pen (the touch and pen fix is tested on its rule, not with a finger), and
two real PCs. The redirect change of 1.23.1 was still not run against a real Silo server. The full basics gate was not run.

**Known, not fixed:** memory still rises a little with every Settings visit (about 2 to 3 MB after the first few) and every play
(about 8 to 13 MB). Both are outside the .NET heap, and the cause is not found. The first Play after starting Nixie still holds the
window for about a quarter of a second. On Silo, a subtitle's signed address can still show on mpv's own stats page. The known
issues of 1.22.0 still stand, except the token on mpv's pages and the sign-in sent along with a redirect. There is no matching TV
release yet.

## 1.23.1 - 2026-12-23

Play starts without freezing the window, Drive-in has an Up next board in the player, Play on a show starts the episode that is
really next, and the player no longer passes your sign-in on when a server redirects a video.

- **Play**
  - Pressing Play on Home no longer freezes the window. The first Play after starting Nixie held it for 1.3 to 1.6 seconds before, and
    for about a quarter of a second now (0.20 to 0.26 seconds in our test: the build PC, a test server, a development build).
  - The player gets ready when you are about to play: rest the pointer on a Play button or a Continue watching card, or move the
    keyboard to one, and it starts ahead. If you don't play, it is shut down again after a minute.
- **Up next**
  - Drive-in: near the end of an episode a marquee board stands over the prompt, with UP NEXT, the next episode's name, and the seconds
    in nixie tubes. While the video is paused the count holds and the board says so. The boards are larger on a large window.
  - **Play** on a show or a season now names, resumes and queues the same episode, in all four themes. Before, a show with episode 3
    under way could say "Play S1 E1" beside episode 3's time left, and play episode 1. The cases:
    - an episode under way is resumed, wherever it is in the season ("Resume S1 E5");
    - when the episode you played last is finished, Play names the first one after it that isn't;
    - an episode you had watched and started again is resumed;
    - on Silo, Play follows the episode Silo names as next, unless that one is finished;
    - "Play from the start" starts at the beginning.
  - In a SyncPlay group, and with Play on another device, the episode you picked is the one that plays. The group could be sent the
    show's episode under way instead.
  - A film that is next in a queue is announced as "Up next", not "Next episode".
- **Memory**
  - Tidying up memory no longer holds the window while you use Nixie. While you are there it is a light pass in the background; the
    full one waits until nobody has used Nixie for a minute. When it doesn't get Nixie under the limit, the next one waits longer,
    up to ten minutes, instead of running every minute.
  - A gamepad counts as someone being there. Before, only the keyboard and the mouse did, so the full tidy-up ran while you moved
    around with a gamepad.
  - Editorial no longer keeps a library page for each title you open or each time you scroll a library to its end (there since
    1.3.0). In our test, 6 rounds kept 6 pages and about 300 MB before, and 1 page now.
- **Security**
  - The player no longer sends your sign-in to another address when a server redirects a video there. The limit: your sign-in now
    travels in the video's own address, as it already did for a converted video. A server, or a login page in front of it, that copies
    that whole address into its redirect still passes it on, and no player can prevent that.
  - Nixie's own seek-bar previews open the address the player opens, so they keep working with this change.
  - The play's own id, which the video's address now carries, is kept off mpv's own pages as the sign-in is. A Silo server
    can take it alone for that play's video.
- **Fixes**
  - After pressing R on Home, the Continue watching row starts at its first card, with the newest titles leading. It could be drawn
    several cards along, in 1.22.0 too.
  - Silo: Home is asked to reload once after a burst of library changes, not for each one, and a change that came right after a
    reload is no longer missed.
  - Silo: a show with no saved audio choice no longer puts four error lines in the log at Play.
  - Pressing Play on a show reads its episodes once, not twice.
  - Watch together: the PC going to sleep at the instant an invite was being made could, by our reading of the code, leave Nixie
    stuck. Not seen happening; the order is fixed.
  - A switch our tests use to count pages in memory is ignored by a release build.
  - Back pressed in the first moment of a Play puts the keyboard back on Play, or on the card that was played. It could be left
    in the Search box, where letters started a search, or on a row's See all. By our reading of the code, Up and Down could
    then pass over Home's rows too.
  - R pressed twice in a row on a page whose rows are all at their start loads it once. The second R could load it again.

**Checked:** 11,586 Core tests and 2,891 app tests passed, 0 failed. 961 of the player's bridge, window, token and sign-in tests passed.
Off-screen against test servers and a copy of the relay on the build PC: Up next in Classic and Drive-in, on a test Jellyfin and a
test Silo; Play's start, and Back during a start, in all four themes; a clicked poster and Back, in Classic and Drive-in;
the player's controls and the countdown in Classic and Drive-in; R on Home in all four
themes; memory after six visits (Classic, Editorial, Drive-in), and after six plays, six countdowns and six library rounds (all
four themes); seek-bar previews; Friends, Watch together, the friend inbox and Settings.

**Not checked:** real servers, a real gamepad, how long Play takes in a release build, and what a real Silo names as next when an episode
was left behind. The redirect change was not run against a real Silo server: there, a direct play through Silo's Jellyfin-compatible
sign-in now carries the play's own id in its address in place of the sign-in header. Two real PCs, the live relay, Narrator by ear
and 150% scaling, as in 1.23.0. The full basics gate was not run.

**Known, not fixed:** memory still rises a little with every Settings visit (about 2 to 3 MB after the first few) and every play
(about 8 to 10 MB). Both are outside the .NET heap, and the cause is not found. The first Play after starting Nixie still holds the
window for about a quarter of a second.
An episode resumed or moved more than ten seconds into its marked credits moves on to the next
episode at once; found in this release's tests, and there before it. On Silo, a subtitle's signed address can still show on mpv's
own stats page. After Back pressed in the first moment of
opening a page, a row on the page you came back to can stop reacting when one of its cards is added or removed, until that
page is opened again; read in the code, not seen happening. A play's own id is still in Nixie's log, so a log you send to someone holds the ids of the plays in it; each
is of use only while that play lasts. The known issues of 1.22.0 still stand, except the token on mpv's pages and the sign-in sent along with a
redirect. There is no matching TV release yet.

## 1.23.0 - 2026-12-23

Friends you can see online, Watch together in one click, a tidier Settings, and less memory used.

- **Friends**
  - The Friends page is a list of cards. Each friend has a status line and a **...** menu with **Share with**, **Find** (their title, when
    it shows) and **Remove**. Remove has an **Undo** that brings back the friend and what they sent.
  - **Friend status** is new, and off until you turn it on (Friends, **More options**). For each friend you choose **Nothing** (the
    default), **Online status** or **What I'm watching**. A friend who shares with you shows as Online, Away or Watching, with the title.
  - No position and no watch history are sent. In friend status, a profile with an age limit never sends a title: friends see
    "Watching".
  - **Add a friend** is one button and one panel: your link with Copy, and a box for a friend's link or code. People who ask are cards at
    the top, with **Add** and **Don't add**.
- **Watch together** (still Beta)
  - Pick a friend and press **Invite**. They get a card with **Join** and **Not now**. Nothing to copy, paste or type, and nothing joins
    by itself. Both need the friend inbox on and Nixie 1.23.
  - The two PCs connect directly when both have Direct link on and it works, and through Nixie's relay otherwise. The relay can't read or
    change what is sent. The screen says which of the two it is.
  - In the player, a chip says who you're watching with, with **Leave**. Both of you are told why a party ended.
  - **Join** opens the title's page when the server you use has it.
  - Removing a friend, turning the friend inbox off, or standby takes an invite back and ends the party.
  - Addresses, ports and pasted codes are still there, under **Connect another way**. An invite that names a typed address gets no
    one-click card. It is filled in there, and before you press Join a line says where it connects and that your friend will see
    your IP address.
- **Settings**
  - A new **Home** group. **Skipping** is one heading under Playback. Advanced is just above About.
  - **Find a setting** also finds the switches inside a list (kinds of collections, skip rules, saved sign-ins) and opens the list.
  - Choices with no obvious way back name their default, and several texts are plainer.
  - On a Silo sign-in, **SyncPlay** is off and names Watch together instead.
- **Memory**
  - A video you played no longer leaves its player page in memory. Every play did, since 1.0: about 45 MB a play before, about 10 after.
  - Settings no longer keeps a page for every visit, as 1.22.0 did (24 to 37 MB each).
  - Opening Settings, a library or the Watch together screen many times no longer keeps a copy of each in memory (except a library in
    the Editorial theme, see Known).
- **Security and privacy**
  - With mpv's own player controls (not the default), mpv's stats page, track list, console and file name no longer show your sign-in
    token. The limit: if mpv's helper script is missing or can't run, the stats page can still show the address, token included.
  - The player never hands a video's address to yt-dlp.
  - A subtitle that is still downloading when you stop a video is dropped, and its file is removed.
  - PRIVACY.md is up to date: friend status, the relay, and what the friend inbox's server sees and keeps.
- **Fixes**
  - Settings in Cinematic: Tab from Volume step keeps the next switch in view.
  - Friends: holding Enter on Add a friend no longer goes on to press Copy.
  - Settings: the credits card says Nixie, not the app's old name.

**Checked:** 11,493 Core tests and 2,844 app tests passed, 0 failed. Off-screen against test servers and a copy of the relay on the build PC:
Friends in Classic, Watch together in Classic and Drive-in and with Direct link on, the friend inbox, Settings in all four themes, and
memory after six visits (Classic, Editorial) and six plays (Classic, Drive-in). 818 of the player's bridge, window and token tests
passed, 1 skipped.

**Not checked:** two real PCs, the live relay, real routers, a real gamepad, Narrator by ear, 150% scaling, canceling a subtitle download
over HTTPS. The full basics gate was stopped at 4 of 436 jobs; those 4 passed.

**Known, not fixed:** memory still rises with every Settings visit (about 14 MB in our test), though only one page stays alive. About
10 MB still stays after each play. In the Editorial theme, a library page you opened a title from stays in memory (about 45 MB each
time in our test); the other themes let it go. Nixie can freeze for a long moment while it tidies up memory. After pressing R on Home,
the Continue watching row can be drawn scrolled several cards along, as in 1.22.0. On Silo, a subtitle's signed address can still show
on mpv's own stats page. The known issues of 1.22.0 still stand, except the token on mpv's pages. There is no matching TV release yet.

## 1.22.0 - 2026-12-22

Better Collections, easier subtitles, and safer sign-in away from home.

- **Collections**
  - Film series are found by title too, for servers that don't name them, and **Next in** suggests the next film of a series.
  - **This week** repeats less from day to day, and mostly stays put while you look at it.
  - A collection's page shows up to four of its films' posters when it has none of its own. A holiday keeps its row when its films are one series.
  - A poster that fails to load is tried twice more, and a card without one shows its title.
- **Subtitles**
  - **C** turns on your profile's language first, not the file's first track, and after that the track you last used. If only
    foreign-language lines show, it turns on full subtitles. C, V and B say what they did, and the bar shows whether subtitles are on.
  - **X** on a gamepad does what C does.
  - Track names are shorter: English (5.1), without the codec.
  - **Subtitle timing** is the one name for it now, with **Reset timing** in every theme. **Shift+Z** and **Shift+X** move subtitles a whole
    second. **Sync subtitles** and **Find subtitles** replace Subtitle tools.
- **PIN profiles on Silo:** when Silo wants the PIN again, Nixie asks once each time, after the video, then saves your place if Nixie is still
  open. Until then, **Enter PIN** is in the Account menu.
- **Sign-in away from home**
  - When a server's home address isn't encrypted, Nixie no longer sends your saved sign-in there by itself on another network. It asks first.
  - At home it can ask once too, if Nixie has no network saved for that server yet, or the network's name changed or is missing.
  - After you sign in there, the server list offers to remember the network, if it has a name of its own. More options forgets them.
  - **Requests** asks once on each network, at home too, before it signs in to Jellyseerr at an unencrypted address.
- **Playback on Silo:** Play and then Pause on a video that was left paused for long ends paused.
- **Accessibility:** Narrator is given the time on the seek bar, and names and messages it didn't get before. On Friends, the keyboard stays
  in the list after Remove.
- **Updates:** with two windows open, a download no longer fails because the other window has begun it.
- **Server list:** it fits a narrow window, so More options is no longer cut off.

**Checked:** 11,334 Core tests and 2,804 app tests passed, 0 failed. Off-screen against test servers: sign-in, Requests and the PIN prompt in
Classic and Cinematic, posters in Drive-in, track lists and the seek bar in all four themes.

**Not checked:** a real Silo server asking for a PIN again, a real Jellyseerr, a real second network, Narrator by ear, a gamepad in the PIN
prompt, 150% scaling on a real screen.

**Known, not fixed:** a film series can still be missed (4 of 8 were found in our test). Some posters stay blank until your next visit. On a
wired network Windows calls "Network", Requests asks once each time you start Nixie. If a server sends a video from another address,
the player's sign-in goes to that address too, as before. With mpv's own player controls (not the default), the stats page and the
file name can show your sign-in token on a converted video, as in 1.21.1: don't share a picture of them.

## 1.21.1 - 2026-12-22

Posters on Silo that stayed blank, videos that wouldn't stay paused, and other fixes. No new features.

- **Posters on Silo**
  - Collections, a collection's own page, More like this, the Calendar and Home fill in blank posters while you look, from the top, up to 100
    each time you open a page. Before, background work could use up the hour's requests and leave them blank.
  - Blank ones are asked for again the next time you open the page. Posters already saved on this PC aren't asked for again.
- **Playback**
  - A paused video stays paused when you change its quality, or change its sound or subtitles, or skip ahead.
  - A video that fails partway keeps saying so, with **Go back**. Before, the words left after 8 seconds and the page stayed black.
  - On Silo, your place is right after you skip ahead, and Next during the credits marks the episode watched.
  - A video that can't start says why in plain words.
  - Subtitle timing holds when Silo restarts the stream, and a delay set by syncing goes with its own subtitle track.
  - Long subtitle, sound and quality lists show more choices, and scroll with the wheel, the keyboard and a gamepad.
- **Shuffle and Continue here** give up after 20 seconds, and no longer replace something you started meanwhile.
- **Collections:** a Christmas row with 3 or more unwatched titles reaches This week and Home. Before, it needed 8.
- **Sign-in:** when a server's address leads to another site, Nixie says so and doesn't send your password there.
- **Search** on Silo says when it couldn't search, instead of "No results. Check the spelling."
- **Updates:** an update that failed to install is no longer tried again every time you close Nixie.
- **Friends:** requests that come during a film are said once it closes. Several at once get one line. A friend link waits for the film too.
  On a profile with an age limit, Friends no longer names suggested titles that profile can't see.
- **Mini player** opens on its own monitor when your monitors differ in size.
- **Check speed** keeps to 12 seconds, finding something to measure included.

Not tried yet: subtitle timing and your saved place on a real Silo server, the mini player on two real monitors, and a server that really
moves to a secure address. In a very small window (500 x 400), Cinematic's longest lists can't all be reached.

## 1.21.0 - 2026-12-21

Subtitles you can fix by ear, a mini player in any size, and suggestions that reach a friend on their own.

- **Subtitle tools in the player.** Subtitles that are early or late can be synced by ear: press as a line is said and again as it
  shows, or pick the line you just heard from a list. Two lines 10 minutes or more apart also show a file made for another frame
  rate, and Nixie then stretches its times. On Jellyfin the panel searches for other subtitles too. Open it from Audio and subtitles.
- **The mini player comes in any size.** Drag an edge or a corner and the picture keeps its shape. **T** goes through Small, Medium,
  Large and your own size; Ctrl+Plus, Ctrl+Minus and Ctrl with the mouse wheel change it in steps. It snaps to the screen's edges
  (hold Alt or Shift to stop that) and opens again where you left it. Settings > Playback > **Mini player size** picks a fixed size.
- **Friend inbox.** Suggestions and watch invites reach a friend on their own. Off until you turn it on in **Settings > Other devices**,
  which says what its server sees.
  - **Add by link:** Friends has your link to send. Opening a friend's asks "Add Sam?" and shows their key; nothing is added before the yes.
  - **Suggest to a friend** asks who gets it, with a note, and is in the menu of Jellyfin's library, search and Continue watching cards too.
  - A suggestion shows in Home's "Suggested by friends" row by itself. A watch invite is filled in, never joined.
  - The installer opens `nixie://` links with Nixie. With the portable zip, paste the link in Friends.
- **Shuffle** is in a show's and a season's menu and in a film or show library's toolbar. It plays up to 100 titles you haven't watched.
- **Calendar** is in the Account menu: the last 14 days and the next 60, a season on one line. On Silo it shows films only.
- **On your other devices** is a row on Home, and **Continue here** starts at the other device's place. Jellyfin only.
- **Your Silo profile's settings.** Audio language, subtitle language, subtitles and the next episode countdown each say where their
  value comes from. A change stays on this PC until you press **Save to Silo profile**. Languages set only on this PC now choose
  the tracks a Silo play starts with; before, Silo ignored them.
- **Check speed** in Settings > Playback measures the connection to the server and suggests a quality. Nothing changes until you
  press Use at home or Use away.
- **Watch together** says why a party ended, and an invite from a friend you removed asks first.
- **Fixed**
  - Near an episode's end, the first Esc or B in the mini player stopped a countdown you couldn't see. One press now leaves the mini
    player, and the countdown shows in the full window.
  - A window snapped to a side of the screen came back at its size from before the snap, and I in the mini player opened Playback
    stats out of sight.
  - TVmaze, AniList and MDBList say what went wrong when they refuse. MDBList takes a list's pasted address.
  - When Windows runs short of memory, Nixie tidies up less and less often instead of every 30 seconds.
  - Back from a title opened on the Calendar returns to the line you opened, and the Journal's sync line is no longer cut in a small window.

**Verified:** Core tests 10,240 passed and UI tests 2,671 passed; 2 Core tests failed (a made-up list name in a test, a port in use)
and pass after a fix and a rerun. The backend's 8,155 tests show only the 8 failures known on the build PC; the longest module passed on its own.
Off-screen against test servers, in Drive-in, Cinematic, Editorial and Classic: the new screens (mini player, friend inbox, player tools,
Shuffle and Calendar); one or more themes each: menus, the player's controls and buttons, "Still watching?", theme switch, sign-in, search, Silo
playback, opening and closing. Silo profile settings also on a real Silo test server. On a busy PC, one
Back step took 1.5 s against a 1.2 s limit, a different step each run; the place and focus came back right.

**Not checked:** two real PCs with the friend inbox or Watch together, a real router, a browser opening a friend link, Narrator by ear,
150% scaling, a few of the longer basics checks (page memory, library fit, some Silo pages).

**Known, not fixed:** on Silo, posters in Collections and other rows can stay blank for up to an hour after Nixie starts (1.21.1 fixes it). On a slow server, a
show's Shuffle or Continue here can replace something you started while it loaded. Subtitle timing is for the title playing and isn't saved, and has to be set again when Silo restarts a converted
stream. On monitors of different sizes the mini player can open on the other one. At 900 x 600 the first row on a person's page is
cut at the top. Several addresses together can fill a friend's inbox ([what is still open](docs/SECURITY-REVIEW.md)). The full
list is in `docs/ROADMAP.md`.

## 1.20.1 - 2026-12-21

A fix release: Watch together keeps both players in step, Silo posters show where they were blank, and the mini player
leaves nothing behind.

- **A direct Watch together link keeps both players in step.** It never did in 1.20.0: the title was read before any video had
  loaded, so the two sides never matched. The guest now follows the host's speed too, a host who closes the player no longer
  holds the guest, and an answered invite isn't dropped while it connects.
- **In a Jellyfin SyncPlay group, your own pause, play and seek reach the group.** With the mpv player only the group's
  commands ran; yours moved this PC alone. A held seek key sends its last place, not every step, and whoever presses Play
  now waits for the group's start time instead of running ahead.
- **A friend's or a group's command runs on the player's own thread.** It came in on a background one, which Windows refuses.
- **Silo posters are back** in Collections' title rows, Tonight's pick, and Home's Suggested and extras rows. **Play** works
  again after you leave a Jellyfin server while in a SyncPlay group.
- **Leaving the mini player leaves nothing over the video.** The Playback stats panel and an empty time box stayed on screen.
- **Friends.** Suggested titles are no longer cut at 32 characters, a dismissed suggestion can come back when it is sent
  again, a locked `social.json` is no longer overwritten, and cards made from the library index have **Suggest to a friend**.
- **Home and chapters.** The TVmaze row no longer leaves most shows out; Suggested and extras rows follow watched and
  favorite changes; the last episode's chapters no longer stay for the next one.
- **Watch together asks before joining somebody you haven't added.** Joining connects this PC to the address in the invite, so
  an invite no added friend signed waits for "Join anyway". Names can't be changed on the way; a friend still on
  1.20.0 shows as "A friend".
- **Three more security fixes.** A made-up direct invite can no longer keep this PC sending for longer than an invite lasts (10
  minutes), one stranger can no longer hold every place at your port, and the router port closes even when your friend
  joined before the router had answered. [What was checked](docs/SECURITY-REVIEW.md).

**Verified:** built and tested on GitHub's Windows runner, not on the build PC. Core tests 9,775 passed and UI tests 2,655 passed;
the backend's bridge tests pass; the package checks pass on these files (152 of 152), off-screen against a test server: sign in, relaunch, play, stop,
close, the launcher and the update switch.

**Not checked:** the basics gate (menus, rows, player controls in the themes), so the mini player and SyncPlay fixes were never
seen on a screen; the upgrade test over an installed copy; a Defender scan; dark and light in the four themes; a real Silo or
Jellyfin server; Watch together or SyncPlay between two people.

**Known, not fixed:** the first Esc in the mini player near an episode's end cancels a countdown you can't see; the player doesn't say
why a party ended; a refusal from TVmaze, AniList or MDBList isn't shown; library, search and Continue watching cards on Jellyfin have
no **Suggest to a friend**. The full list is in `docs/ROADMAP.md`. Nixie for TV has no matching release yet.

## 1.20.0 - 2026-12-20

One release for four streams: a memory limit, a mini player with chapters, Watch together with friends, and a direct link
that needs no router setting. The 1.17.0, 1.18.0 and 1.19.0 sections below are history: they were never published on
their own.

- **Memory limit and Video buffer.** Two new cards in Settings. Pick how much memory Nixie may use and it gives back what
  it no longer needs once it goes over (**No limit** trims nothing). **Standard** keeps up to 150 MB of video ahead of you,
  **Small** 75 MB; the choice applies to the next video. Live TV and streams of unknown bitrate keep a safe minimum.
- **Mini player.** Press **P**, or choose **Mini player** beside Full screen, and the video becomes a small window that
  stays on top of your other apps. Esc, B, P, F or **Back to full** restore the big window as it was.
- **Chapters.** Drive-in's seek bar shows chapter bulbs that light as you pass them; Editorial lists the chapters while
  the video is paused (click or Enter to jump); Silo's chapters show the same way. A paused seek moves the bar at once.
- **Friends and Watch together (beta).** A Friends page (friend code, suggestions: **Suggest to a friend**, **Suggested by
  friends** on Home). **W** starts or joins a Watch together party: pause, play and seek stay in step. On Jellyfin it can
  use SyncPlay, also with mpv. The invite is signed, works once and runs out after 30 minutes; it is not encrypted (see
  `docs\WATCH-TOGETHER.md`). TVmaze, AniList and MDBList rows are optional and off. The Journal reads "S2 E4", has Undo,
  and its buttons are bigger.
- **Direct link (advanced, off by default).** In Settings > Other devices, a friend pastes your invite and sends back one
  answer code, and the two PCs connect directly through both routers: no install, account, port forwarding or VPN. Two
  public STUN servers (Google and Cloudflare, editable) see this PC's address; **Test my connection** says in plain words
  whether a friend should be able to connect. The link is encrypted. A direct invite lasts 10 minutes; the invite screen says your
  friend needs Nixie 1.20, and an older Nixie turns the invite down.

**Checked before release:** Core tests 9,493 passed (30 skipped: the opt-in live ones); UI tests 2,654 passed; the
installer and zip package checks pass (152 of 152); the basics gate (sign-in, servers, menus, rows, player controls,
playback, settings) passes in Classic, and the direct link's gate check passes in Classic. **Not checked:** the direct
link's gate check in the other themes; a real punch between two real routers (fakes and loopback only; some home
networks and mobile networks will not connect); real 4K, Dolby Vision or a real network for the memory limit; a real
display at 150% scaling; a real server with a library at scale; Watch together over a running mpv window in a real
session; the router port against a real router; Jellyfin SyncPlay with two different users.

## 1.19.0 - 2026-12-20

Friends and Watch together (beta).

- **Friends.** A new **Friends** page (from the account menu) holds your friend code, your name and a box that takes a
  friend's code or a suggestion. A film's or show's menu has **Suggest to a friend**: it copies a signed pack that names
  the title by its public ids, so it works on any server. Suggestions you get show on Home as **Suggested by friends**
  (only titles this library holds), and each has Find in library and Dismiss, with Undo. Nothing is sent by Nixie: you
  paste the code or pack to your friend yourself.
- **Watch together (beta).** Press **W**, or use the player's More menu, a title's menu or the Friends page. Start one
  and send an invite, or paste an invite and join. Everyone's video stays in step: pause, play, seek and a small speed
  nudge. On Jellyfin it can use the server's SyncPlay groups, now also with the mpv player. Leave, switching server or
  user, standby and closing Nixie end it; Esc and Close leave a running party alone. The invite is signed, works once,
  runs out after 30 minutes, and the port it opens closes as soon as your friend is in. It is not encrypted; see
  `docs\WATCH-TOGETHER.md` for what it protects and what it does not. Opening a port on your router is off by default.
- **Optional extras, off by default:** TVmaze, AniList and MDBList each add a row to Home. Each says in Settings that
  it contacts that site from this PC.
- **Journal.** Rows read "S2 E4" like the rest of the app, show only the time, and have **Undo** after a delete. Each
  row's options button names its row and is at least 40 by 40, and the Series page's rating is easier to hit.

**Checked before release:** Core tests 9,191 passed; UI tests 2,464 passed (both before 1.17 and 1.18 joined them);
backend: only the 8 known environmental failures; bridge smoke 75 checks, 0 failed; the 25 Friends and Watch together
harness checks pass in all four themes, and Watch together and the Friends page were looked at on screen in Classic,
Cinematic, Drive-in and Editorial. **Not checked:** a second person's computer (one friend on the same PC only); the
router port against a real router; Jellyfin SyncPlay with two different users (with two sessions of one user, only the
first to be ready got Pause and Unpause: unexplained); Silo's direct link on a real Silo server; the extras on their live
sites (fakes only); the Watch together window drawn over a running mpv player in a real session; Watch together when
the player controls are set to mpv's own (commands are not applied there); real copy and paste on the clipboard;
150% display scaling; Narrator on the new pages.

## 1.18.0 - 2026-12-20

A mini player, and chapters you can see and jump to.

- **Mini player.** Press **P**, or choose **Mini player** beside Full screen, and the video becomes a small window in the
  bottom-right corner that stays on top of your other apps. Drag it by its top edge; it keeps its 16:9 shape when you
  resize it. Its bar has play and pause, a seek bar, **Back to full** and **Close and go back**. Esc, the gamepad's B, P,
  F or **Back to full** bring the big window back exactly as it was. Shift+P is still Previous.
- **Chapter marks on the seek bar in Drive-in.** Each chapter is a small bulb on the neon tube and lights once you pass it.
- **A chapter list in Editorial.** While the video is paused, a column lists the chapters: the current one is lit; click
  one or press Enter to jump there. Space plays and hides the column. With 24 chapters, Tab reaches the last one.
- **Chapters from Silo** show the same way.
- **Fixed:** a paused seek now moves the bar at once.

**Checked before release:** Core tests 9,126 passed, UI tests 2,478 passed (both before the 1.17 limiter joined them);
off-screen harness: the mini player, 35 checks in each of the four themes (keyboard first, mouse first, Esc and F and P in
the mini window, Close), the chapter column (Editorial) and the chapter bulbs (Drive-in), and Silo chapters on a fake
Silo server, all pass. **Not checked:** 150% display scaling (unit tests at 1.5 and 2 only); high-contrast chapter bulbs
on screen; waking from standby; a real display change while the mini player is open; Silo chapters on a real Silo server
(the test movie there has none); the mini bar is the same in all four themes, not styled per theme; double-click does not
leave the mini player.

## 1.17.0 - 2026-12-20

A memory limit you can set, and a smaller video buffer.

- **Memory limit.** Settings has a new **Memory limit** card. Pick how much memory Nixie may use and it gives back what
  it no longer needs once it goes over. **No limit** never trims anything.
- **Video buffer.** A new **Video buffer** card in Settings: **Standard** keeps up to 150 MB of video ahead of you (about
  20 seconds of a 4K video) and about 10 seconds behind, so a short jump back needs no new download; **Small** keeps up
  to 75 MB ahead and may pause more often on a slow link. The choice applies to the next video you play.
- **Live TV and streams without a known bitrate keep a safe minimum buffer**, whatever the limit.
- **Fixed:** a test could crash the test program on teardown (a stand-in waited on something already released).

**Checked before release:** Core tests 9,046 passed (29 skipped, the opt-in live ones); UI tests 2,621 passed (10
skipped); backend suite: only the 8 known environmental failures; the Memory limit and Video buffer harness rows pass in
all four themes. **Not checked:** real 4K, Dolby Vision or a real network (one synthetic 4K file was measured); memory
of the mpv player itself (the limiter counts Nixie's own process); a PC that decodes in software and cannot reach a
512 MB limit; 150% display scaling (the harness runs at 100%).

## 1.16.0 - 2026-12-20

Silo, your way: a Collections page that starts with a pick for tonight, and Home that keeps your own picks whole.

- **The Collections page opens on Tonight's pick.** Play it, open its Details, or ask for Another, with rows of titles you
  haven't watched below, new each day, above your collections. Back from the pick's Details returns to the pick, and the
  page stays where you scrolled it while the rows arrive.
- **Silo, your way.** On Silo the pick and its rows follow what you've actually watched and how lately, a "You keep going
  back to" row shows only when you really rewatch a show, and your Silo profile's own Favorites row keeps all its cards on
  Home. Newer titles rank a little higher, and old ones fill at most about 30% of a row.
- **Home rows redraw from their whole lists.** Leaving Silo no longer leaves the Made by Nixie rows trimmed to what was
  on screen.
- **Remove server is instant.** The server leaves the list at once and its kept sorts and filters are forgotten with it.
- **Smaller fixes.** Report a problem opens within a second and a half, and Save a log for this report no longer
  freezes the window; a right or middle click counts as input for "Still watching?"; the frame previews' second
  connection is named in Settings.

Already shipped in 1.15.1 and not repeated here: the one-card-per-show Home fixes, the lower idle memory and the
next-episode follow-on.

**Checked before release:** Core tests 9,029 passed; UI tests 2,620 passed; the release gate 14 of 14 jobs. Not checked:
a real display at 150% scaling, and a real Jellyfin server with a library at scale.

## 1.15.1

A fix release: Home reads cleaner, Nixie idles on far less memory, and the next episode follows on.

- **Watch tonight shows each show once.** Silo sends several episodes of a show; Home now draws one card per show and
  leaves out the shows the top banner, Up next and Continue watching already hold.
- **Made by Nixie rows lead with posters.** Titles with a picture come first, so a row is no longer mostly blank tiles.
- **Cards past the first 12 of a row get their pictures on Silo.** The rest are read behind the row, so no tile stays blank.
- **Nixie idles on much less memory.** With a 25,000-title library, Nixie now idles at about 233 MB instead of 451 MB.
  It gives back memory the app no longer needs, ends the idle player 90 seconds after a play, and starts the Python
  backend when you first open an item page. The next Play after the pause still starts in about half a second.
- **The next episode follows on when one ends.** The rest of a queue turns keep-open on, so an episode's end moves on
  to the next one.

**Verified:** Core tests 8,983 passed (29 skipped, the opt-in live ones); UI tests 2,624 passed; backend bridge modules
633 passed; the e2e close and crash harness all PASS. The basics gate runs on the release package.

## 1.15.0

See where you're seeking, a "Still watching?" question, and easier problem reports.

- **Previews on the seek bar.** Point at or drag the bar to see the time, with a picture when your server has one. On
  Jellyfin you can also turn on **Make previews when the server has none** (off by default; it reads the video a second
  time, and only for files that play directly).
- **Still watching?** After 3 episodes or 2.5 hours with no input, Nixie asks before playing the next one. Turn it off
  with **Ask if I'm still watching** in Settings.
- **Report a problem.** The button fills in your Nixie, Windows and server versions, and **Save a log for this report**
  makes a copy of the log with addresses, names and tokens removed. Nothing is sent for you.

## 1.14.5

Big libraries load smoothly in every theme, huge ones keep their pace to the end, and Nixie takes remote control only
from your own account.

- **A big library loads smoothly in Classic, Drive-in and Cinematic too.** 1.14.4 made Editorial smooth; in the other three
  themes a Silo library of thousands of shows still stopped for up to a quarter of a second a few times while it loaded,
  because each time Nixie put the newest titles in their places it drew every poster on screen again. Now the posters you
  see stay as they are, and only the ones that move are moved.
- **Huge libraries keep their pace to the end.** In a library of 100,000 titles or more, each new batch of 1,000 titles
  took longer than the one before, because the A to Z bar looked over every title again each time. Past 150,000 titles a
  batch held the window about five times as long as at the start. Now each batch only looks at its own titles, so the
  last batches come in as quickly as the first.
- **No pause when the last titles arrive.** When the last batch of a big library came in, the window stopped for up to
  a second and a half while the Filter menu's lists were made again from every title. The lists are now counted as the
  titles come in, so finishing takes under a fifth of a second, even at 190,000 titles.- **Remote control only from your own account.** On Jellyfin servers, Nixie now takes play, pause, seek, volume and track
  commands only from devices signed in as you (your phone or the Jellyfin web app keep working), and "Play on another
  device" lists only your own devices. Jellyfin 10.11 and older let any account send commands to any session; on those
  servers, pop-up messages sent to Nixie from another device are no longer shown. Silo is unchanged.
- **B and Esc on the player's loading screen.** While a film or episode was starting, a gamepad's B did nothing, and once a
  start had failed, the player had stopped unexpectedly or an error had stopped playback, neither Esc nor B went back. Both
  now do what the screen's button says: Cancel while it starts, Go back on the others.
- **Home keeps a row that couldn't load.** When one "New in" row couldn't be loaded, it shows a line and Try again. Going to
  another page and back to Home within five minutes dropped that row, Try again with it, until the next refresh. Now the
  row keeps its place, line and Try again, and Home asks for that row again (only that row, waiting a little longer each
  time it fails).
- **Down from the top of Home reaches Try again.** When the first row under Home's big picture couldn't load, Down (or the
  D-pad) skipped its Try again and went to the row below it.
- **Two windows keep each other's settings.** With two Nixie windows open, moving one saved its whole copy of the settings,
  which could undo a setting just changed in the other window. Moving a window or changing a setting now saves only that
  change. (Server lists and sign-ins are still saved whole by each window.)
- **Settings lets go of memory.** Opening Settings twice in quick succession could keep a copy of the page in memory for the
  rest of the session.

## 1.14.4

A big Silo library no longer stutters while it loads in Editorial.

- **No more pause after each batch of titles.** On a Silo server with thousands of shows, Editorial still stopped for
  about half a second each time another 1,000 titles came in. Titles that begin with punctuation, like 'Til Death or
  "Weird Al" Yankovic, were placed at the very top of the grid, so every batch redrew the rows you were looking at. They
  now sit under their first letter, where Silo itself puts them, and each batch only adds rows at the end. Memory also
  climbs about half as fast while the library loads.
- **Posters load their picture once.** Each poster in Editorial loaded its picture twice when it first appeared. Now it
  loads it once, at the size it's shown.

## 1.14.3

A big library stays smooth while it loads, and Drive-in's whole scene takes your accent color.

- **A big library stays smooth while it loads.** In Editorial, each new batch of titles froze the window for up to a
  second and memory climbed to 3 GB on a library of 10,000 shows, and clicks on Sort or Filter seemed to do nothing
  until it finished. Now each batch only adds its own rows: the window keeps answering while the rest of the library
  comes in, and memory climbs more slowly. When the last titles arrive, the rows you're looking at stay as they are
  rather than being drawn again.
- **Drive-in's sky and hills take your accent color too.** With any accent but "Theme's own", the dusk sky, the sun and
  stars, the hills, the lot and its cars, the screen's frame and the glow along the horizon are drawn in your color, on
  Home and on the sign-in page. Each keeps its own lightness, so the sun is still the brightest thing in the sky and text
  is as easy to read as before. Pick "Theme's own" to get the pink dusk back.

## 1.14.2

A fix for 1.14.1: parts of each theme stayed pink whatever accent you picked. Now they take your color.

- **Editorial:** the line under the top bar (also while a trailer plays and on sign-in), "TONIGHT" and the other small
  headings, the 01/02/03 numbers, the big numbers on episode pictures, "min left" and the arc.
- **Drive-in:** the NOW SHOWING sign and its glow, the marquee bulbs, the small headings, the boards' edges and lines, and
  the glow around the screen.
- **Cinematic:** the line where the picture meets the rows on Home, the small headings and the numbers.
- **Classic:** the hills along the bottom of pages with no picture behind them.
- **Text is as easy to read as before.** Each color keeps its own lightness. Pick "Theme's own" to get each theme's pink
  back exactly. The theme previews in Settings still show each theme's own colors, and Drive-in's sky and hills keep their
  palette's colors.

## 1.14.1

Fixes for 1.14.0: a library stuck "Loading…", Back while the server is away, Undo with notices off, See all, genre
pages and memory.

- **A big library no longer stays "Loading…" after you come back to it.** If you opened a film or show from a big
  library at the moment its last titles arrived, going back could leave the library saying "Loading… 24,000 of 24,000"
  until you opened it anew, with the Filter menu listing only the first hundred titles' genres, years and ratings. Now
  it finishes when you come back: the count and every list are whole. And a big library left just as it finished
  loading comes back at once, where it used to load all over again.
- **Going back to a page says when the server can't be reached.** Back to Home while the server wasn't answering showed
  no "Can't reach" notice, and Back once it answered again could leave an empty warning bar with only Try again. Now a
  page you go back to shows the same notice a fresh visit would, and takes it away once everything has loaded. This
  goes for Home, film, show, season, episode, collection, person and search pages.
- **Ctrl+Z still works with Home's notices turned off.** After "Don't show these again", taking a title out of Continue
  watching (or hiding a show on Silo) could not be undone: Ctrl+Z and the gamepad's X did nothing, and the place you
  had reached was gone. Now nothing is shown, but for the same 10 seconds Ctrl+Z or X puts the title back where it
  was, with your place.
- **New films' and New shows' See all lists them all.** With two or more film libraries, See all showed at most 16 new
  films from each; with one, it opened the library in whatever order you had left it. Now See all opens with the
  row's titles at once and then lists every new film (or show) of your libraries, newest first, up to 1,000.
- **Genre pages show how far in you are.** A film you had stopped part-way through showed no progress bar and no
  "45% watched" on a genre page from For you, though the library showed both. Now its card shows them too.
- **Nixie's memory no longer grows each time you go back to Home or Settings.**

## 1.14.0

Nixie's own color and a palette for each theme, a Home that leads with you, For you in Movies and Shows, and words
that say what things do: the tube's warm glow as the accent, four looks for each theme, New films and New shows, genre
pages, notices you can quiet, and the saved Home when the server can't be reached. Jellyfin and Silo alike, unless an
item says otherwise.

**Appearance**

- **Nixie's color is now the glow of its tube.** Play, the seek bar, toggles and the rest of the accent are the warm
  orange of the nixie tube in Nixie's logo, in every theme, a deeper shade of it on a light background. To bring back
  the old pink, pick Theme's own (or Pink) under Settings > Appearance > Accent color.
- **Nixie comes first in the accent colors.** The choices are now Nixie (the default), the theme's own color, red,
  amber, green, teal, blue, violet and pink. Nixie takes orange's place: if you picked orange, you now have Nixie. Any
  other color you picked stays.
- **The logo is on warm charcoal.** The tube now sits on a warm charcoal plate instead of navy, on the taskbar, the
  Start menu and the installer. The installer is plainer too: a charcoal panel with the tube's glow on a white page,
  and its welcome is shorter, so the address of the source isn't cut off.
- **The tube follows your color.** Pick another accent color and the tube glows in it in Nixie's window icon (in
  Alt+Tab, and on the taskbar button when Nixie isn't pinned), in About and in the lit NIXIE, at once and after a
  restart. With Theme's own, the window icon and the rest glow in the theme's own color. The Start menu, a pinned
  taskbar button and the installer keep the tube's own orange.
- **Cinematic's progress bars take your color.** The bars on Cinematic's cards stayed pink whatever accent color you
  picked; now they match the rest.
- **Each theme has palettes.** Settings > Appearance > Palette gives each theme four looks for its backgrounds,
  panels, glass and borders: Classic has Plum (as before), Charcoal, OLED black and Slate; Drive-in has Sunset (as
  before), Dusk, Diner and Midnight; Cinematic has Velvet (as before), Noir, Sepia and Steel; Editorial has Rose (as
  before), Paper, Ink and Graphite. A palette changes the whole app at once, with a light version of its own for the
  light theme, and every text keeps the contrast it had. Each theme keeps its own palette, and your accent color works
  with every one. Posters, pictures and the player stay as they are. Find a setting finds it as "palette".
- **Settings takes the new theme at once.** Picking a theme in Settings left Settings itself in the old theme's
  background and title until you went to another page (so a palette picked right after changed nothing there). Now
  it changes in place, and the page stays where you scrolled it.

**Home**

- **Home puts what's for you first.** One "New films" row and one "New shows" row hold the newest of all your film and
  show libraries, newest first, in place of a "New in" row for each library (See all lists every one; Settings >
  Appearance has "A New in row for each library" if you prefer those). The Made by Nixie row made from what you
  watched comes right after Continue watching and Up next, and its first title you haven't seen gets a slide in the
  big picture at the top, saying why: "Made by Nixie · More like Heat". A category of what you watch can be one of
  Home's Nixie rows too. Home also opens faster on later visits: its Nixie rows are made once and kept until your
  library or the day changes, instead of being made again, and swapped, every time.
- **A first Home says where things are:** the top bar's Home, libraries, Collections, Libraries and search, and the
  account menu's Settings and Journal. Once, with an X.
- **Empty rows say why.** When there is nothing to continue and nothing up next, Home says so in one line where those
  rows would be, and what brings them: a film or an episode you stop part-way through, and the next episode of a show
  you're watching. In every theme.
- **"Can't reach the server" over what was saved.** When Home gets no answer at all (no connection, or a Wi-Fi sign-in
  page in the way), it shows the copy saved on this PC under a banner that says so, with Try again. It said "Some of
  Home couldn't be loaded".
- **A sign-in that fails at start says why,** when Nixie knows: the server didn't answer within 10 seconds, it couldn't
  be reached, it had a problem of its own, or it doesn't let your account in just now.

**Browsing**

- **For you, beside All in Movies and Shows.** Pick For you on a library's row of choices and the grid makes way for
  rows made from that library: its genres as tiles, what's new in it, Because you watched, a few of Nixie's categories
  and its franchises. A genre tile opens that genre's titles, unwatched and newest first, all at once from what Nixie
  has read of the library (none marked Not interested), even in a library of 190,000 titles. Each library remembers
  which view you left it on, Back and R keep it, and clicking For you again brings back All with your filters as they
  were. A franchise the server already has as a collection isn't shown twice; a filter picked on a genre's page stays
  that page's, and Save as collection there keeps the genre with it. If Nixie can't read the library for these rows,
  they say why, with Try again. The keyboard's Down and a gamepad's D-pad go from the row of choices into the rows.
- **Trending rows are offered where they'd show.** Under Made by Nixie, the Collections page offers Trakt's and TMDb's
  trending lists with one button each, after saying what is sent. When this copy of Nixie has no TMDb key, the token
  field opens right there. The X closes the offer for good; Settings keeps both switches.
- **Made by Nixie says what it is made from.** A line under its heading names the server's libraries and the outside
  lists that took part, and that picks move on with the week and what you watch, while one pinned with Favorite stays
  in Saved. Saved says what it keeps. The Collection page's Favorite button is spelled the US way.
- **A short award collection says why it is short:** "the server has 4 of the 10 titles Wikidata lists".
- **Menu entries say what they do.** Hover over Remove from Continue watching, Reset watch progress, Not interested or
  Show in suggestions again (or listen with Narrator) to hear the result, such as "Forgets where you stopped, so it
  leaves the row. Undo puts it back."
- **Save as playlist says the playlist is yours alone** (on Jellyfin, only you can see it).
- **Star ratings say where they are kept.** Hover over the stars (or listen with Narrator): on Silo, films and shows
  are kept on Silo and seasons and episodes on this PC; on Jellyfin, on this PC and in the Journal, and sent to the
  server only with "Send my star ratings to Jellyfin" on.
- **The Journal is called the Journal everywhere.** Its page, its menu entry, its export and its messages said
  "Diary". Narrator now reads each month and each entry by its words (the show, episode, date and rating); it read
  a program name before.

**Playing**

- **The Skip pills say how long they skip,** as in "Skip intro (0:45)". Narrator still says "Skip intro" and then the
  length in words.
- **Online intro times are offered on an episode that has none.** Five minutes into an episode with no intro times
  from the server or its file, the player asks once whether to look them up online, and says what would be sent and
  to which service (TheIntroDB; for anime, AniSkip and arm.haglund.dev). Look up turns it on from the next episode;
  Not now leaves it off.

**Settings**

- **Franchise names and awards are on from the start.** TMDb's public franchise list and Wikidata's award lists are
  the same files for everyone and need no key, so Nixie now reads them without a trip to Settings. Home says so once,
  with Turn off, and says what a request holds: nothing about you, the server or what you watch, and, as with any web
  request, TMDb and Wikidata see this PC's internet address. If you had never used them, they turn on once after the
  update; if you had turned one off after using it, it stays off, even once its saved lists have aged out.
- **"Don't show these again" on notices.** The notice after a title leaves Continue watching or Up next, and the one
  after a change to a title (marked watched, progress reset, a watchlist), each have it beside Undo and the X. The thing
  is still done; only the notice goes. A notice that something couldn't be done always shows. Settings > Appearance >
  Notices says which are off, and "Show them again" brings them back.
- **Every switch in Settings > Collections says what it does,** the kinds of collection and the library filters among
  them, and so does the Journal's switch for finished episodes.

**Updates**

- **Updates start sooner:** no System Restore point first.
- **Updates: Remind me tomorrow, Skip this version, Install when I close.** The update notice can wait a day, skip
  the version, or, once the update is downloaded, install it quietly when you close Nixie, without a trip to Settings.

**On Silo**

- **On Silo, your profile's layout there still decides Home.** Where Silo's own Recently added row is on Home, it
  stands for New films and New shows (they show when it isn't there), the new rows come in its order, the row from
  what you watched comes first only where your profile puts Because you watched above the rows under it, and Silo's
  own rows take places of Home's Nixie rows.

**Fixes**

- **Not interested stays gone in See all.** A title you mark Not interested on a Silo row's See all, or on More like
  this's See all, no longer comes back when you go Back to the grid. More like this's See all on Silo also leaves out
  what you marked Not interested on Silo itself, and fills its place with other titles.
- **Silo episodes start sooner.** An episode on Silo no longer waits up to 3 seconds for Silo to say which audio you
  keep for the show before it starts. Nixie asks as soon as you press Play, waits only for what's left of those
  3 seconds, and doesn't ask at all when the episode has one audio track.
- **Next comes back when the episode list loads late.** If the show's episode list can't be read when an episode
  starts, Nixie tries again a moment later while it plays, and Next and Up next work once it comes. If it still can't,
  Next says "Couldn't load the next episode" instead of being greyed out with no reason.
- **Next pressed right after an episode starts plays the next episode, even on a long show.** While Nixie is still
  reading the show's episodes, pressing Next or Previous says "Loading the next episode…" and moves on as soon as
  they're in, however long that takes. Before, on a show with many seasons, the press could wait 20 seconds and then
  do nothing, and an audio or subtitle change made meanwhile waited behind it. On Silo, a show's seasons are now read
  a few at a time, so the list comes sooner.
- **A kept filter the library no longer has can be taken off.** When a genre, tag, year or rating you left on in a
  library isn't in it anymore, the Filter menu still lists it, ticked, with a count of 0, so you can untick it alone
  instead of clearing all your filters.
- **An audio pick on Silo is kept even when the file names its language oddly.** When an episode's audio track was
  tagged with a word ("English") or a list ("eng,jpn") instead of a language code, Silo refused the pick and the next
  episode, or your other devices, didn't get it. Nixie now sends the language's code, or no language with the track's
  own name and order, which Silo accepts.
- **An empty Silo collection says it's empty, even when Silo stumbles.** A collection opened from a saved link is asked
  of Silo twice when the first answer is empty. If that second answer failed, the page said "Couldn't load" instead of
  showing the collection as empty. Now the empty answer stands.

## 1.13.1

A hotfix: collections on a Silo server open with their titles again.

- **A Silo collection whose titles are in other libraries opens with them.** Silo lists a collection under one library,
  but its titles can come from others: a streaming service's list of films and shows, for example. Nixie asked Silo
  only for the titles in the library the collection was listed under, so many collections opened empty. Now every
  collection shows all its titles. An empty collection now says "titles" unless it holds only films or only shows.

## 1.13.0

Colors, fewer clicks and faster starts: an accent color for each theme, switches for what the player does by itself,
episodes that start at once, See all past the row, shortcuts all over, and more of Silo's own features on Silo. Jellyfin
and Silo alike, unless an item says otherwise.

**Appearance**

- **Pick the color of your theme's accent.** Settings > Appearance has a new Accent color setting, under the theme:
  the theme's own color, or red, orange, amber, green, teal, blue, violet or pink. It colors Play and the player's
  controls, the seek bar, progress bars, the picked tab, toggles, the buttons that stand out, links, the line under
  the search box while you type and the glow around what has the keyboard. Backgrounds, glass, pictures and text keep
  their colors. The change shows at once, with nothing to restart or reload.
- **Each theme keeps its own color.** Drive-in can be teal while Editorial stays pink: switch themes and each one
  comes back in the color you gave it. "Theme's own" puts a theme back as it was.
- **Every color stays easy to read.** Text and icons on the color are black or white, whichever reads better, and
  text in the color is made a little lighter or darker where it needs to be, so amber still reads on a light
  background. Text you select is highlighted in a deeper shade of the color, so the white text on it stays clear. With
  a Windows contrast theme on, Nixie uses Windows' colors, as before.

**Playing**

- **The player's habits can be turned off.** Settings > Playback > In the player has a switch for each thing the player
  does by itself: a double click for full screen, a click on the video to pause or play, the mouse wheel for the volume,
  the controls hiding while a video plays (after 2, 3, 5 or 10 seconds) and the mouse pointer hiding with them. All are
  on, as before, until you turn one off. With double click off, a double click counts as one click; with the controls'
  hiding off, they stay on screen. F, Space, K, the arrows and the buttons work either way.
- **An episode starts without waiting for the whole series.** Play on an episode used to wait until Nixie had read
  every episode of the show, over a second on a long series. Now the episode starts at once and the rest of the show
  arrives behind it; Next, Previous, Up next and playing the next episode by itself work as before, and a Next pressed
  in the first moment waits for the rest and then plays the next episode. Jellyfin and Silo alike.
- **Esc or a gamepad's B stops the next episode's countdown.** The episode you're watching keeps playing; the button
  beside it still plays the next one now (as Shift+N does). The countdown and its switch in Settings now share one name:
  "Next episode countdown".

**Browsing**

- **Cinematic follows the arrow keys and keeps its place.** The arrow keys move between the buttons on Home's big
  picture, a title's page and a library's preview, as a gamepad does, and Down from the top bar goes into the page in
  every theme. Moving down Home's rows shows the next row's pictures before you reach it; moving fast through a
  library changes the preview's words at once and fades its picture in when you stop; the library no longer jumps as
  it loads; and making the window narrower or wider keeps the keyboard on the same card.
- **See all shows more than the row.** Continue watching's See all now lists everything you have in progress, not just
  the 12 on Home, and Up next's goes past its 24 (Drive-in's sign says "All of Up next (24+)" then). More like this on
  a film or show goes past its 12 too, with up to 100 titles that share its genres, people and themes, picked from the
  copy of the library on this PC. The row's own cards come first, at once, and the rest follows below them, so nothing
  moves while you look. Back from a title returns to the same card, however far down. On Silo, Continue watching and
  Up next already held everything.
- **Mark a whole season watched or unwatched from its season button**: right-click it or press the menu key, in every
  theme. A library's List view rows have the same menu as its posters.
- **Each season button says how much of it you've watched** ("2 of 8 watched"): under the button in Classic, and in its
  tooltip and Narrator's name in every theme. It changes as soon as you mark a season or an episode, and its menu offers
  what the count says.
- **A library opens with the filters you left on**, after Nixie restarts too, beside its sort and view. Clear filters or
  a filter's X takes them off for next time as well. A filter that a Made by Nixie collection turned on isn't kept.
- **Recent searches.** Click into the empty search box, or press Down in it, for your last eight searches, with "Clear
  recent searches" under them. They're kept on this PC, for each server and sign-in.
- **Gamepad hints.** While you use a gamepad, a small footer says what A, B, Y and Menu do on the page (and X, while a
  notice offers Undo). It goes away when you move the mouse or press a key, and never shows over the player.
- **A gamepad reaches a library's Sort, Filter and View in a few presses**: Up from the row of sections goes to Sort in
  Classic, Drive-in and Editorial. In Editorial, Right from its last section goes on to the genres, which a gamepad
  couldn't reach before.

**Settings**

- **Find a setting.** A box at the top of Settings shows only the settings that have the words you type.

**On Silo**

- **Silo's Watch tonight, Popular and Recently added are rows on Home,** marked "From Silo", with See all. Where your
  profile has a favorites row on Silo, Home shows "Your favorites" too.
- **Home follows your profile's layout on Silo.** Rows you hid in Silo's own app stay hidden in Nixie (the watchlist,
  and "New in" a library of that kind), and Silo's rows come in the order you set there. Show them again in Silo and
  they come back.
- **Not interested is offered as soon as a title's card is shown,** from Silo's own mark, and a title you mark leaves
  Silo's rows at once. It also leaves Made by Nixie and Because you watched, as before.
- **Watch history.** The account menu has Watch history: what you watched on Silo, on any device, newest first. Each
  card's menu can remove it from your history; Nixie asks first, since Silo can't undo it.
- **A show's audio follows your profile on Silo.** The audio you pick for a show is kept on Silo too, per show, so it
  starts in that language on your other devices, and theirs reaches you here. The newer choice wins; this PC's copy
  still works when Silo can't be reached.
- **A title Silo won't open for this profile says why.** On a profile with age or rating limits, a title it can't see
  says it may be above the profile's limits, instead of only that it couldn't load.

## 1.12.5

A fix release: the player in a window, matching player buttons, choices kept across restarts, rows that keep their cards
whole, and plain words when something fails. Jellyfin and Silo alike, unless an item says otherwise.

**Playing**

- **Subtitles on or off, and a show's audio and subtitle tracks, are kept between restarts.** Turn subtitles off once
  and the next film starts with them off; turn them on in a language and the next title that has it starts with it. A
  show remembers the tracks you picked for it. Forced subtitles, the ones that translate a film's foreign-language
  lines, still show with subtitles off. Kept per server and user, on this PC.
- **A stream that goes silent reopens by itself.** When a video stops because nothing has come in for 10 seconds,
  Nixie opens it again at the same spot with the same tracks, and the page says "The stream stopped. Reconnecting…"
  until it moves. After three tries in a row it stops and says to check this PC's connection, then play it again.
- **A title that can't play always says why.** On a busy PC the player page could turn black with no words, and so
  could the next episode when it failed to start. The loading screen now stays until the video plays or the reason
  shows, with Go back. Holding Enter from a film's Play no longer presses the loading screen's Cancel.
- **One click on Pause works while Nixie is in the background.** The bars now come up whenever the pointer is over
  Nixie's window, so the first click lands on the button you see instead of pausing the video under it. The same goes
  for the seek bar, Next, the volume and full screen.
- **A double tap on Play/Pause with a finger or a pen pauses or plays once,** as a double click does since 1.12.4.
  Two quick taps a few pixels apart used to count as two.
- **The Skip pills have an X.** The intro, recap and credits pills get a small X that hides the pill for the rest of
  that part without skipping anything. Tab and Enter reach it, and so do Esc and the gamepad's B; S still skips.
- **The player's round buttons match.** Back 10 and Forward 10 are drawn like Previous now, with the same thin line
  and size, and every other button on the bar has the same weight, in all four themes.
- **The player bar fits a narrow window.** As the window narrows, buttons move into a More (…) menu in a fixed order,
  and the times go above the seek bar when it gets short. Play/Pause, the seek bar, the volume, Skip, full screen and
  Back always stay.
- **A gamepad works the player's bars.** Any direction on the D-pad shows them with Play/Pause chosen; the D-pad moves
  along them and A presses. LB and RB go back or forward 10 seconds, LT and RT set the volume. B steps back one thing
  at a time (the Skip pill, an open panel, full screen, the bars) and then leaves the player. With a menu or a sheet
  open over the player, B closes it first.
- **Your place is saved when Windows shuts down or an installer closes Nixie mid-play.** The stop and its spot reach
  the server before Nixie closes, so Resume starts there next time. Windows used to end the player first.
- **Restart to update during a film keeps your place.** The server hears where the film stopped, so Resume starts
  there after the update. The restart used to close Nixie without telling the server.

**Browsing**

- **Continue watching plays on a press.** A click, Enter, Space or the gamepad's A on a Continue watching card plays it
  from where you stopped; Details in its menu opens the page. Up next still opens the page.
- **The gamepad's B is Back everywhere, and Y opens search.** B first closes whatever is open: a menu, a dialog, the
  search list. A notice's Undo moved from Y to X.
- **A quick second press no longer lands on the next page.** Pressing Enter, Space or A twice used to press whatever
  the new page had chosen as it arrived, such as its Play.
- **Rows move by whole cards.** The D-pad and the arrows over a row no longer leave a card cut at the row's left edge,
  on the way along or back.
- **Up from Home's rows reaches the top in every theme.** Holding Up ends on the big picture at the top, shown whole,
  and Down goes back to the nearest card. Editorial's shows its buttons.
- **A show you bring back with Undo takes its place in Up next.** In Cinematic on a very wide window, the gamepad's Undo
  left an empty space where its card should be.
- **A Home row that fails on its own says so, with Try again.** It used to disappear. The keyboard and the gamepad reach
  Try again, and the row fills in once the server answers.
- **A library opens in the sort you chose, and Collections keep their order.** A library's sort and direction, and the
  order of each See all on the Collections page, are kept across restarts, per user, on this PC. A big library sorted
  by date added no longer shuffles while it loads.
- **Picking a sort on a very big library no longer freezes the window.** The new order is made in the background.
- **Continue watching on a Silo server no longer stops at 20.** When Silo's own setting ends the row at 20 titles,
  Nixie reads on and shows the rest, as Nixie for TV does.
- **Cinematic's library fits a 1280 x 720 window.** Its sections no longer sit over Play and More info, and Up from the
  A to Z goes back to the section shown.
- **The window opens where you left it.** Its size, place, maximized state and monitor are kept. When that monitor is
  gone or the spot is off screen, it opens on the main monitor. Back from full screen, the window returns to the exact
  spot. After a move to a monitor at another scale, the title bar's search, account and tabs take clicks again. The
  window can be shorter (400), so a quarter of the screen fits at 125 %.
- **Pages fit a narrow window.** Audio and subtitle choices on film and episode pages, Home's picture switcher, the
  library's toolbar and Editorial's title buttons make room down to 500 wide.

**Words**

- **A Watched or Favorite the server didn't take says it refused it or is busy just now.** It asked you to check this
  PC's connection even when the server had answered.
- **PIN words say what happens next.** A wrong PIN says when the profile locks; a Silo too busy to check no longer says
  it is locked; a PIN left empty is asked for, not called wrong.
- **With mpv missing,** the player page only says to install mpv, not to switch controls you already use.
- **"Learn skips from my seeks" says how it learns,** and the Journal's note on Silo says where Silo passes your ratings
  on.

**Behind the scenes**

- **Signing out of Jellyfin and into Silo stops the old Jellyfin connection.** Nixie kept calling the old server with
  the ended sign-in, 14 times in 4 minutes in one log.
- **Editorial's genre strip stops reading** when you sign in to another server or user, so nothing it read is kept
  under the wrong account.
- **Silo's pictures:** more refused picture addresses are fetched again with a fresh permission, a refused public one
  isn't asked again for half an hour, and picture requests name Nixie.
- **Detailed logs:** Settings, About, Detailed logs turns on more detail for the app, the player and the server
  connection, for when something needs explaining. Every log now notes when the window stops answering for a second
  or more, and when playback stalls.
- **Quieter logs:** one library read sums up its titles once (it could run twice, 41 extra requests); no errors at each
  start for a folder the installer doesn't ship; Silo's live-update reconnects, every 5 minutes, are counted once an
  hour; a canceled start's errors are noted as such; the Journal's filters open without an error.
- **A crash's note names the page** it happened on and the kind of item, never its title.
- **For developers, run-dev keeps its own data folder** (%LOCALAPPDATA%\Nixie-dev), so a development build no longer
  uses the installed Nixie's sign-ins, settings and logs. -SharedData uses the installed copy's folder, as before.
- **A new logo:** the orange nixie tube, on the app, the installer and the shortcuts.

**Verified**

- **The tests:** Core 8,093 and UI 2,419 passed on the final code, with the 1.12.3 and 1.12.4 hotfixes, the sort fix
  and the Restart to update fix merged in, and the basics gate's own 58.
- **After the hotfixes and the sort fix were merged in:** one press is one pause or play, the player's controls and
  playback in all four themes, Silo's Hide and Continue watching checks, and a sort on a 152,800-title library: 21 of
  21. One of the gate's own checks was fixed first: it read the video's time before a click on the seek bar had sent
  its seek. On a test Silo server, Continue watching showed Silo's own row.
- **After the Restart to update fix was merged in:** Restart to update during a film, in Classic and Editorial: Nixie
  closed cleanly, the server got the film's Stopped report at its place, and the film's page offered Resume there. One
  press is one pause or play, and playback, in Classic and Cinematic. The seek bar check now also wants the video
  itself at the click's place, not only the time shown; with a wrong place it fails, as it should.
- **Reviewed:** each part had its own review before it was merged, and a bug hunt over the merged code found nothing to
  hold the release. Its five small findings are queued (four are below).
- **The basics gate, on a test build of the merged code:** every check passed, 193 in all, counting reruns. To save
  time, the checks where this release's parts meet ran in all four themes and the rest once. While another build's
  checks shared the PC, Back took up to 2.1 seconds in all four themes, against 1.2; alone on the PC it passed in all
  four, the slowest at 1.16 seconds. Three of the gate's own checks were fixed: two still expected the gamepad's old B
  or a Continue watching menu without Details, and one missed Cinematic's own subtitles panel. Two more passed when
  rerun.
- **The features, checked again on the merged code:**
  - a video the server won't start says why within 2 seconds, in every theme, on Jellyfin and Silo, and Back leaves;
  - a Home row that fails on its own says so with Try again, in all four themes;
  - memory no longer grows on a film opened from a collection and left with Back (0.5 MB a trip over 25 trips, from
    about 12 before);
  - Esc during the next episode's countdown shows the bars and the countdown goes on, as it says; the gamepad's B steps
    back one thing, and with the bars up it leaves with no next episode;
  - the playback speed carries on to the next episode, while the subtitle delay and Quality go back to normal; after a
    restart all three start normal and Resume starts from the place left;
  - Hide from Next up on Silo, Undo, and "Show in Continue watching and Next up again" from the show's page, in all
    four themes; in Cinematic on a very wide window, the show comes back into its place in Up next;
  - Search, a person's page, Collections, Settings and the Diary at 1280 x 720 and 900 x 600 in all four themes.

**Known issues:** as in 1.12.1, but for the black player page and the empty space after Undo, both fixed above, and:
- **A video a Jellyfin server won't start shows the server's own words,** such as "ServerUnreachable: the server answered
  PlaybackInfo with HTTP 500", or mpv's "loading failed". It has always done this; plainer words are planned. Silo's say
  it in plain words.
- **The stars don't say where your rating is kept,** and films on Jellyfin have none.
- **In a 900 x 600 window,** a person's page cuts its first row at the top, and the Diary's sync note is cut at its left.
- **Opening Home again within 5 minutes** leaves out a row that failed on its own, Try again included, until Home reads
  again.
- **On the player's loading screen the gamepad's B does nothing, and on its error screen Esc does nothing.** Go back
  works on both.
- **With two Nixie windows open,** moving one can undo a setting just saved in the other, such as a sign-in.
- **Down from Home's big picture skips a failed row's Try again.**

## 1.12.4

A hotfix: a click to pause or play always pauses or plays.

- **A quick double click on Play/Pause pauses or plays once.** Clicked twice in a row, the player paused and played
  again at once, so the click seemed to do nothing. The same happened when the first click landed on the picture and
  the second on Play/Pause, which the first click had just brought up under the pointer. Now a double click there
  pauses or plays once, as a single click does. Clicks further apart each still pause or play, and Space, Enter, K
  and a gamepad's A work as before.
- **Nixie's log says what paused or played the video.** One line for each pause or play says whether it came from a
  key, the Play/Pause button, a click on the picture, a gamepad or a remote, and which way it went. It never names a
  title or a server.

## 1.12.3

A hotfix: Continue watching on Silo now matches Silo's own page.

- **Continue watching on a Silo server shows what Silo's own page shows there, in the same order.** Silo puts the
  next episodes of your shows in its Continue watching row, beside what you're partway through. Nixie moved those
  episodes to its Next up row instead, so someone with one film started and five shows to carry on saw one card in
  Continue watching. Now the row holds both, as on Silo. Next up shows on its own only when your Silo profile keeps
  Next up as a separate row, and a title is never in both rows.
- **A title you're watching again stays in Continue watching.** Silo keeps a film or episode you watched before marked
  as watched while you watch it again. Nixie took that mark to mean finished and dropped the title from the row. It
  now stays, at your place in it, with Resume.
- **Continue watching is always your films and shows.** Silo's Continue listening and Continue reading rows look the
  same to an app, and Nixie took the first one it was given, which could be your audiobooks. Nixie now picks the one
  for films and shows, and leaves out anything in it that it can't play.
- **Nixie's log says what Continue watching and Next up showed.** One line for each row says whether Silo has the row,
  how many titles are in progress and how many are next episodes, and how many were left out and why. It never names
  a title or a server.

## 1.12.2

A hotfix: a paused show on Silo no longer starts playing by itself.

- **A show you pause on a Silo server stays paused, however long you leave it.** Silo ends a play that stays paused
  too long, about 15 minutes in. Nixie then started it again by itself, from where you paused, and it played on with
  nobody watching: in one evening's log it happened 7 times, once for 11 minutes. Now the player stays paused on the
  same picture, with the controls as they were. Press Play and it carries on from that spot; move to another spot and
  it waits there, paused, until you press Play. If you were watching when Silo ended a play, Nixie carries on as
  before.
- **The Journal keeps those plays.** Each of those restarts made Nixie count the play as one the server never
  received, so the Journal dropped it. The play Silo ended now counts as stopped where you paused it, and the play you
  finish afterwards is logged as usual.

## 1.12.1

A fix release: posters on Silo.

- **Posters show on Silo servers that hand out TMDb's or TVDB's own picture addresses.** On such a server, 1.11 and
  1.12.0 left almost every card blank, with only its title under it. Nixie took each of those addresses for one whose
  permission had run out, asked the server about the title again instead of fetching the picture, and then gave up.
  Every blank card also cost one of those extra requests to the server, up to 400 an hour. Nixie now fetches such a
  picture as it was given, with nothing of your sign-in sent along, and keeps it on this PC like any other. Pictures
  your PC already noted from 1.12.0 are fetched the same way.
- **When a picture can't be fetched,** Nixie's log now says from which site and why (for example, refused or timed
  out), so a blank card can be explained. It never writes the picture's full address.
- **Signing out** no longer logs a warning about hidden shows on a PC where no show was ever hidden.

**Verified**

- **The cause, on the owner's own list of noted pictures:** 413 of its 415 addresses had no signature, 401 of them on
  TMDb's or TVDB's site, and 1.12.0 fetched none of them. A test with the posters on a second site leaves every card
  blank on 1.12.0, as the owner saw, and spends a request to the server on each; four more tests beside it fail on
  1.12.0 too, and so does the sign-out test without its fix. One small part, taking a newer public address the server
  gives later, was checked by review only.
- **Reviewed:** an independent review found nothing to hold the release; its four small findings are queued.
- **A new basics-gate check** has the test server hand out its posters from a second site, as a real Silo does. Every
  card in view on Home and in Movies shows its picture, in Classic and Drive-in, and nothing of the sign-in went to the
  other site. On 1.12.0 the same check shows no picture at all.
- **TMDb's and TVDB's picture sites** answer a plain request with no key and no sign-in, checked once against the real
  sites.
- **The release build:** Core 7,584 and UI 2,181 tests passed. Windows Defender found no threats in the installer or the
  zip.
- **The basics gate on the release package:** 154 of 159 jobs. The 2560 monitor was on this time, so the row checks ran
  at full size and passed in all four themes, including the 8 that 1.12.0 shipped without. The new poster check passed.
  Its misses:
  - the row check in Classic, where the gate's test build closed with a WinUI error seen before (since 1.7.3) while the
    PC was busy, and Back's timing in three themes under load (up to 4.6 seconds). Each passed when rerun alone;
  - one gamepad Undo step in Cinematic, which fails the same way on 1.12.0 at this window size. It's in Known issues.
- The upgrade, in Windows Sandbox as a standard user, right after publishing (3:52 to 4:06 AM): passed, every check.

**Known issues:** as in 1.12.0, and:
- **In Cinematic on a very wide window,** a show brought back with the gamepad's Undo can leave an empty space in Up next
  where its card should be. The show itself is back. This was in 1.12.0 too; a fix is planned for 1.12.2.

## 1.12.0

Silo extras: five of Silo's own features, on Silo servers only. Jellyfin servers are unchanged.

- **Your ratings, synced with Silo.** The Journal's stars are Silo's own ratings, both ways. A title you rate highly
  can start a Made by Nixie row; one you rate low leaves them. "My rating" joins the Order menus. A rating Silo
  doesn't take stays on this PC, and the Journal says so.
- **Your watchlist.** A "Your watchlist" row on Home in every theme, an "On your watchlist" mark on cards, add and
  remove from a card's menu with Undo, and a watchlist filter and sort in the library. Where the server takes
  requests, Discover's titles that aren't on the server can be added too; Nixie says before you click that this
  also asks the server for the title.
- **Save as a Silo collection.** On Silo, Save as playlist becomes Save as a Silo collection, in the order shown.
  If Silo stops part way, Save again adds the rest, even after a restart. Silo's own collections show in Silo's order.
- **Seasonal picks.** Silo's seasonal picks fill Nixie's Christmas, Thanksgiving and Halloween rows, so a library
  without tags gets them too, with Nixie's own dates.
- **Hide from Next up.** An episode's menu in Continue watching and Next up can hide the whole show from both rows
  until you watch it again. The notice says what it does, including that Silo may tell a connected watch service you
  dropped the show, and Undo puts it back. Later, the show's own menu can show it in both rows again.
- **Undo with a gamepad.** Y undoes the newest notice, and D-pad Down from the bottom row reaches its Undo. With two
  notices up, Ctrl+Z and Y undo the newest one first.
- **The Diary on Silo** says Silo, not Jellyfin.
- **Editorial on a very big library** uses far less memory: its genre strip keeps a summary instead of every title
  (about 3.4 GB down to 1.35 GB at 190,000 titles). That also ends a pause of up to 2 seconds on the Collections page's
  first scroll on a busy PC.

**Verified**

- Each part was reviewed and its findings fixed, five Majors among them: a save to Silo that stopped part way was
  forgotten after leaving the page; watchlist removals and their Undo changed a title's request without saying so; a
  saved filter dropped the watchlist part; titles not on the server were offered to a profile with an age limit; and
  what hiding a show tells a watch service was only in a tooltip. Every fix has a test that fails without it.
- **The parts together were reviewed again, and bug-hunted.** Fixed from those:
  - Save as a Silo collection saves in the page's own order, "My rating" included;
  - a refusal and a busy Silo are said in their own words, never as "couldn't reach Silo";
  - a hidden show can be undone with a gamepad, and shown again later from its menu;
  - the keyboard goes back to the card that came back;
  - an Undo runs only for the profile that made it;
  - two notices never share a spot or an Undo key.

  Every fix has a test that fails without it.
- **A pause the gate found:** in Editorial, with 190,000 titles and a busy PC, the Collections page's first scroll
  paused 1.6 to 2 seconds while Nixie reclaimed the memory its genre strip held. The strip now keeps a summary, and
  the gate checks the memory left after a scroll.
- Checked live on a local Silo test server: ratings both ways, the watchlist, saving a collection, seasonal picks,
  hiding, Undo and showing a show again, each left as it was found.
- Tests that failed only on a busy PC now wait on what they check; both suites passed twice in full under load.
- **The release build:** Core 7,577 and UI 2,171 tests passed. Windows Defender found no threats in the installer or the
  zip.
- **The basics gate on the release package:** 148 of 157 jobs. New checks cover the watchlist on a profile with an age
  limit, Silo's collection order, and Undo with a gamepad in every theme. Its misses:
  - 8 row checks at full size: the row checks need the 2560 monitor on, and it was off (a known gap; they run once it's
    on);
  - one no-play check in Drive-in, where the player page stayed black, with no words, for 8 seconds under load. It
    passed twice when rerun alone. 1.12 didn't change the player page; it's in Known issues.
- The upgrade, in Windows Sandbox as a standard user, right after publishing (8:51 to 9:05 PM): passed, every check.

**Known issues:** as in 1.11.2, and:
- **Rarely, on a busy PC,** a film that can't play can leave the player page black for a while instead of saying why.
  The title bar's Nixie button still leads Home. A fix is planned for 1.12.1.
## 1.11.2

Two more Silo fixes.

- **A Silo profile given an age limit** no longer shows cards of titles it can no longer open in Made by Nixie, the
  categories and Collections 2. Nixie notices the new limit at sign-in or when you switch profiles, and builds those
  rows again right away.
- **A play that couldn't start its stream** on a Silo server is now ended on the server at once. Before, the server could
  keep it open for up to 45 seconds, and on an account allowed one stream at a time, your next play was refused.

**Verified**

- **Both fixes were reviewed** and their findings fixed. Those findings:
  - all of Home waited for the limits check, where only the Made by Nixie rows should;
  - a check that failed could fail Home;
  - a library read could be saved beside the wrong limits;
  - a rebuild forgot a slow server's page size;
  - the stop saved the replan's target instead of the last spot Silo took.

  Every fix has a test that fails without it.
- **Checked live on a local Silo test server before this release:** a profile with a PG limit saw 3 of 9 titles, and a
  hidden title's page and playback were refused, so Silo applies a profile's limits everywhere.
- **The release build:** Core 7,272 and UI 2,136 tests passed. Six timing tests failed in the full run, while other work
  loaded the PC, and passed on their own. Windows Defender found no threats in the installer or the zip.
- **The basics gate on the release package:** 139 of 147 jobs. It has two new checks: a mid-play change Silo refuses, and
  one it accepts that the player can't load. Each ends with exactly one stop at the right spot. Its only misses were 8
  row checks at full size, which couldn't run at 2560 x 1440 because that monitor wasn't available (a known gap).
- The upgrade, in Windows Sandbox as a standard user, right after publishing (8:39 to 8:53 AM): passed, every check.

**Known issues:** as in 1.11.1.

## 1.11.1

Fixes for 1.11's Silo sign-in and playback.

- **Two Nixie windows on one Silo account** no longer undo each other's sign-in. When one window renewed the sign-in,
  the other could save the old one over it, and the next start asked you to sign in again.
- **A play longer than 24 hours** on a Silo server goes on. Before its stream link runs out, the player picks up again
  at the same spot on a new link, paused if you had paused it.
- **Typing a saved Silo server's address** that now leads to a different server adds it as a new server, and says so.
  Before, it always opened the saved one.

**Verified**

- **Each fix was reviewed** and its findings fixed. The review's findings:
  - a "newer sign-in" decided by the PC's clock;
  - a false "different server" for 1.10 upgraders;
  - a wrong spot saved while a long play reopened;
  - a restart loop that could happen;
  - a settings read outside its lock.

  Every fix has a test that fails without it.
- **Live on a local Silo test server:** a new plan gives the same play a fresh stream link, good for 24 hours from that
  moment, for direct play and for HLS.
- **The release build:** Core 7,251 and UI 2,135 tests passed. Five timing tests failed in the full run, while other
  work loaded the PC, and passed on their own. Windows Defender found no threats in the installer or the zip.
- **The basics gate on the release package:** 134 of 145 jobs. None of the misses is an app bug:
  - 8 row checks at full size couldn't run at 2560 x 1440, because that monitor wasn't available (a known gap);
  - Back took longer than 1.2 s on two pages under the gate's load (a known issue);
  - one restart check in Editorial missed the closing copy's last report under load. Rerun on its own, it passed 40 of 40
    in Editorial and in Classic.
- The upgrade, in Windows Sandbox as a standard user, right after publishing (4:23 to 4:38 AM): passed, every check.
  1.11.1 installs over 1.11.0 and keeps its data; Restart to update installs quietly and opens Nixie again; and 1.11.0's
  own Restart to update brings 1.11.1, which says "Updated".

**Known issues:** as in 1.11.0, apart from these.

## 1.11.0

Silo, fully native: on a Silo server, Nixie works at the server's own address alone, with no Jellyfin address.

- **Signing in** at a Silo server's own address goes straight to Silo: by password, by a code you approve on another
  device, or by profile, PIN profiles included. "Who's watching?" switches profiles without signing in again.
- **Everything else runs on Silo's own API too:** Home, Continue watching and Next up, libraries, A to Z, filters and
  search, film, show, season, episode and person pages, marks and favourites, collections, Made by Nixie and
  Collections 2, playback, and live updates from Silo's own apps.
- **What you had carries over:** your library index, Journal, learned skips and saved collections keep working, because
  Silo's ids map to the same ones.
- Adding a Jellyfin server is unchanged.

**Verified**

- **Ten streams, each reviewed and its findings fixed:** the setup, sign-in, the catalog, the library index, Home,
  playback, the player's bridge, live updates, pictures, and the test server's Silo API. Every fix has a test that fails
  without it.
- **No Jellyfin address on Silo:** the test server counts every request to Silo's Jellyfin layer, and every Silo check
  counted zero.
- **Silo, live on a local Silo test server:** sign-in by password, by code and by profile; Home; film and series pages;
  playback with seeks, a stop and the resume spot kept; a restart staying signed in: 25 of 25.
- **Scale:** a test library of 190,000 titles was read in 958 requests, within Silo's request limits.
- **The owner's test builds:** b1 found that typing a Silo server's own address could fail to open Silo's sign-in. b2
  fixes it, and a new gate check makes the server slow to answer.
- **The release build:** Core 7,239 and UI 2,129 tests passed; two UI timing tests failed in the full run and passed on
  their own. Windows Defender found no threats in the installer or the zip.
- **The basics gate on the release package:** 133 of 144 jobs, with 22 new Silo checks. None of the misses is an app bug:
  - 8 row checks at full size couldn't run at 2560 x 1440, because that monitor wasn't available (a known gap);
  - a menus check and a Back check in Classic passed when rerun. The Back run had hit the rare close crash known since
    1.6 (in `coreclr.dll`), not seen since 24 November;
  - the audio and quality check couldn't open the player's menus on the release package. Run on the gate's own build,
    which can move the pointer, it passed 17 of 17: Audio > Japanese and Quality > 480p each made a new plan on Silo and
    the video went on.
- The upgrade, in Windows Sandbox as a standard user, right after publishing (11:40 to 11:54 PM): passed, every check.
  1.11.0 installs over 1.10.1 and keeps its data; Restart to update installs quietly and opens Nixie again; and 1.10.1's
  own Restart to update brings 1.11.0, which says "Updated".

**Known issues:**

- **On a Silo server, Settings' Quick Connect** approves Silo's own sign-in codes ("ABCD-1234"), not the six-digit codes of
  other Jellyfin apps.
- **A single play longer than 24 hours** on a Silo server can stop when its stream link runs out. Play it again to carry on
  from where it stopped.

## 1.10.1

The Silo sign-in's words: no "Jellyfin address" on the way to Silo.

- **Signing in at a Silo server** no longer says "Choose a Jellyfin server" or "Jellyfin address". The page shows one
  heading, "Sign in to Silo", and the address Nixie uses is called Silo's address for apps like Nixie, in the box,
  for Narrator, in the progress lines and in the messages.
- **The example address** on the Silo path is a neutral one.
- Adding a Jellyfin server by its address is unchanged.

**Verified**

- **The change was reviewed** and its findings fixed. They were a doubled heading, two untested progress lines, and a
  "jellyfin" example address. A test now checks every word the Silo path can show, in any case, for "Jellyfin".
- **The release build:** Core 6,559 and UI 2,071 tests passed. One timing test failed in the full run and passed on its
  own. Windows Defender found no threats in the installer or the zip.
- **The basics gate on the release package:** 120 of 124 jobs. None of the misses is an app bug:
  - Back took longer than 1.2 s on three pages under the gate's load, as in 1.9.1 and 1.10.0 (a known issue).
  - One item-buttons check in Drive-in, a season marked watched with the mouse, missed its server call while other work
    loaded the machine. Rerun on its own, it passed 48 of 48.
- The upgrade, in Windows Sandbox as a standard user, right after publishing (12:11 to 12:27 AM): passed, every check.
  1.10.1 installs over 1.10.0 and keeps its data; Restart to update installs quietly and opens Nixie again; and 1.10.0's
  own Restart to update brings 1.10.1, which says "Updated".

**Known issues:** as in 1.10.0, apart from the sign-in's words.

## 1.10.0

Silo: on a Silo server, Nixie keeps its Silo sign-in, reads Silo's own catalog for keywords, critics' scores and box
sets, and looks up trailers on TMDb when the server lists none.

- **The Silo sign-in is kept.** After you sign in at a Silo server's own address, Nixie keeps the Silo session and reads
  Silo's own catalog beside the Jellyfin address. "Remember me" keeps it across restarts.
  - A server added by its Jellyfin address can **Sign in to Silo too**, in Settings > Servers and accounts.
  - The Silo session is always the Jellyfin user's own profile.
  - Sign out ends both.
- **Silo's catalog in Made by Nixie.** On a Silo server, Nixie reads Silo's keywords, networks, critics' and audience
  scores and box sets into its library.
  - Categories that need keywords or networks can now be made.
  - Acclaimed and "Best rated" use the scores.
  - Franchises come from Silo's box sets.
  - Countries Silo sends as codes are named.
  - Silo's whole catalog is read at most once a day; between those reads, only what's newly added.
- **Trailers when the server has none.** Pressing Trailer on a film or show the server lists no trailer for looks one
  up on TMDb: a YouTube trailer, or else a teaser, in your language, then English, then the film's own.
  - Nothing is asked before you press it.
  - Settings > Playback turns it off.
- **One budget on Silo:** Nixie's reads through Silo's own address and its Jellyfin address share Silo's limits.
- **The player's messages** no longer start with "MPV:"; they're in Nixie's own words.
- **After the update:** the saved library shows at once, and Silo's catalog is read at the next start on a Silo server.

**Verified**

- **The streams:** the kept Silo sign-in with Silo's catalog, and the trailer lookup. Each was reviewed and its findings
  fixed. Every fix has a test that fails without it.
- **Silo, live on a local Silo test server:** the kept sign-in, Silo's catalog read beside the Jellyfin address, and the
  trailer lookup. A test library of 190,000 titles read Silo's catalog within its request limits, and scrolled smoothly.
- **The release build:** Core 6,559 and UI 2,070 tests passed, none failed. Windows Defender found no threats in the
  installer or the zip.
- **The basics gate on the release package:** 118 of 124 jobs. Its 10 new Silo checks all passed. None of the misses is
  an app bug:
  - Back took longer than 1.2 s on some pages under the gate's load: 4 jobs at first; when rerun on their own, 3, as in
    1.9.1 (a known issue);
  - one scroll check in Editorial didn't reach the end in time. It passed in all four themes when rerun;
  - one scroll stress in Drive-in hit the known WinUI crash in its library under synthetic jumps (1.7.3's).
- The upgrade, in Windows Sandbox as a standard user, right after publishing (9:47 to 10:02 PM): passed, every check.
  1.10.0 installs over 1.9.1 and keeps its data; Restart to update installs quietly and opens Nixie again; and 1.9.1's
  own Restart to update brings 1.10.0, which says "Updated".

**Known issues:**

- **The Silo sign-in still says "Jellyfin address"** where it means Silo's address for apps like Nixie. 1.10.1 changes
  the words, and 1.11 makes Nixie work at a Silo server's own address alone.
- **Back to a page** can take longer than 1.2 s late in a long session under load.
- **A rare WinUI crash** in Drive-in's library under synthetic scroll jumps, since 1.7.3. It hasn't been seen with a real
  mouse or keyboard.

## 1.9.1

Each Made by Nixie collection opens in its own order, and Nixie works with Silo servers, including a Silo server's own
address. Plus fixes: the player says why when nothing can play, instead of a black page.

- **Each collection opens in its own order.**
  - **Categories** open best for you: titles like what you've watched lately, better rated first.
  - **Decades, networks, genres, Acclaimed and the holiday rows** open best rated first.
  - **More like** opens closest first, **franchises** in release order, and **Unfinished series** with the one you left
    most recently first.
  - In each, titles you haven't started come first and finished ones last. A to Z is still in the Order menu with its
    reverse, and your choice is kept across Back and R.
  - A collection's tile shows the same titles first as its page.
- **Silo servers.** Nixie works with Silo servers through their Jellyfin-compatible address, and now also when you type
  a Silo server's own address.
  - Nixie signs in to Silo with your password, or with a code you approve on another device, and asks which profile.
    "name#profile" works, and a profile with a PIN asks for it.
  - It then asks Silo for its Jellyfin address and signs you in there, without asking for the password again. If Silo
    names an address on another host, Nixie shows it and asks first.
  - Libraries, box sets and long series are read in full on servers that send at most 1,000 titles at a time.
  - When a server asks Nixie to wait (too many tries, or busy), Nixie waits as long as asked and says so in plain words.
  - On a server without playlists, Save as playlist says so, and the offer goes after a second refusal.
  - An account that has to set a new password in Silo first is told so, and its saved password is kept.
  - A title whose file has its own id plays in Nixie's own player too.
- **When nothing can play**, the player says why ("the server has no version of this that can play here") and offers Go
  back, instead of a black page. The same goes for a next episode that can't play.
- **An address that answers with a web page** says so, instead of "something went wrong". A Silo server's own web page
  is recognised.
- **Sign-in no longer logs an error** on servers that don't give a plugin list.
- **A show's watch state** reads correctly on servers that count its episodes differently.
- **This week on the Collections page** keeps the keyboard on the tile it was on when its tiles change while the page is
  open, and End, the arrow keys and Down from the row above land on tiles you can see (they could land on one that wasn't
  drawn). Narrator says each tile's place in the row correctly.

**Verified**

- **The streams:** each Made by Nixie collection's own order, Silo compatibility, signing in at a Silo server's own
  address, and the leftovers. Each was reviewed and its findings fixed; the Silo fixes were reviewed twice. Every fix has a
  test that fails without it.
- **Silo, live on a local Silo test server:**
  - On desktop: sign-in by password, by code and with a profile, Home, libraries, playback with progress and stop
    reports, and resume.
  - On TV, the same checks on an emulator.
  - Signing in at a real Silo server's own address was also tried on a real Silo server, and it worked.
- **Held before tagging, and a regression found:** the first release gate's misses were rerun on 1.9.0 and 1.9.1. They
  showed that This week's new order triggered an old row bug: Narrator read wrong places, and End could land on a tile
  that wasn't drawn. It was fixed, then reviewed twice. The keyboard now stays on its tile, and a new gate check would
  catch it.
- **The release build:** Core 6,426 and UI 2,035 tests passed, none failed. Windows Defender found no threats in the
  installer or the zip.
- **The basics gate on the release package:** 110 of 114 jobs. No app bug:
  - Back took longer than 1.2 s on three pages under the gate's load (3 jobs; a known issue);
  - one scroll stress in Drive-in hit the known WinUI crash in its library under synthetic jumps (1.7.3's, below).

  The row checks at full size, the scroll checks and both keyboard-focus checks passed in all four themes.
- The upgrade, in Windows Sandbox as a standard user, right after publishing (5:55 to 6:09 PM): passed, every check.
  1.9.1 installs over 1.9.0 and keeps its data; Restart to update installs quietly and opens Nixie again; and 1.9.0's
  own Restart to update brings 1.9.1, which says "Updated".

**Known issues:**

- **On Silo,** many film categories stay empty. Silo's Jellyfin-compatible address sends few keywords and critics'
  ratings; 1.10 reads Silo's own catalog for them. *(Checked for 1.12.3: since 1.11, signed in at Silo's own address,
  Nixie reads each film's keywords from Silo's catalog, 6 of 7 films on a test server against none before. Critics'
  scores weren't checked: the test server has none.)*
- **Silo doesn't narrow "what changed since"**, so R reads a little more there (16 requests on a small server); this is
  bounded.
- **Closing Nixie during the first full read of a new server** means the next start reads it all again.
- **A Silo server behind a proxy that redirects** isn't recognised as Silo.
- **Back to a page** can take longer than 1.2 s late in a long session under load.
- **A rare WinUI crash** in Drive-in's library under synthetic scroll jumps, since 1.7.3. It hasn't been seen with a
  real mouse or keyboard.

## 1.9.0

Collections 2: Made by Nixie learns from what you watch. More like rows for what you've been watching, categories that
say which of your titles are inside, a Spotlight picked by taste, and far fewer library reads on big servers.

- **More like, for what you're watching.** One row for each show you watched 3 or more episodes of, or finished, in the
  last 30 days, and each film you finished, newest first, up to six. Titles count as alike only when they share more
  than a studio or network, and the reason says what they share.
- **Categories.** Named categories of films and shows ("Crime Dramas from the 1970s", "BBC Sitcoms Made Since 2000"),
  made on this PC from the server's genres, networks, decades, countries and keywords, and for shows from what each
  summary says. Summaries are read once, on this PC; nothing about your library leaves it.
  - The Collections page's **Categories** row picks about 12 for the week from what you watch. Each names up to two of
    your titles inside (With “…” and “…”). A category made of a genre, a network or a decade alone shows only with two or
    more of your titles inside. Up to six of your categories stay from week to week; the rest change.
  - **See all** shows the categories your watching supports, plus one to explore, best fit first and the same all week.
    A to Z is a click away. With nothing watched yet, it shows the row.
  - Holiday categories show only in their season: Christmas from 20 November, and a Thanksgiving row from 1 November.
  - **Settings > Collections > Categories** turns them off, which also stops the summary reading and deletes what it
    found. If every Made by Nixie kind was off before the update, Categories starts off too.
- **The weekly Spotlight follows your taste.** It's drawn from the directors, actors and studios nearest what you've
  played, and none comes back within 8 weeks.
- **Franchises** opens on the ones in progress, then the ones you haven't started, then the ones you finished.
  Franchises with the same name show their years.
- **Fairer rankings.** Brand-new titles and concert films no longer lead Acclaimed on a handful of ratings, and shows
  aren't ranked below films for having no critics' ratings.
- **Big servers.** Nixie reads the whole library of a server at most once a day. Other starts, and R, read only what
  changed: 13 requests where it made about 200 on a server of 190,000 titles. Watched marks and favourites from other
  devices come in at the start and on R. A title removed from the server leaves Collections at that day's read, and
  opening it before then says the server doesn't have it any more.
- **Scrolling.** The Collections page moves a full step per wheel notch at any speed, hands the wheel to the rows at its
  end, and Page Down works.
- **After the update:** the saved library shows at once, and the categories' keywords come with the next daily read,
  with no extra read. On a server whose titles carry no TMDb keywords, most film categories can't be made, and show
  categories come from genres, networks and summaries.

**Verified**

- Six streams for the categories (the catalogue, the matcher, the wiring, the lineup, the summary pass, the page), each
  reviewed when it was done and again after its fixes, then an independent critical review that reshaped See all and led
  to the "because you watched" rebuild, reviewed in turn. Every fix has a test that fails without it.
- Offline runs of 1.9's own code on copies of a real library of about 190,000 titles (no server contacted, the copies
  deleted after): the shows played there that land in a shown category went from 20 (1.8) to 31.
- A bug hunt on the merged build; its Majors (a first-start settings race was 1.8.1's; here, the week saved before the
  summaries were read, and show categories ranked below films) were fixed before the build.
- The Collections page's scroll, timed in a new release check on a fake server of about 190,000 titles: no frame over
  50 ms in 48 full scrolls, in all four themes.
- The library reads on a fake server of 190,000 titles: a start with a small change made 13 requests and 163 KB, against
  about 200 requests and 329 MB before.
- The release build: Core 6,329 tests and UI 1,896 passed, none failed; the package's checks ran; Windows Defender found
  no threats in the installer or the zip.
- The basics gate on the release package: 99 of 110 jobs. No app bug: the rows at 2560 × 1392 didn't run (the large
  monitor was off, 8 jobs), and one check couldn't set up its case because the people read finished first (3 jobs).
- The upgrade, in Windows Sandbox as a standard user, right after publishing (6:16 to 6:30 PM): passed, every check.
  1.9.0 installs over 1.8.1 and keeps its data; Restart to update installs quietly and opens Nixie again; and 1.8.1's
  own Restart to update brings 1.9.0, which says "Updated".

**Known issues:**

- Removing a played mark on another device shows after the day's whole read, not at once.
- A title removed from the server stays in Collections until the day's read (opening it says it's gone).
- Country codes on some servers ("IT" for Italy) and networks listed as production companies keep some categories
  empty.
- On a server with no critics' ratings and few community ratings, quality can't tell categories apart, so "For you"
  leans on fit alone.
- Going back to 1.8.1 can show keywords 1.9 only uses for matching, until 1.8.1's next daily read.

## 1.8.1

Fixes: Made by Nixie's picks fit a real library better, Back to Collections is instant, and pages you come back to
no longer hold on to memory.

- **Made by Nixie, tuned on a real library of 30,000 titles:**
  - Picks tied to what you watched most recently come first, on Home and in This week.
  - **"More like"** leaves out shows and films you've already started, so a show you're watching isn't suggested back
    to you.
  - A show with episodes left says **"You watched 36 of 39 episodes of …"**, not "You finished".
  - **Unfinished series** leaves out shows with only one or two episodes played, and shows you've finished.
  - **Christmas collections open on 20 November**, best first, unwatched first. Halloween's are in the same order.
  - **Franchises need three films**, or one you've started or pinned. Two-film pairs no longer fill the Collections
    page, and they still lead you to the next film.
  - "Next in X-Men" where it read "Next after X-Men", a franchise pick no longer says "Next after" the very film it
    offers, and no country or network is named first in "Shares …".
  - Switching user while the week's Spotlight was being made no longer gives one user the other's pick.
- **Back:**
  - Back to Collections puts you on the collection you left at once, even on a busy PC.
  - Back, and the mouse's back and forward buttons, work with the search suggestions open.
  - Quick Back and Forward on a slow server keep the newest resume points, watched episodes and results, on every page
    that refreshes behind Back.
  - Home just after midnight shows the new day's picks, also after a restart.
- **Memory:** a film or Collection page you come back to with Back no longer keeps 6 to 15 MB each time, Narrator
  reading or not.
- **Narrator** says each card's place on a Collection page ("2 of 24"), on the first visit and after Back.
- **Closing and reopening:** closing Nixie during a film, or just after leaving one, and opening it again at once keeps
  your place and stays one device.
- **The library index:** a server with a mixed library no longer makes Nixie read every title again at the start, and
  a title removed while another was added there leaves Made by Nixie at the next start.
- **Tiles:** a server collection's or playlist's tile no longer has empty space under its words.
- **First start:** on a new install, Made by Nixie, the Collections page and the Movies and Shows tabs could stop
  working, and settings stopped saving, until Nixie was restarted.

**Verified**

- Three streams, each reviewed when it was done and again after its fixes. The reviews' one Major (a Back check that
  could pass a slow Back on the app's own timing) was reverted before the merge, and the collection fixes had a second
  review of their own. Every fix has a test that fails without it.
- Made by Nixie's fixes come from running 1.8.0's own picks offline on a real library of 30,000 titles (copies of its
  index and history, no server contacted): 4 of This week's 9 picks fitted before.
- A bug hunt on the merged build: its Major, a first start's settings race in old code (1 in 9 first starts), was fixed
  before the final build, with a test of 8 threads at once and a harness check that now fails any run showing it. Its
  Minor ("Next after" the very film offered) was fixed too.
- Memory: a page come back to by Back kept 5.7 to 11.5 MB a round in 1.8.0, and 0.2 to 1 MB now, in two new checks of
  the basics gate.
- The release build: Core 6,004 tests and UI 1,879 passed, none failed; the package's 150 checks passed; Windows
  Defender found no threats in the installer or the zip.
- The basics gate on the release package: 92 of 98 jobs in 86 min. No app bug: the rows at 2560 × 1392 didn't run (the
  large monitor was off, 4 jobs); one Drive-in Back cell was slow only under load and passed 38 of 38 alone; and one
  check couldn't set up its case because the people read finished first (the same case passed in the other themes).
- The upgrade, in Windows Sandbox as a standard user, right after publishing (9:50 to 10:04 PM): passed, every check.
  1.8.1 installs over 1.8.0 and keeps its data; Restart to update installs quietly and opens Nixie again; and 1.8.0's
  own Restart to update brings 1.8.1, which says "Updated".

**For a hand check** (off-screen runs can't do these): Narrator itself on a Collection page's places ("2 of 24").

**Known issues:**

- Back to Drive-in's Home at 1280 × 720 can take 1.1 to 1.2 s late in a long session (1.8.0 too).
- Reopening Nixie right after closing it during a film can leave its window unresponsive for up to about 2 s while the
  closing copy lets go of its device; that wait is what keeps it one device.
- Closing during playback in Windows Media Player can still let a quick reopen sign in before that player's last report.
- Christmas collections with fewer than 8 unwatched titles don't reach This week or Home.
- Editorial's library at its largest size was seen to jump after Back once; it hasn't been seen since.

## 1.8.0

Collections, better: Made by Nixie picks about ten collections for the week and says why each is there, among them
picks tied to what you finished and a weekly Spotlight. Home shows its first Made by Nixie row in about a second, and
any collection's order can be reversed.

- **Made by Nixie's picks for the week.** Made by Nixie on the Collections page opens with **This week**: ten
  collections or fewer, picked from everything Nixie makes from the server's libraries, each with its reason.
  - No two are near copies (of two that share more than half their titles, the better one stays), none is too small to
    be worth opening or so broad it is really a filter, and there are at most two of a kind.
  - The picks are the same all day. "Acclaimed, not seen yet" and "Under 90 minutes" turn their titles each day, themes
    change each week and award lists each month, and a pick tied to a title you finished holds for three days. A new
    day brings the new picks when you come back to Home or Collections, past midnight too.
  - **Home shows two of them** after New in: one tied to a title you finished first, then what's in season, "Trending
    on this server" or the week's Spotlight, then the rest in the week's order. Unfinished series stays a row of its
    own. A collection holds the same titles in the same order on Home, in This week and in its own row.
- **Picks tied to what you finished.** A film, show or anime you finished (a show once 90 % of its episodes are
  watched) or made a favourite brings the most personal picks, each saying why:
  - **"Next in Mission: Impossible"**: a franchise you've started, from the next film: "Next: Mission: Impossible II
    (2000) · 1 of 4 films watched". A favourite alone doesn't start one.
  - **"More like Heat"**: titles that share its rarer traits, such as keywords, cast, director or decade, not just a
    genre: "Shares heists, drama and the 1990s · 9 films".
  - **"More from Denis Villeneuve"**: the director or one of the three leads of such a title, with five or more titles
    here you haven't seen: "You finished Arrival · 6 more films, none watched".
  - Each holds for three days, and a title finished in the last three days comes first. With nothing finished or made
    a favourite, none show.
  - For More from and the Spotlight, the library index reads each title's director and three leads again, once,
    behind the titles: no row waits for it, later reads ask only for the new titles' people, and it lets each page go
    as it comes (about 200 MB at its peak, on 25,000 titles). More from waits until nearly every title's people are in.
    With both turned off, Nixie doesn't read the titles' people at all.
- **The weekly Spotlight.** Every Monday Made by Nixie spotlights one director, lead actor or studio with a house style
  (Studio Ghibli, Pixar, A24, Aardman and 26 more) with well-rated titles on the server, five or more of them not
  watched: "Spotlight: Jean-Pierre Melville", "Director · 8 films, none watched · until Sun 29 Nov". The best-rated ones
  you haven't seen come first. It stays all week, to Sunday; directors and actors take turns, and no one comes two weeks
  running. A director needs 6 films here, an actor 8 titles billed among the first three.
- **Every Made by Nixie tile says why it's there.** Under its title: one or two facts, how many titles are here and how
  many you haven't watched, and an end date when there is one ("TMDb keyword “heist” · 5 films, none watched",
  "Academy Awards · 2 films, 1 unwatched", "Halloween and horror · 11 films, none watched · until Sat 31 Oct"). Home's
  Made by Nixie rows say it under their names.
  - **Award badges:** with "Awards and genres from Wikidata" on (Settings > Look up lists online), a tile wears up to
    two badges for the awards its titles won or were nominated for, such as "Best Picture winner" or "2 Palme d'Or
    winners". Trending tiles too.
  - Titles lead with what the collection is and never start with "Your": Home's trending row is now **"Trending on this
    server"** (it was "Trending in your library").
  - Narrator reads each tile's title, "made by Nixie", its kind, its reason and its badges.
  - A tile's words get more room when Windows' text size is larger, and long badges wrap instead of being cut.
- **Home's Made by Nixie row comes in about a second.** On a first start with a library of 25,000 titles, Home's first
  Made by Nixie row shows about 1 s after Home opens, from the first titles read; it waited 11 to 15 s for the whole
  library before. The rows from the whole library then take its place where it is, with the keyboard kept on the same
  card. On later starts the saved rows show in 0.2 to 0.6 s. The Spotlight is made after the first rows and never holds
  them up.
- **Reverse any order.** The page of a collection, a playlist or a Made by Nixie collection has a direction button next
  to Order, and so has the Collections page's See all. It reverses whichever order is chosen: "Newest first" to "Oldest
  first", "A to Z" to "Z to A", "First to last" to "Last to first". Films with no date stay last either way.
  - It is kept as Order and Hide watched are, through Back, Forward and R.
  - Narrator names the direction and what a press does ("Newest first, switch to oldest first"). The keyboard and a
    gamepad reach it, and nothing in the toolbar moves when it flips.
  - Save as playlist saves the order shown.
- **A pin outlives its week.** A pinned Spotlight, or a pick tied to what you finished, stays in Saved after it moves
  on: Nixie makes it again where it can, and otherwise keeps it there marked "Ended", with a page that says so and how
  to unpin it.
- **Settings > Collections:**
  - **Made by Nixie collections** has a switch each for Next in, More like, More from and Spotlight, each saying what
    it makes. More from's and Spotlight's say that with both off Nixie doesn't read the titles' people, and turning
    them off stops a read under way. With every kind off, there is no Made by Nixie on Home or Collections, and no
    people are read.
  - **Made by Nixie on Home** has two new switches:
    - **This week's picks**: Home's rows of the week's picks (those tied to what you finished, themes, award lists,
      the Spotlight, Under 90 minutes). "Acclaimed, not seen yet", In season and Unfinished series keep their own
      switches, and the trending row follows its sources'. It takes the place of "A collection a day": if you turned
      that off, the picks show on Home all the same until you turn this off.
    - **A third row of picks**: three of the week's picks on Home instead of two.

**Fixed**

- **Home never shows another server's page.** Signing out and into another server while Home was still filling could
  save the first server's Home as the second's, shown at the next visit until it refreshed.
- **A saved filter's tile said "0 titles"** (since 1.7). It now says its library and what it keeps: "Movies · Horror ·
  Unwatched".
- **Another copy's update no longer closes Nixie as it starts** (since 1.5). A copy of Nixie (a portable one, say)
  opened while another copy on this PC was installing its update closed again at once ("an install is under way").
  Only an update of its own copy ends a start now.

**Verified**

- Four streams, each reviewed as it was done and again after its fixes. Every Major the reviews found was fixed before
  the merge, among them a rewatch counted for any title started twice, an interrupted read of the people starting over
  from nothing, a show 90 % watched counted as unwatched by the Spotlight, Home's first row waiting for the Spotlight,
  and Home saved under another server. Every rule and fix has a test that fails without it.
- A bug hunt on the merged build, at 25,470 titles: its two Majors and three Minors were fixed before the build. This
  week now keeps the keyboard on its tile when the people come in and the row changes (the keyboard went to Back), and
  every kind switched off now turns Made by Nixie and the people read off. 1.8's off-screen checks are in the basics
  gate.
- The people read with real-sized casts (40 people a title) in a test of 25,000 titles: its peak 200 MB above the
  titles' and 1.0 s (858 MB and 2.6 s before the hunt's fix); on our test Jellyfin 12.4 with its real casts, 2.7 s
  (3.5 s).
- Off-screen in all four themes: the tiles' words, counts, badges and Narrator names at 1280 × 720, 1920 wide and
  2560 × 1392; the direction button by keyboard, mouse, quick presses and a gamepad, every order both ways with nothing
  in the toolbar moving, kept after Back, Forward and R; This week, Home's rows and See all's button kept after Back.
- On a test Jellyfin 12.4 with 25,738 titles: the titles in 8.3 s and their directors and leads 9.5 s behind them;
  later, 100 new titles' people in 78 ms; as an account with 1,000 films watched, Made by Nixie's collections in 0.3 s
  and the Collections page in 2 s. The saved index is about 170 bytes a title larger (23.4 MB there) and still loads in
  about 0.2 s.
- On a test server's library of 25,000 titles: Home's first Made by Nixie row about 1 s after Home opens on a first
  start (11 to 15 s before), and the week's picks made in 25 to 87 ms.
- The release build: Core 5,961 tests and UI 1,861 passed, none failed; the package's own checks ran; Windows
  Defender found no threats in the folder, the installer or the zip.
- The basics gate on the release package: 78 of 91 jobs in 160 min on a busy PC. No app bug: three of its checks
  still expected 1.7.5's Home rows or raced the keyboard, and were fixed and passed on rerun (the tiles 25 of 25 in
  four themes, Collections 35 of 35, the item pages' buttons 46 of 46); two Back cells were slow only under load; the
  rows at 2560 × 1392 didn't run (the large monitor was off); and one Drive-in stress run hit the Windows input
  crash already listed in the known issues.
- The upgrade, in Windows Sandbox as a standard user, right after publishing (8:22 to 8:36 AM): passed, every check.
  1.8.0 installs over 1.7.5 and keeps its data; Restart to update installs quietly and opens Nixie again (the helper's
  new per-folder lock in its first real run); and 1.7.5's own Restart to update brings 1.8.0, which says "Updated".

**For a hand check** (off-screen runs can't do these): Windows' text size at 125 % and 150 % on Made by Nixie's tiles,
and Narrator itself on This week and the direction button.

**Known issues:**

- On a first start, More from and a person's Spotlight wait until the index has read the titles' people: This week
  takes them as soon as they are in, Home at the next visit or R. On the next start Home swaps two of its rows for them
  a couple of seconds after it opens, once.
- Midnight and the week's turn were checked by reading the code, not by a run across them. After a restart just after
  midnight, Home can show yesterday's picks until your next visit to it.

## 1.7.5

Back is instant, every fix left from earlier releases, and the basics gate on every release build.

- **Back is instant.** Going back to a page you just left shows it as it was, at once, with no loading: a collection
  you left for one of its films, a playlist, a Made by Nixie collection, a library, a show, a season, a film, an
  episode, search results, a person's titles, Collections and Home. Its items, how far down it was, the card you left
  from, and a collection's Order and Hide watched are as you left them.
  - A title you marked watched or a favourite meanwhile shows so. The page asks the server behind it only when
    something may have changed, and search results that may be out of date are searched again behind them. A library
    isn't asked again (it would mean reading all of it): R does that.
  - A big library left before all its titles came reads on from where it stopped.
  - Forward shows the page as it was too. R still loads a page again.
  - A film page and its "More like this" row no longer stay in memory after Back or after playback.
- **The library index reads less:**
  - A library that changes every day no longer means reading every title at the start. Nixie asks only for the titles
    the server saved since its last read, one request a library, and reads every title as before when that can't
    explain the change.
  - Played episodes that keep failing no longer hold back a library's change for up to a day.
  - An upgrade read that stopped is tried again after an hour, not only at the next start.
  - The reading line says "titles" while its total is only an estimate.
  - Pinned Made by Nixie collections and a library's filter strip are made with less work, and the saved index is
    smaller (about 1.8 MB less on 34,000 titles).
  - A trending list turned off is never kept, even one that was arriving as you turned it off. An outside list whose
    titles changed but not their number is picked up without a restart.
- **Signing in:**
  - **Switch user keeps a remembered sign-in.** Switching back to a Quick Connect user needs no new code, and a
    remembered user picked from the list signs in at once. Only Sign out forgets a saved sign-in.
  - **The place after Sign in again.** If the sign-in ended while you watched, the server refused where you stopped.
    Nixie now sends it once you sign in again, unless you've played or marked that title since.
  - **Restart to update stays one device.** A Nixie that opened while the last one was still closing (Restart to
    update, or a close and a quick start) signed in as a second device, which a server that lets in only known devices
    refuses. A damaged device file is repaired.
  - **An ended sign-in is said.** Watched and Favourite say why they sprang back: the sign-in ended (and how to sign in
    again), the server had a problem, or this PC's connection. The administration pages' notices say so too.
- **Errors name the right side.** A page answered by a Wi-Fi sign-in page or a proxy reads as this PC's connection, not
  as Nixie's fault. A server error that said to check this PC's connection now says the server had a problem, and that
  its owner may need to know.
- **Menus:**
  - **More options** on a show's or a season's page did nothing for an account that isn't an administrator. It shows
    now only when it has something in it.
  - Editorial: Escape on an episode's menu gives the keyboard back to that episode, not to the one up next.
  - Save as playlist no longer takes another user's public playlist of the same name for one of yours.
- **Back and R work while the Undo notice shows.** After a season or a show was marked watched, Back, R and the
  window's other keys did nothing for the notice's 10 seconds.
- **Changing the theme can't close Nixie.** Leaving Drive-in with one of its film or show pages open could end it.
- **Pages:**
  - In a 1280 x 720 window an episode's page opens at its top, with its way up (the show and the season) in view. It
    opened scrolled, with them under the top bar.
  - A film that couldn't load shows only the message and Try again. Editorial showed Play and an empty Audio list
    behind it.
  - Drive-in: an item page's board keeps its top lights below the top bar in windows under 1400 px wide.
  - **Home's rows are named in sentence case,** "Continue watching", as the rest of the app, and so are the menu's
    "Remove from Continue watching" and its Settings.
  - "With <name>" lists every show a person was in, past their first 200 episodes. It shows the first page at once,
    reads the rest behind it, and says "or more" only where some may be missing.
  - The Collections page opened from Libraries keeps trying longer, on a busy PC, to give the keyboard to its first
    tile.
  - "Nixie couldn't finish reading…" shows only once the rows it read are on the page.
- **Skipping:** a skip rule that took the place of the server's intro or credits still says "Skip intro" or "Skip
  credits" after you add, confirm or forget another rule mid-episode (it said "Skip extra"), and forgetting it brings
  the server's own back at once. Skip marks a newer Nixie saved are kept when this one saves.
- **When something goes wrong,** Nixie's log now holds the last things done in the window before a crash (keys by
  name only, never what you type), and each step of a slow close. Pictures and fades that arrive at the close no
  longer touch the closing window.
- **The basics gate.** One command, `tools\gate\run-gate.ps1`, runs every basic path off-screen in all four themes, at
  1280 x 720 and maximised, and fails the release build on any failure:
  - each sign-in method across a close, a crash and an update; Switch user, Sign out, a wrong password and a sign-in
    ended on the server;
  - two servers added, switched and removed;
  - every menu by mouse, keyboard and gamepad, each item doing only what it says;
  - every row to its last card, the top bar, the way up, search, and each item page's buttons;
  - playback and the player's controls after each interruption; Settings across a restart; minimise, offline and
    quick restarts.

  It runs against a test server of real shape: seasons of 13 and 24 episodes, long names, a cast of 48 and a library
  of 5,000. Its checks fail on 1.7.3 where 1.7.4's fixes live, and it found the fixes above for Switch user, More
  options, the Undo notice, the theme switch, a film that couldn't load and the way up at 1280 x 720.

**Verified**

- Eight streams: the four that fixed things were each reviewed as they merged, and the gate's own fixes were reviewed
  together after. Every Blocker and Major the reviews found was fixed before the build, among them Back showing one
  library's title over another's cards and the place after Sign in again sent hours late. Each fix has a test that
  fails without it.
- Back, off-screen in all four themes with every server answer held back 2.5 s: every page back within 1.2 s, with its titles, scroll and card. Fifty Backs between a
  show and an episode keep two pages in memory, not one more each time.
- The index's change read on a test Jellyfin with 25,736 films: 0.2 s in 2 requests, against 9.5 s in 28 for every
  title. The place after Sign in again and Save as playlist's check on our test servers (Jellyfin 10.11 and 12.4),
  and the trending lists through Nixie's own requests to Trakt and TMDb.
- The basics gate, its first run on a release package: 55 of 74 jobs, in 205 min on a busy PC. It found one bug,
  fixed before this build (a season page kept for Back showed an episode's old progress after playback), and five
  checks of its own that were wrong, fixed. On this package every job that failed ran again: menus, the top bar,
  playback and lifecycle passed in all four themes; Back passed 133 of 140 cells, and in the 7 others the app showed
  the page in 4 to 33 ms while the check read it slowly on a loaded PC. The rows at 2560 × 1392 didn't run (the large
  monitor kept dropping off); every other size passed.
- The release build: Core 5,724 tests passed; UI 1,846 of 1,847 in the full run, the other passed on its own;
  the backend's 571. The package's own checks: 142, none failed. Windows Defender: no threats in the folder, the
  installer or the zip.
- The upgrade, in Windows Sandbox as a standard user, right after publishing (3:13 to 3:28 AM): passed, every check. 1.7.5 installs over 1.7.4 and keeps its data; Restart to update installs quietly and opens Nixie again; and 1.7.4's own Restart to update brings 1.7.5, which says "Updated".

**For a hand check** (off-screen runs can't do these): a display at 150 % scale, Windows' text size at 125 % and 150 %
on tiles, a real right-click on cards and pages, and a precision touchpad's sideways swipe on a row.

**Known issue:** a Narrator scroll of a row (not the wheel) moves the keyboard to the page's first stop.

## 1.7.4

A basics release: what a friend found in one evening of using Nixie, and the ways in and back around it.

- **Quick Connect is remembered** with "Remember me", like a password sign-in, so the next start opens Home. Sign out
  forgets it. A saved sign-in the server no longer accepts says so: "The saved sign-in to <server> no longer works.
  Sign in again."
  - "Alice" and "alice" are one saved user, whichever way each sign-in typed the name.
  - Sign out always finishes, even when Nixie can't save its settings at that moment, and says so in one line.
  - Going back to 1.7.3 after a Quick Connect sign-in no longer stops it at its start.
- **Signing in and out, as it should be** (a sweep of the basics found these):
  - **Sign out stays signed out.** The saved password or Quick Connect sign-in is forgotten; the username is kept.
  - **Nixie signs in by itself as the last remembered account,** also with two users or two servers saved, and never
    as anyone else.
  - **A failed sign-in at start says why:** no connection, no answer within 10 seconds, or the server's refusal.
  - **A saved password the server refuses is tried once, never again by itself** (Jellyfin locks an account after a few
    refused sign-ins). The sign-in page asks for it, with the username filled in. If the server says the account can't
    sign in right now, the password is kept.
  - Picking a remembered account ticks "Remember me"; with it unticked, a sign-in isn't saved and nothing saved is lost.
  - Removing the server you're signed in to signs out first, and signing in again saves it. Removing a saved user
    forgets their name too.
  - The sign-in page opens with the username filled in.
- **A saved server's "…" menu opens on its own** (it opened the server's sign-in under it), and Remove takes the server
  off the list at once.
- **The player's controls never stay faint.** If a fade of the player's controls is cut short, they now return to full
  strength within half a second, instead of staying almost invisible but clickable. The Next episode button too.
- **Every row reaches its last card:**
  - arrows at its ends on hover;
  - the wheel, Shift+wheel, tilt wheel, touchpad swipe and drag move it. At the bottom of a page the plain wheel moves
    the row once you pause, so a fast spin doesn't slide it sideways;
  - long shows' seasons scroll;
  - cast names stay within their photo, with the whole name and role in the tooltip and for Narrator, and the keyboard
    reaches every person;
  - a page opened from Home lights its library in the top bar, not Home;
  - Editorial's genre tabs fit again when the window gets narrower.
- **Closing Nixie from Classic's or Cinematic's Home, or from an item page, no longer crashes.**

**Verified**

- Three fixes, each reviewed before it merged; every review Minor fixed at the integration. Each fix has a test that
  fails without it.
- Off-screen in all four themes, on the final build: the rows of nine kinds of page (every row of a film's, a show's and a
  season's) at 1920 x 1080 and 1280 x 720, and at 2560 x 1392 in two themes, with each input (824 of 831 checks; the
  rest in docs\KNOWN-ISSUES.md); the player's controls through every interrupt we could make (600 checks);
  Quick Connect remembered across a restart and forgotten at Sign out; a saved server's "…" by click, Enter, Space,
  gamepad A and the menu key; the Collections page in Drive-in; and a close from Home in each theme, a film's page, and
  the player page with and without mpv, each in under half a second with no crash.
- The release build ran every test (5,633 core, 1,740 UI, 569 bridge) and the package's 142 checks; Microsoft Defender
  found nothing.
- The upgrade, in Windows Sandbox as a standard user, right after publishing: 1.7.3 to 1.7.4 by the installer, 1.7.4's
  own Restart to update, and 1.7.3's Restart to update installing 1.7.4, which opens again and says "Updated".

**For a hand check** (off-screen runs can't do these): a real mouse drag on a row opening nothing, a precision
touchpad's sideways swipe, a real Shift+wheel, and a real tap on a saved server's "…".

## 1.7.3

A fix release: Made by Nixie, fewer and better.

- **Made by Nixie, fewer and better.** There were too many collections, and too generic ones:
  - Nixie no longer makes collections of directors, actors, studios, networks, decades, countries or genre pairs.
  - A library's filters keep its decades, genre mixes and countries.
  - Pinned director, actor, studio and network collections, and saved filters made with one, are removed.
  - A title counts once however many files or libraries hold it.
  - "Acclaimed, not seen yet" replaces "Highly rated, not watched": the best 20 titles you haven't watched. Titles with
    more behind their rating come first: a critics' rating, many tags, copies, outside lists. Where the server keeps
    none of these, the rating alone ranks them.
  - "Under 90 minutes" replaces "Short films": films of 60 to 90 minutes you haven't watched, best first.
  - Settings > Collections has switches for the library filters (decades, genre mixes, countries) again, and the ones
    you turned off in 1.7.2 stay off.
  - Filters you saved on "Highly rated" or "Short films" keep what they kept in 1.7.2, every title of them. A library's
    Nixie filters, and a filter saved on one, keep every title they match, not only a collection's first 20, and when
    nothing matches, the saved filter's page says so.
  - When Nixie makes no collection from your libraries, the Collections page says so in one line, and what it looks for.
  - The log says once per index how many candidates each kind of collection had, and how Acclaimed was ranked (counts
    only).
  - Going back to 1.7.2 later: its director, actor, studio and network collections come back, but the pins and saved
    filters of them that 1.7.3 removed don't. Filters saved in 1.7.3 keep 1.7.3's rules when you return, even if 1.7.2
    saved a filter meanwhile.
- **The library index:**
  - Nixie no longer reads the actors and directors of every title, so a read asks the server for about half as much.
  - A title in two libraries counts in both.
  - The reading line gives an approximate total from the first page ("200 of about 2,600 films").
  - Played episodes that didn't come are asked for again within the hour.
  - After the update, the saved index shows at once, with "Acclaimed, not seen yet", and is read again once, in the
    background, straight away, and again at the next start if that read didn't finish.
- **Errors say whose failure it is:** this PC's connection, the server (its owner may need to know), or Nixie itself.
  Something your account may not open says so too. No message asks you to do anything on the server.
- **Nixie's warnings and errors go to its own log only,** where sign-in details are masked; they also went to the
  Windows Event Log.
- **"The server", never "your server",** across the app, the README and the installer.
- **The repository's new name, `mbustos27/nixie`,** in the update check, Settings > About, the installer's links and
  the User-Agent. Copies up to 1.7.2 keep updating through GitHub's redirect.
- **Closing Nixie no longer crashes,** from the player page (with or without mpv, playing or not), from Drive-in's
  Home, or anywhere else, on a busy PC too. Since 1.6.1 it crashed just after the window went, and Windows' error
  reporting made the close take 3 to 20 seconds; it now closes at once.
- **Collections:** the keyboard lands on the first tile far more reliably, and the rows stay where they are when the
  reading line goes.
- **Drive-in:** "All of Up next (N)" counts and opens Next Up, and says "Nothing up next" when it's empty.
- **Libraries:** logo artwork on a library tile is cropped around its middle, not to its top strip.

**Verified**

- Five streams, each reviewed as it merged, and a bug hunt through a slow proxy against a test Jellyfin with 25,736
  films in 23 libraries; every Major they found was fixed before the build, with every Minor.
- Each fix has a test that fails without it. Off-screen in all four themes: the Collections page (34 checks), the
  library filters, Settings, and closing from Home and the player page (each closes cleanly in well under a second).
  The release build ran every test (5,597 core, 1,649 UI, 569 bridge) and the package's 141 checks, which now fail on
  a crash at close; Microsoft Defender found nothing.
- The upgrade, in Windows Sandbox as a standard user, right after publishing: 1.7.2 to 1.7.3 by the installer, 1.7.3's
  own Restart to update, and 1.7.2's Restart to update installing 1.7.3, which opens again and says "Updated".

**Known issue:** on a very busy PC the keyboard sometimes doesn't land on the Collections page's first tile.

## 1.7.2

A fix release: the Collections page.

- **Collections show again on a server whose saved index from 1.7.0 listed a title twice.** There 1.7.1 showed
  "Couldn't load your collections" at once, Try again kept failing, and Home had no Made by Nixie rows. Nixie now keeps
  each title once when it reads the index it saved, and a title listed twice no longer stops the genre mixes. A kind of
  collection Nixie can't make leaves out only that kind, and when Made by Nixie can't be made at all, the page still
  shows the server's collections and playlists.
- **The error card says what you can do on this PC:** "Nixie couldn't get it from <server> just now. Check this PC's
  connection, then select Try again." It said to check that the server is running.
- **The Collections page's first section is "The server's collections".**

**Verified**

- The cause, on a real server with 23 libraries: 1.7.1 failed on the index 1.7.0 had saved, and loaded once its own
  fresh read had replaced it. That read took 3 min 14 s for the titles (34,006 titles in 62 requests, none timed out).
- Each fix has a test that fails without it, the owner's symptom included; the Collections page off-screen (33 checks);
  an independent review found no Blocker or Major. The release build ran every test (5,525 core, 1,630 UI, 569 bridge)
  and the package's 134 checks (one, Nixie's exit after closing, took over 20 s once on a busy PC and passed on its
  rerun); Microsoft Defender found nothing.
- The upgrade, in Windows Sandbox as a standard user, right after publishing: 1.7.1 to 1.7.2 by the installer, 1.7.2's
  own Restart to update, and 1.7.1's Restart to update installing 1.7.2, which opens again and says "Updated".

**Known issues in 1.7.2** (being fixed in 1.7.3): a title listed in two libraries counts under the first one only (since
1.7.1); Drive-in's library tiles crop logo art to its top; Nixie's exit after closing can take long on a busy PC; and
1.7.1's own (the rows move up when the reading line goes, Drive-in's "All of Up next" count).

## 1.7.1

A fix release: Nixie's collections on a big server.

- **"Nixie is reading your libraries" no longer takes minutes.** Nixie keeps the index of your libraries it made last
  time and shows its collections from it at once, on the Collections page, on Home and in a library's presets. It reads
  your libraries again only behind them, and only when they're stale: once a day, when you press R, or when the server
  says something changed and a quick check (one title, one count) agrees, at most once an hour. Since 1.6, Nixie read
  every title and every person of every library again at each start, one page at a time: 20 minutes on a server with
  34,000 titles. The index 1.6 saved is shown too, and brought up to date behind it.
- **A first read is much quicker and shows as it goes.** Nixie asks two pages at a time, of 1,000 titles each, and only
  the first page asks the server to count. The collections appear with the first page and fill in as the rest come,
  and the reading line says how far it has got ("12,000 of 25,736 films"); a collection already on the page grows in
  place, its count too, and the keyboard stays on it. The people pass (actors and directors) comes after, asks for no
  pictures or watch data, and a refresh whose people pass fails keeps the people it had. On a test server with 25,736
  films: the first rows' titles in 0.25 s, the whole read in 3 s and the people in 5 s, where 1.7.0 took 11 s before
  showing anything.
- **Closing Nixie mid-read no longer starts it again from zero.** Every read is saved as soon as its titles are in (a
  read again keeps the people it had meanwhile); if Nixie closes before the people pass, a later start reads only the
  people. When a read last began is kept on this PC, so the once-an-hour limit holds across restarts too. A library
  change the check confirms reads the titles only. A page the server takes too long to answer makes the pages after it
  smaller, for that read and the next, instead of each one running out of time in turn.
- **Outside lists never make Nixie read your libraries:** award, franchise and trending lists are matched to the index
  Nixie has, during a first read too.
- **The log says how long each part took:** each page, each pass, the saved index read from this PC, and the
  Collections page's rows (durations and counts only).

**Verified**

- Off-screen in all four themes: the Collections page as a read comes in (33 checks), Home's arrival with no keys, and
  the keyboard matrix with both keys (2,322 checks). The release build ran every test (5,517 core, 1,630 UI, 569
  bridge) and the package's 134 checks; Microsoft Defender found nothing.
- A bug hunt through a proxy that slowed every request by 3-10 s and dropped connections, before a test Jellyfin with
  25,736 films in 23 libraries: never more than two requests in flight, a failed or stalled check left the saved index
  as it was, and killed mid-save eight times the index stayed whole. At about 3 s a request, the titles were in after
  105 s and the actors and directors after 213 s; a restart asked no library pages.
- The upgrade, in Windows Sandbox as a standard user, right after publishing: 1.7.0 to 1.7.1 by the installer, 1.7.1's
  own Restart to update, and 1.7.0's Restart to update installing 1.7.1, which opens again and says "Updated".
- Not checked on the server you use: a first read with full metadata over the internet.

**Known issues in 1.7.1** (queued for 1.7.2, with 1.7.0's)

- A first read still takes minutes on a big remote server. It now shows rows as it goes and happens once.
- The actors-and-directors pass still runs when those collections are off.
- When the reading line goes, the rows move up under the keyboard focus.
- Drive-in: Home's "All of Up next" link can count more than the cards it shows.

## 1.7.0

Discover: award winners and finer genres from Wikidata, franchise names from TMDb, and what's trending on Trakt and TMDb,
each matched to your libraries on this PC and each off until you turn it on. And an episode now shows the way up to its
show and its season.

**Discover**

- **Settings > Look up lists online.** Public lists Nixie fetches and matches to your libraries on this PC, each off
  until you turn it on, each with a "What is sent" card: a request for a public list (the same for everyone) and Nixie's
  name and version. Never your server, account, libraries or what you watch, and no picture comes from TMDb or Trakt.
  If a source says no or asks Nixie to slow down, its status line says so in plain words, and Nixie keeps the lists it
  has. Turn a source off and Nixie stops asking it at once, mid-refresh too.
- **Awards and finer genres from Wikidata.** With "Awards and genres from Wikidata" on, the Collections page gets an
  Awards row: the Best Picture winners and nominees, Palme d'Or, Golden Globe, BAFTA, César, Golden Bear and Golden Lion
  winners you have, oldest first. Heist films, slashers and time travel join their keyword collections. Each list is
  fetched once a week. The query service is a setting (query.wikidata.org, its successor query-next.wikidata.org, QLever,
  or an https address of your own), since Wikidata's service moves to a new engine by mid-2027.
- **Franchise names from TMDb.** With "Franchise and keyword names from TMDb" on, a franchise reads as TMDb names it ("The
  Mummy", from TMDb's "The Mummy Collection"), and Nixie's keyword collections ("Heists") are checked against TMDb's own
  keyword list. TMDb's public file is fetched once a week (the names barely change) and kept at most 6 months.
- **"Trending in your library"** on Home: the films and shows you already have that people are watching on Trakt right
  now and on TMDb this week, both together, best first. It shows only while one of them is on and has something of yours.
- **New rows on the Collections page:** Trending, Popular, Most anticipated, and Box office this week, each a collection
  in the list's own order. A row with nothing of yours stays hidden. A trending collection says each source's window,
  for the sources you have on: "Trakt: watched right now · TMDb: this week".
- **Trakt needs no account:** Nixie never signs you in. Nixie uses Trakt but is not endorsed or certified by Trakt.
- **TMDb trending works with Nixie's own TMDb key,** built into the release. You can enter your own TMDb token instead
  (the API Read Access Token): it's kept on this PC encrypted for your Windows account, sent only to TMDb, and used in place
  of Nixie's. Paste the short API key by mistake and Nixie says which one it needs. If TMDb ever refuses Nixie's key, the
  switch says so and Nixie stops asking until you enter your own.
- **PRIVACY.md** says what Nixie sends to each outside source, how long it keeps their lists, and how to stop and delete.
  Settings > About shows TMDB's logo beside its notice ("Nixie uses TMDB and the TMDB APIs but is not endorsed,
  certified, or otherwise approved by TMDB."), and credits Wikidata and Trakt; the README carries the notice too.

**The way up from an episode**

- **An episode shows its show and its season over its title,** in every theme and however you got there (Continue
  watching, search, Up next, a collection): "Shows › What We Do in the Shadows › Season 3". A season shows its show.
  Each is a button that opens that page, and Back brings you to the episode with the keyboard where it was. Specials read
  "Specials". The keyboard reaches them before the title's buttons (Shift+Tab from Play), and Narrator reads "Go to
  series What We Do in the Shadows" and "Go to Season 3". A long show name is shortened with "…" and shown whole in its
  tooltip; the line never wraps over the title.

**Verified**

- Off-screen in all four themes: the keyboard matrix (2,322 checks), 1.7's own scripts (the lists and the Awards row,
  Trakt and TMDb trending with their labels, the way up from an episode, in Editorial Light too), the Collections page,
  the top bar, Home's arrival, search and the contrast floor. On real Jellyfin 10.11 and 12.4 test servers: search and
  the servers' own checks.
- Each outside source against a strict stand-in of the service, and once live while it was built: TMDb's export files
  and Wikidata's queries answered, and Trakt's lists answered and refused requests without Nixie's name or with a wrong
  app ID. A privacy test runs the whole app path with two libraries and an empty one: the very same requests every
  time, none carrying anything from a library. Turning a source off mid-refresh sends nothing more.
- TMDb trending checked live with the release's own key on 2026-11-22: trending films and shows answered, and a
  request without a key was refused.
- The upgrade, in Windows Sandbox as a standard user, right after publishing: 1.6.1 to 1.7.0 by the installer, 1.7.0's
  own Restart to update, and 1.6.1's Restart to update installing 1.7.0, which opens again and says "Updated".
- Not checked live: Wikidata through QLever. Not checked by hand (they need your own server): the lists on your libraries, the way up on a show with Specials and a long name, and a gamepad on it.

**Known issues in 1.7.0** (queued for 1.7.1)

- Turning Trakt or TMDb trending off at the very moment one of its lists arrives can leave that list saved on this PC
  until it ages out (a day for Trakt, a week for TMDb) instead of deleting it at once. It isn't shown while the source
  is off.
- A weekly Wikidata refresh (or TMDb's weekly keyword file) that brings as many titles as before but different ones is
  shown only after Nixie restarts.
- In Drive-in, a window under 1,400 px wide puts the top row of an item page's lights under the top bar.

## 1.6.1

A fix release: skip rules land on the cut on every PC, Back then the same "See all" opens it again, collections with
the same tidy name stay apart everywhere, and Nixie stays one device on the server wherever it runs from.

**Skipping and the player**

- **A skip rule lands on the cut on every PC.** 1.6.0 needed a separate mpv to find the black frame or silence, which
  the download doesn't include, so most skips landed on the rule's own time. Nixie now uses the player it ships.
- **An intro that moves stays known after you take a skip back.** Undoing "Skip intro" twice, or seeking back into it,
  no longer wipes what Nixie had seen of that season, so a moving intro isn't offered at a fixed time again. A 1.5.1 mark
  whose learned time was already gone now comes along too. Settings lists such a season, and Forget clears it.
- **Forgotten intros stay forgotten.** If 1.5's learned-intros file turned up again (after going back to 1.5.1, say),
  the next start brought back intros you had forgotten in Settings. It's read once now, and never again.
- **"Skip this every episode?" comes back after a restart.** A question still open when Nixie closed was never
  asked again for that part; the next matching skip asks it now.
- **A part skipped by itself stays skipped when you add a rule mid-episode.** Saying Yes to a question, or marking a
  part with Shift+S, no longer re-arms the show's other rules: seeking back into a part Nixie skipped lets you watch it.
- **A part you mark follows Settings.** Left as Settings has it, a part marked with Shift+S follows "When a show has a
  skip rule" from then on (Settings lists it "As in Settings"); only a choice changed in the sheet is the part's own.
- **Pressing Skip never counts as a skip of your own.** A playback moment between the press and its jump could make
  Nixie take the jump for yours (a question, or an intro marked as moving).
- **A change near an episode's end stays with that episode.** A quality, audio or subtitle change made just as the
  next episode started by itself could land on the next one (another episode's track, or a restart of it); it now
  applies only to the item it was made for.
- **A default quality follows the same rules as a pick.** Settings' default quality at home or away is no longer asked
  for on an account the server won't convert video for, and when the server sends the file as it is anyway, the
  Quality menu says Original, as it does after a pick.
- **Playback stats never stall on an odd number.** A frame rate the player hadn't worked out yet left the panel saying
  "Reading the stats…"; it now shows Unknown for it and the rest as usual. The open panel also rests while Nixie is
  minimized, and its read once a second no longer puts a line a second in the playback log.

**Navigation, collections and the top bar**

- **Back, then the same place again, opens it.** "See all", Back, then the same "See all" did nothing; so did Movies,
  Shows, Back, Shows in the top bar, and the Collections tab after Back from a "See all".
- **Two collections that would read the same keep their server names everywhere,** not only on the Collections page:
  "Winter Films" and "Winter Films (4K)" read as themselves in search, on cards, on the Collection page's title and in
  "Part of the collection". Until Nixie has read your collections, a few seconds after you sign in, their
  names show as the server has them.
- **Settings > Collections > "Tidy collection names" renames the top bar's libraries at once,** not at the next start.
- **Home's and the Collections page's seasonal row and "A collection a day" follow your PC's date.** They went by UTC:
  in California the Halloween row left Home at 5 PM on October 31, and the day's collection changed in the afternoon.
- **"Save as playlist" is offered only where it can save:** not on a collection of shows only ("Unfinished series").
  Saving again after leaving the page and coming back finds the playlist you made instead of making a second one, an
  answer from the server that names no playlist is said in plain words, and the keyboard goes on to "Open" once it's saved
  (it stayed on the turned-off button, where Back did nothing).
- **The release notes start with the keyboard on Close in every theme,** the first time you open them too. In Classic
  and Drive-in the first opening started on a link in the notes.
- **The top bar gets its libraries back after the server didn't answer.** One failed read left it without favourites for
  the session, and a star on the Libraries page did nothing: the bar now tries again, fills in as soon as any page reads
  the libraries, and a star pressed meanwhile says so.
- **Libraries pinned in Nixie 1.3 are one user's favourites, not everyone's on this PC.** The first user whose server has
  them keeps them as their stars; other users and servers start from their own.
- **Every collection and playlist on a big server:** Nixie read the first 2,000 by name; it reads them all now.
- **Home no longer shows, for a moment, a Made by Nixie row you turned off** in Settings since your last visit.
- **Signing out right as Nixie finishes reading your libraries no longer leaves that read on this PC.**
- **Drive-in's library and Collection pages.** Narrator says the marquee's count with its word ("6 features"), the
  posters no longer land lower than their loading placeholders, and the letter in view takes your high contrast colours,
  not pink.
- **Presets and Save as collection.** Recently added on a playlist puts the playlist's own order back when you turn it
  off (it went to A to Z), and Save as collection never saves twice when its flyout is closed and opened mid-save.
- A few tidy names ("Marvel (4K) Collection") now read the same however often they're tidied.

**Sign-in, search and the rest**

- **One device on the server, wherever Nixie runs from.** Nixie keeps its device id in its data folder now, so a portable
  copy unzipped to a new version folder, or a USB copy that gets another drive letter, stays the same device, and a server
  that allows you only chosen devices keeps letting you in. The installed copy keeps the id 1.6.0 used, even if you tried
  the 1.6.1 zip first, so your saved sign-in carries over with nothing to do. (A portable copy started from a new folder
  shows up once more as a new device, the first time only.)
- **Two Nixie windows no longer sign each other out.** A second window on the same data folder is a device of its own on
  the server, the same one each time.
- **The player says when your sign-in ends mid-playback.** If the server stops taking your sign-in while something
  plays, it refuses Nixie's progress reports; the player now says your place isn't being saved and, when the sign-in
  has really ended, offers Sign in again. Playback goes on.
- **An ended sign-in says so in more places.** A series page's season list says your sign-in ended and offers Sign in
  again (its Try again couldn't work then), and Continue Watching's Remove, the administration pages' Save and Playback
  preferences say your sign-in ended instead of asking you to check the server. Nixie also stops reconnecting to the
  server's live updates with the ended sign-in, and a sign-in check still on its way can no longer end the new sign-in.
- **"With <name>" shows the shows they guest in.** A person found by search opens with the episodes they're credited
  on too, one card per show ("in 3 episodes"), so a guest star no longer finds nothing.
- **"/" no longer types itself into the search box it opens** (it did now and then, so a search read "/Signal"). A "/"
  you type into the box yourself is typed as before.
- **Display's Save changes only what you changed.** Libraries > Display sends the server's metadata settings only when
  you change "Date added behavior", and then with every other setting there kept as the server has it.

**Verified**

- Off-screen in all four themes: the keyboard matrix (2,322 checks), the contrast floor (4,408 labels), and the scripts
  for skipping, the player, collections, the top bar, sign-in and updates. On real Jellyfin 10.11 and 12.4 test servers:
  search (a guest star's episodes too), a playlist and a transcoded video's audio change, a quality change, and a skip
  rule learned from two episodes, snapping to the cut.
- The download itself, unzipped with no mpv anywhere: a skip rule snaps to the cut with the player it ships, and it
  refuses to install an update it was handed outside the upgrade test.
- The upgrade, in Windows Sandbox as a standard user: 1.6.0 to 1.6.1 by the installer, 1.6.1's own Restart to update,
  and 1.6.0's Restart to update installing 1.6.1, which opens again and says "Updated".
- Not checked by hand for this release (they need a real desktop or your own server): a skip rule snapping on a real
  show, the device id kept across a real upgrade, and Sign in again mid-playback on your server.

**Known issues in 1.6.1** (the first planned for 1.7, the rest queued for 1.7.1)

- An episode opened from Continue watching, search, Up next or a collection shows only the library above its title
  (for example "Shows ›"), with no link to its series or season, in every theme. Use Back, or search for the show.
  Planned for 1.7.
- When your sign-in ends mid-playback, the place and watched state of what was playing aren't saved, even after Sign in
  again.
- A skip rule that took the place of the server's "Skip intro" or "Skip credits" reads "Skip extra" for the rest of the
  episode once you add, accept or forget a rule mid-episode, and forgetting it brings the server's button back only from
  the next episode.
- A Nixie opened while its last window is still closing (Restart to update reopening it quickly, say) counts as a
  second window, a device of its own on the server, until the next start; a server that allows only chosen devices may
  refuse it that once.
- "With <name>" reads up to 200 of a person's episodes: for someone with a long-running show of their own, older guest
  roles can be left out with nothing saying so, and every guest show then reads "in N+ episodes".

## 1.6.0

Collections: your server's, your playlists and Nixie's own in one place, favourite libraries in the top bar, a Collection
page to match the set, skipping the parts a show repeats, and a quality choice with Playback stats in the player.

**Collections**

- **One Collections page** for every collection: your server's (with "6 films · 3 left"), your playlists, Made by Nixie
  by kind (each row ends in "See all"), and Saved. It's the top bar's Collections; on the Libraries page, "Collections &
  playlists" opens it at the right row, and "Made by Nixie · 48" at Nixie's.
- **Collections Nixie makes from your libraries.** Franchises (two or more films TMDb puts in one collection), decades,
  directors, actors, studios and networks, genre mixes ("Comedy · Horror"), keywords ("Heists", "Time travel"),
  countries, highly rated films you haven't watched, short films, shows you left over a month ago, and Halloween or
  Christmas in season. A franchise your server's admin already made a collection of shows once, as theirs. Nixie reads
  your libraries in the background, a page at a time (25,000 films never freeze the window), again when the server says
  they changed, when you press R, and once a day. Nothing is sent anywhere, and they stay on this PC.
- **A Nixie collection opens like any other,** with "Made by Nixie · Franchise" over its title, a line saying where it
  came from, a mosaic of its films' posters, Play, Shuffle and Favourite. Narrator says "made by Nixie".
- **Save as playlist** copies a Nixie collection to your server as a private playlist of your own, in its order (its
  films and episodes, up to 200), when you press it; nothing else is written to the server. If the server says no, Nixie
  says why in plain words.
- **"Also in your library"** under an admin's collection lists the films of that franchise you own that it leaves out.
- **Home shows Made by Nixie rows** after "New in …": "Highly rated, not watched", "Unfinished series", a seasonal row in
  season, and one more collection a day. Settings > Collections turns off each row and each kind.
- **Tidy names.** "[HUB] Marvel" reads "Marvel", "!010_Bond" reads "Bond" and "🎅 Christmas" reads "Christmas", for
  collections and libraries alike, in the top bar too. Titles that only look decorated stay ("[REC]", "#Alive", "+1"), and
  films, shows, episodes and playlists are never touched. Two that would read the same keep their server names. Settings
  > Collections > "Tidy collection names" turns it off.

**The top bar**

- **Your favourite libraries in the top bar:** Home, up to three favourites, Collections, then Libraries ▾, at every
  width. Libraries you pinned in 1.3 come first; otherwise your Movies and Shows libraries, found by what they hold (a
  "[HUB] Trending Movies" hub doesn't count), then the ones you open most. Kept for each server and user.
- **A star adds a library to the bar or takes it off,** in the Libraries ▾ menu and on the Libraries page's tiles. A
  fourth says "Up to 3 favourites in the top bar. Remove a star to add Anime." The keyboard reaches every star (Right
  from a library in the menu; Shift+F10 on a tile), and Narrator reads "Add Movies to the top bar".
- **Libraries ▾ is always a menu:** All libraries, then every library, the one you're in checked, and it takes that
  library's name while you're there ("Anime ▾"). The server's Collections and Playlists are no longer tabs.
- **The Diary is in the account menu,** with any other plugin's section; the account button wears its ring while it's
  open.

**The Collection page and the library pages**

- **A header to match the set:** the box set's backdrop (its first film's, or four posters) beside the title, faded so no
  words sit on a picture. Drive-in puts the title on a lit marquee and the backdrop on a little drive-in screen;
  Cinematic runs it under the top bar; Editorial sets the overview as a standfirst beside the films listed "01 … 06";
  Classic shows it soft behind the window.
- **A place in the set is part of the title** ("1 · Wild Canyons"), only where the order means something. The corner
  square only counts what's left to watch, "6 films" is said once, and a long film name no longer pushes Shuffle off the
  line.
- **One presets strip in every look:** All · Unwatched · Favorites · Recently added, then a library's Made by Nixie
  collections. Unwatched and Favorites light while on, a second click turns them off, All takes every filter off, and the
  toolbar's separate Unwatched switch is gone. **Save as collection** keeps the filters in use under Saved.
- **Editorial has a list view** (View > List: a magazine index of poster, year, length, rating, a line of story and how
  much is watched), kept per library. Drive-in's Libraries page opens on the lot at dusk, and titles have room under the
  top bar in Drive-in and Editorial.

**Skip the parts a show repeats**

- **Skip a part in every episode.** A network bumper before the episode, promos after the credits: in the player, Shift+S
  (or the bar's skip-parts button) marks the part you just jumped over, and Nixie offers "Skip extra" there in every
  episode of the show, the same time from the start or before the end. By default it's a Skip button, and rules are kept
  per show (on this PC, per server and user); Settings can have them skipped by themselves.
- **Nixie notices what you skip.** Skip the same part in two episodes and Nixie asks "Skip this every episode?" (Yes, Not
  now, Never for this show). Seeks one after another count as one skip; the Skip button, parts skipped by themselves and
  the chapters menu never count.
- **The skip lands on the cut:** its end moves to the nearest black frame or silence within a few seconds, read only from
  what the player already has. Seek back or forward right after a skip and the rule learns where the episode starts.
- **Settings > Playback:** "Ads and previews the server marks" (Off, Show a Skip button, Skip them by itself; chapters
  named Commercial, Ad break, Advertisement, Promo or Sponsor count too), "Learn skips from my seeks", "When a show has a
  skip rule", and a "Skip rules" list with Forget for each rule, each show, and all. 1.5.1's rule for intros that move
  (judged within a season) comes along.

**Quality and Playback stats in the player**

- **Pick the quality of what you're watching.** The new Quality button (the gear) lists Auto, Original and the bitrates
  Jellyfin offers that suit the video's size, and says what plays now ("Direct play · 1080p · 12 Mbps"). A pick picks up
  where you are and holds for that video. A server that won't convert the video for your account says so, and it plays
  on at the original quality.
- **Settings > Playback has a default quality at home and one away,** both Auto until you change them.
- **Playback stats:** I in the player (or "Show the Playback stats button" in Settings) shows how it's played and why, the
  format, resolution, frame rate, HDR, hardware decoding, dropped frames, bitrates, the buffer and the network speed,
  every second while open. Copy puts it on the clipboard for a bug report, never with your sign-in.
- **Esc closes the innermost thing first:** an open menu, then Playback stats, then Cinematic's panel, then the "Skip this
  every episode?" question (as Not now), and only then leaves full screen.

**Verified**

- Off-screen in all four themes: the keyboard matrix (2,314 checks), the contrast floor (4,408 labels), and the
  scripts for collections, the top bar, the Collection page, skipping and quality. On real Jellyfin 10.11 and 12.4 test
  servers: search, a private playlist saved from a Nixie collection, a playlist and a transcoded video's audio change, a
  quality change, and a skip rule learned from two episodes.
- **The upgrade test in Windows Sandbox passed every check** right after publishing, as a standard user: 1.5.1 to 1.6.0
  by the old flow, 1.6.0's own Restart to update, and 1.5.1's Restart to update installing 1.6.0, which opens again and
  says it updated.
- Not checked by hand for this release (they need a real desktop or your own server): a skip rule on a real show with
  extras, the Playback stats over real video, and a quality change on your server.

**Known issues in 1.6.0** (queued for 1.6.1)

- **A skip rule lands on its own time, not on the nearest cut,** unless a separate mpv is installed (WinGet's, or one
  on PATH): the package doesn't include the mpv that finds the black frame or silence.
- Two collections whose tidy names match ("Winter Films" and "Winter Films (4K)") keep their server names only on the
  Collections page; search, the Collection page and cards show both as "Winter Films".
- Libraries pinned to the top bar in 1.3 become the first favourites of every user who signs in on this PC.
- If the server's list of libraries can't be read, the top bar shows no favourites and a star says nothing.
- On a server with more than 2,000 collections or playlists, Nixie reads the first 2,000 by name.
- In Classic, the release notes opened from Settings start with the keyboard on a link in the notes rather than on Close.
- In Editorial, "Made by Nixie" on the Libraries page opens the Collections page with the keyboard on a playlist rather
  than on Nixie's first collection.
- On Drive-in's library pages the posters land a little below the placeholders that stood for them while loading.

## 1.5.1

A fix release: signing in again when the server ends your sign-in, "Skip intro" on shows whose intro moves, search for
home videos and music videos, and the rest of what 1.5.0's bug hunt found.

**Fixes**

- **A sign-in the server no longer accepts asks you to sign in again.** When the server ended Nixie's sign-in (signed out
  from its dashboard, "sign out of all devices", a new password), every page said "Check that the server is running" and
  Try again never worked. The page now says your sign-in ended, with Sign in again: a saved sign-in signs in again where
  you are, otherwise the server's sign-in page opens. The player says the same.
- **Two copies of Nixie on one PC no longer sign each other out.** An installed and a portable copy, or two Windows
  accounts signed in as the same Jellyfin user, are now devices of their own. After the update the server lists Nixie
  once more as a new device (the old entry can be removed from its Devices page); your saved sign-in carries over.
- **"Skip intro" stops guessing where a show's intro moves.** A show whose intro follows a cold open of a different length
  each episode (It's Always Sunny in Philadelphia) was offered the spot you skipped last time, sometimes at 0:00, where
  Skip skipped the cold open. Once your own skips in a season land 10 s or more apart, Nixie offers that season no
  learned spot (a show whose intro sits elsewhere in another season keeps its spot there). Settings > "Forget learned
  intros" starts over.
- **Search finds home videos and music videos,** with a Videos chip.
- **Enter on a show opens it on its Play,** so Enter, Enter plays, as on a film's page. The keyboard was on the top bar's
  Back, and the second Enter went back to the library.
- **Home's "Some of Home couldn't be loaded" notice can be read in Classic.** It sat under the top bar, its words through
  the tabs and its Try again under the search box.
- **Reset watch progress shows at once:** the progress bar goes and the menu stops offering Reset, and Undo brings them
  back.
- **"With <name>" opens on its first poster,** its posters keep their shape in very wide windows, and a person with no
  films or shows says so plainly (guest roles on single episodes aren't listed there yet).
- **A home server reached by a local name is at home again** (split DNS, a router's name such as `nas.home`, a hosts-file
  entry): 1.5.0 counted it as remote, so its plays kept the remote quality limit. A public address stays remote.
- **Libraries > Display's "Date added behavior for new content" is saved.** The page said "Saved" but never sent it.
- **Anime seasons 2 and on get their own online skip times** ("Look intros up online"): a show whose server lists a
  MyAnimeList, AniList or AniDB id looked every season up as its first.
- **Only the updater installs updates.** The installed copy also took an installer named on its command line (a switch
  kept for the release's own upgrade test), with no question; it now refuses that outside the test.

## 1.5.0

Search that puts what you typed first, updates you can watch happen, seasons that switch with their pictures, and fixes.

**Search**

- **The best match comes first.** A title you type in full, or the start of one, leads the results page as its top
  result, whatever it is: a show, a film, an episode, a collection or a person. The groups follow in the order of their
  best match, so "it's always sunny" shows the show first rather than a Movies group full of other films.
- **Search reads titles the way you type them.** Apostrophes, punctuation, accents and capitals don't matter ("its" finds
  "It's", "wall-e" finds "WALL·E", "amelie" finds "Amélie"), a leading "The" or "A" doesn't get in the way, and original
  and sort titles count too. Words in another order, or one word too many, still find the title ("night dead").
- **Weaker matches wait.** Each group shows its close matches, then "Show 12 more" (or "Show 295 weaker matches" when
  nothing in it is close) opens the rest, and "Show fewer" folds them again. A group's count is what Nixie found.
- **Chips show one kind at a time:** All, Shows, Movies, Episodes, Collections and People. The chip you pick stays when
  you come back to the results or press R, and a new search starts on All. Left and Right move between the chips.
- **People are in.** Search finds actors, and a person opens "With <name>": their films and shows, newest first.
- **An episode brings its show.** A show whose episode matches is listed with the shows, ranked by that episode.
- The suggestions under the search box are ranked the same way.

**Updates you can watch happen**

- **Nixie finds an update sooner:** when it opens, every 4 hours while it stays open, and when you come back to it after
  an hour or more away (or the PC wakes from sleep). It still asks GitHub only for the latest release, a few times a
  day at most, and waits when GitHub asks it to.
- **Every step is named as it happens,** in Settings > Updates and in the notice above the page: "Checking for updates…",
  then at once "You're up to date · checked just now", "Nixie 1.5.1 is available · 187 MB", or why it couldn't check
  (no connection, GitHub refused, asked to wait until 14:05), with Retry. Narrator hears each step once, not every
  progress tick.
- **The installed copy downloads an update in the background** as soon as it finds one (not on a metered connection),
  with a progress bar, the megabytes done of the total, the speed and the time left, and Cancel. A stopped download
  carries on from where it stopped. The download is checked against its `.sha256` and against the digest GitHub keeps
  for it; a download that doesn't match is fetched again once, then refused with a reason.
- **Restart to update:** one click closes Nixie, installs the update quietly (no administrator needed) and opens Nixie
  again on the page you were on. **Install when I close Nixie** (Settings > Updates, off by default) installs a ready
  update as you close it instead.
- **After an update, "Updated to Nixie 1.5.x · What's new"** shows the release notes in the app; their links open in
  your browser only when you click one. An update that didn't install says why, with Retry and the release page.
- **The portable (unzipped) copy** can't update itself, so it shows each new version with a link to its release page.
- Updates keep working if the project's GitHub repository is ever renamed (they follow GitHub's redirect, and only
  GitHub's).

**Fixes**

- **No more Windows "ding" on Alt shortcuts.** Alt+Enter (full screen) and other Alt keys made Windows play its error
  sound, because Nixie's window has no menu bar to answer them. Nixie now answers them itself, quietly.
- **A server with a private certificate plays.** A home or company certificate that Windows trusts signed in and browsed,
  but playback failed: the player's helper checked certificates against its own list instead of the Windows store. It
  now uses the Windows store too, like the rest of Nixie and the video stream itself.
- **Anime split into parts get no wrong skip times.** With "Look intros up online" on, a season that MyAnimeList splits
  into parts (Attack on Titan's Season 3 and Season 3 Part 2) took the first part's skip times for every episode, and
  specials took the main show's. Nixie now offers no online Skip for those rather than the wrong one.
- **mpv's own controls no longer offer "Search online" for subtitles.** It never worked (the tool it needs is not
  included), and the subtitle site's key that came with the controls is gone.
- **Chapters come back after a network blip.** If the server didn't answer as an episode started, its Chapters button
  stayed disabled until another item played. Nixie now asks again when the controls next show.
- **Changing the audio or subtitles of a transcoded video no longer counts as a second viewing.** The player told the
  server a new playback had started and never ended the first, so the server's activity log, and play counts kept by
  plugins, showed the same viewing twice. The server now hears one start and one end.
- **"Include shows I'm rewatching" in Settings** (Appearance, on by default). Up next and Continue Watching show the next
  episode of a show you're watching again, as since 1.4.1; turn it off to leave rewatches out of both.
- **N and C on Home can be turned off** (Settings > About > "Letter keys on Home"), for anyone who presses them by
  accident or uses speech input. Ctrl+Z, which undoes a removal from Continue Watching, is now on the shortcut sheet (?).
- **Reset watch progress can be undone**, like a removal from Continue Watching.
- **The Filter button's name starts with what it shows** ("Filter (2 on)"), so speech input can say it.
- **The sign-in page says why Sign in is off** ("Type a username to sign in").
- **The server's folder picker** says Refresh for an empty folder, and Select this folder waits until the folder is listed.
- **The server settings pages' Save** is on only when something changed, and says "Saved" or why it couldn't save.
- **Home's tab no longer wears a focus box at launch** or after a page change you didn't make with the keyboard. Nixie
  opened with Home both underlined and boxed before any key was pressed; the box now shows only once you use the keyboard.
- **No more address lookup at Amazon.** Playing from a server with a public address made the player's helper ask
  checkip.amazonaws.com for your public address, every time, to guess whether the server was at home. It now decides from
  the server's address alone and asks no one. A home server reached by its public name now counts as remote, as any
  public address does (its plays keep the remote quality limit).

**Seasons**

- **Episode pictures keep up with the episodes.** Pictures came from your server 2 at a time (the limit Windows gives a
  program unless it asks for more), so a season's stills filled in up to a second after its episodes. Nixie now asks for
  6 at a time, as browsers do: posters and backdrops everywhere come sooner too.
- **The seasons next to the one you're looking at have their pictures ready.** Nixie already fetched their episodes
  ahead; it now fetches their stills too, in the background, so switching to the next or previous season shows its
  pictures with its episodes (Classic, Drive-in and Cinematic; Editorial sizes its stills to the window).
- **Any season of a show switches at once.** For a show of up to 12 seasons, Nixie fetches every season's episodes
  ahead while you look (the ones either side first, then the others one at a time), so jumping from Season 1 to Season
  9 no longer waits for the server. Longer shows fetch the seasons either side, as before.
- **A season's own page opens at once.** Season N details, or another season from there, showed a blank page until the
  server sent the season itself. The page now shows the season's name, picture, seasons row and episodes straight away
  when Nixie has them, and fills in the rest as it comes.
- **Drive-in's showtimes board switches faster.** Its glowing tube numbers are now made of far fewer parts, so changing
  season no longer stalls for a moment now and then. They look exactly the same.

**Playlists**

- **Playlists of home videos and music videos play.** Their Play button was disabled, Shuffle did nothing and each card
  said Nixie couldn't open it. Play and Shuffle now play them, and a card opens the video's page.
- **A playlist plays as a playlist.** Play on a playlist that starts with an episode played that episode's whole show:
  Next and the end of the episode went on to the show's next episode instead of the playlist's next item. Play now plays
  the playlist in its own order, from the first item you haven't watched, and Shuffle plays the whole playlist in a
  random order. (Found on a real Jellyfin 12 server.)

**Verified**

- Off-screen in all four themes: the keyboard matrix (2,190 checks), the contrast floor (4,129 labels), and the search,
  update, season and Continue Watching scripts. On real Jellyfin 10.11 and 12.4 test servers: search, a playlist, and a
  transcoded video's audio change.
- Not checked by hand for this release (they need a real desktop): Space before any click in the player and then a
  mouse move, Esc inside YouTube's player, a trailer with sound, and Restart to update on a real install.

**Known issues in 1.5.0** (queued for the next fix release)

- In Classic, Home's "Some of Home couldn't be loaded" notice is drawn under the top bar, where it can't be read and its
  Try again sits under the search box.
- When the server stops accepting your sign-in (signed in again elsewhere on this PC, or signed out by an administrator),
  Nixie says to check that the server is running instead of asking you to sign in again. Account > Sign out, then sign
  in, gets you back.
- Enter on a show's card opens the show with the keyboard on the Back button, so pressing Enter again goes back.
- "With <name>" opens with the keyboard on Back, and misses people credited only on episodes (guest stars).
- A home server reached by a local name (such as `nas.home`, or a name your router resolves to your network) counts as
  remote, so its plays keep the remote quality limit.
- Reset watch progress takes effect on the server, but the screen keeps the old progress until the page reloads.
- Search doesn't find home videos or music videos (open them from their library).

## 1.4.1

Continue Watching that keeps up with what you watch, and seasons that switch at once.

**Continue Watching and Up next**

- **A show you watch again comes back.** Up next on Home and on the show's page now includes a show you are rewatching:
  the episode after the one you just watched, even though you saw it before. On Jellyfin 12, an episode you are watching
  again stays in Continue Watching with its progress (Jellyfin 12 keeps it marked watched meanwhile, and Nixie hid every
  watched item there). Marking it watched still takes it out.
- **One show, once.** Up next leaves out a show Continue Watching already has, and lists one episode per show: the one
  you were watching toward most recently.
- **Home keeps up with the player.** Home used to catch up only after R. What you just watched now moves the moment the
  player closes (to the front of Continue Watching with its new progress, or out of it and of Up next once finished),
  then Home checks with the server, so the next episode follows within a second or so. A show's and a season's page
  update their Play and Up next the same way.

**Season switching**

- **Seasons switch at once.** A season you have seen, or the ones either side of it (asked ahead while you look), shows
  without asking the server again. Clicking quickly through seasons no longer drops a click, and the last season you
  click is the one that stays.
- **Classic's and Drive-in's season buttons keep the keyboard:** Enter or Space on one leaves the keyboard on the new
  current season, and Classic's season row marks the season shown (Narrator says "current season").
- **Editorial downloads each episode still once** (it asked for every one twice).

## 1.4.0

The consistency release. The library and collections review found that the library layer under the four themes was never
finished, and that the worst faults were shared by all four; 1.4.0 finishes it once, for every theme.

**Big libraries load**

- **A library of any size opens at once.** A library was asked for whole, in one request; on a server with 25,842 movies
  the server took over 100 seconds, the app gave up, and the Movies page stayed empty (1.3.1). Now the
  first hundred titles come first and show at once, and the rest follow page by page, one request at a time, each page
  sized from how fast the server answered the last (never more than 1,000 titles). The head says how far it has got
  ("Loading… 1,200 of 25,842 movies"); Drive-in's tubes count up. Sort, Filter and the A to Z work on the titles in so far
  and are whole once every page is in. A page that keeps failing stops the rest, and the head says so ("1,200 of 25,842
  movies · the rest didn't load"); R tries again. Leaving the page stops the rest.
- **Back and R in a big library** come back to the poster you left: if its page is not in yet, the grid waits a moment for
  it, and otherwise shows at once and goes to the poster when it comes, unless you moved meanwhile.
- **Editorial's Home genre strip** reads libraries the same way (it sent the same whole-library request).

**Faster item pages**

- The season, series and episode pages ask for their lists together with the item: a season's episodes and the series'
  seasons, a series' seasons, episodes and More like this, an episode's season for Up next. Each waited for the one before.
- A series' episodes, asked twice while the first answer is on its way (Editorial's series and season pages asked again on
  every change), are one request.
- No list asks for each image's aspect ratio any more: nothing in the app reads it, and the server may open each image to
  measure it.

**Libraries**

- **Filters you can see.** Every library has a one-click Unwatched switch beside Sort and Filter, in every theme.
  - Under the toolbar, a row says what is shown ("Showing 223 of 320 movies") with a chip for each filter on; its cross
    takes that filter off, and Clear all takes them all off. Narrator hears the new count.
  - Two genres now mean either genre; a genre and a year mean both. The Filter menu's counts follow the other filters, and
    a choice that would leave nothing is greyed.
  - A filter that leaves nothing says so ("No unwatched favorite movies in Comedy") with Clear filters, instead of a blank
    grid that looked like loading. Drive-in's tubes read 0.
  - Cinematic's section tabs light only when they are exactly what is shown, and never reset your sort. Editorial's
    Unwatched and Favorites are in the toolbar (they were off-screen), its genre row shows when it scrolls on, and More
    filters opens the full Filter menu.
- **A sort that says what it does.** Dates, ratings and play count open newest, highest or most first. The button says the
  direction in words ("Date added · newest first"), the arrow beside it turns it in one click, and choosing the sort in use
  again turns it too. Under any sort but Title, the A to Z's row holds Oldest first and Newest first, so the grid never moves.
- **The A to Z in one shape.** # and A to Z in every theme, letters with no titles dimmed and skipped, at least 32 px high
  and on one row. It shows from 48 titles. The letter you are at is marked, a jump puts that letter's row at the top, and the
  row ends with where you are ("M · 171 of 320"). On the A to Z, a letter key presses that letter.
- **Libraries open on the first poster**, and Back returns to the one you left. Type a title's first letters on a poster to
  go to it.
- **R refreshes; while you're typing a title, R is a letter.** R alone refreshes a library as it does every page, keeping
  the sort, the filters and the poster. Within a second of another letter, R is part of the title ("m", "a", "r" goes to
  "Mar…"). Titles that start with R: the A to Z's R.
- **View: small, medium or large posters, or a list,** kept for each library; Cinematic also offers posters instead of stills.
- **Room for the titles.** Posters keep their shape at every window size (they were cropped at 1100 px). Cinematic's preview
  takes a third of the window at most and folds to a band as you scroll, with Sort and Filter above the grid. Editorial's
  rows run on across letters, each letter tagged on its first title, its heading folds to one line as you scroll, and its
  titles are a size larger. Drive-in's sky folds to a band as you scroll.
- **Loading looks like the page it loads,** the header and letter row in place and the posters where they will be.
- **Editorial's library keeps up with a long scroll.** Its posters have their size before their pictures arrive, a
  poster's details open only when it is in view, and after a scroll far from the poster the keyboard was on, the keyboard
  moves to a poster in view (the grid no longer stalls while it rebuilds the rows it passed).

**Collections and playlists**

- **A collection has a page of its own,** the same in every theme, drawn in that theme's type and colours: the box set's
  poster, its title, "6 films · 1979–2016 · 1 of 6 watched" with a progress bar, three lines of its overview (More shows
  the rest), **Play** or **Resume** on the first film you haven't watched, in the collection's order, **Shuffle**, and
  Watched and Favourite for the whole set. The films are in the collection's own order (the one set on your server;
  release date when none is set), each numbered; **Order** offers release date, name and date added, and **Hide watched**
  leaves the rest. No genre filter, and an A to Z only from 30 films sorted by name. A collection that is empty or does
  not load says so, with Retry.
- **A playlist opens on the same page,** as a numbered list in its own order.
- **Film pages say "Part of: Copper and Glass"** in every theme when the film is in a collection (servers from Jellyfin
  10.11); the link opens it.
- **Home no longer shows "New in Collections" or "New in Playlists".** A collection is made when its films are imported,
  so the row repeated "New in Movies".
- **The Libraries page is in your theme** (its title, margins and ground), shows what each library holds ("Movies · 320 ·
  97 unwatched"), puts Collections and Playlists in a group of their own after the media libraries, shares the tiles
  evenly between rows (no tile alone on a row), says when it cannot load your libraries (with Retry), and puts the
  keyboard on the first tile.
- **One page grid per theme:** the Libraries page, a collection, Search results and Settings put their title where the
  theme's library puts its title, with the same side margins on both sides (on the 4 px grid).

**The top bar**

- **The top bar shows every library while it has room.** Each of your libraries is a tab, in your server's order, with
  Collections and Playlists last; the bar no longer folds five or more into one "Libraries" tab at any width. When the
  window is too narrow for them all beside the search box, the last ones move into **Libraries ▾**, whose menu starts with
  All libraries; only when even Home, Libraries ▾ and the search box do not fit does the bar fold into one Sections menu.
  The folded tab is named after the library you are in ("Movies ▾"), and its menu checks it. "Add to the top bar" is gone:
  every library already is a tab. All libraries is always one click away.
- **One place is lit in the bar, always the one you chose.** A tab, a library from the menu, the search box or Settings
  stays lit on every page you open from it (a film, a season, the player), so the same film no longer lights Home, Libraries
  or nothing depending on how you got there. The search box wears the underline while its results (or an item from it)
  show, the account button a ring while Settings does. Choosing the lit tab again on its own page takes it back to its top;
  choosing a library from a menu puts the keyboard in the page, not back on the tab.
- **A film you reach from Home or the search results names its library** above its title ("Movies ›"); a click opens the
  library.
- **The top bar sits on one line.** The window's Minimize, Maximize and Close are as tall as the bar, so they line up with
  everything else; Back is a quiet arrow 16 px from the edge (a dead Back no longer sits on a darker tile), with the same
  soft hover as the tabs; the tab underline is as wide as its label, and hovering a tab shows a soft fill instead of a line;
  the spacing is even (16, 24, 24, 8). The search box is centred in the window when there is room, otherwise it sits beside
  the account; its tooltip names Ctrl+F and /. The Nixie wordmark goes Home. Cinematic's floating bar is centred, with its
  menu on the same glass; Drive-in's sparkles stay out of the bar. The bar itself is no longer a Tab stop with nothing on it.
- **Drive-in's top bar reads in Light; Cinematic's controls on artwork get a plate.** By day Drive-in's bar is the same
  light glass with dark text over Home, the libraries and a film's art as over the Libraries page (it was a mauve band with
  light text, 2 to 3.2:1); by night it is denser where a film's picture runs under it. The search box is a plate of its own
  in the bar's colours, so what you type reads over any picture (in Light, over a hero, it read 1.2 to 3.8:1), and the light
  bar stays light over dark artwork. Cinematic's slideshow controls on Home sit on a plate. Every label of the bar, the
  library toolbar and the header above the grid is measured at 4.5:1 or more over white and black artwork, in all four
  themes, Light and Dark.

**Highlights and buttons**

- **One accent, used for three things.** Pink now marks only the page's main action, where you are, and progress.
  - A watched title shows a small, dim check in the top-right corner of its card.
  - A series, season or collection with episodes or films left shows how many in a small square in the top-left corner.
    Narrator says the same number.
  - The old pink capsule, which meant both "watched" and "this many left", is gone from every theme.
- **One highlight for each meaning, in every theme.**
  - The card the keyboard is on has a two-tone ring and its buttons.
  - The mouse lifts a card or brightens it. While the keyboard is on a card, the mouse only brightens the others, so two
    cards never look selected at once.
  - Only the artwork grows when a card is selected. The title under it no longer moves or overlaps its neighbours.
  - Cinematic's stills grow by at most 8 px a side, without the pink glow. Play shows on a still the keyboard is on only
    where Enter plays it.
  - Editorial: a poster whose details are open has an accent rim and a notch instead of the focus ring. Narrator says
    "expanded" or "collapsed" only when the details open or close.
- **One set of button shapes and sizes in every theme.**
  - Every library toolbar uses the small 32 px buttons.
  - Round 44 px icon buttons everywhere, Editorial included.
  - Each row has one "See all" link at its right; the row title stays a heading.
  - Editorial's chips are 32 px. A picked genre is a plain highlight; Unwatched and Favorites show a check when on.
  - A card's buttons sit in one strip along the foot of the artwork: Play, Watched, Favorite and More.
  - Drive-in's season tubes work like tabs.
  - Delete confirmations show a trash icon, and Delete shows its focus.
  - The update notice: Download and install is the main button, Release notes a link.
  - The player's buttons respond to hover, press and focus like every other button.
  - Editorial's sunset stripe under the top bar has no pink band and no longer shows over the video.

**Up next and the player**

- **The player's controls always come back with the mouse.** On 1.3.1, after opening the player and pressing Space before
  any click, moving the mouse could stop bringing the controls back until the player was opened again. Any move of the
  mouse over the video now shows them, whatever had the keyboard, and keys work in any order with the mouse.
- **The next episode looks and reads the same everywhere:**
  - In the player, **Next episode** is the main button (Primary, 44 high) with a skip-next icon, and the countdown runs as
    a clear 3 px line along its foot; the episode's title is in its tooltip and Narrator's name. **Watch credits**,
    **Keep watching**, **Skip intro** and **Skip credits** are secondary buttons of the same height, all on one line, in
    the theme's wine instead of a stray teal, and they line up with the bar's own edge in every theme (they overhung
    Editorial's bar by 16 px and Cinematic's by 64).
  - **One label, "Up next"**, on every Home, the episode pages and Drive-in's sign (it said Next Up, Next up and Coming
    up), and one episode code: Drive-in's tubes say "S1 E03" (they said "S1·E03").
  - **Home's next-up item opens its episode in every theme** (Drive-in's sign and Editorial's list played it, Classic and
    Cinematic opened it); its page's Play is one more Enter. Editorial's list lost the play mark that was not a button.
  - **The season page marks the episode its Play starts "Up next"** in every theme (Drive-in's showtimes said NEXT).
- **Chapters in every theme:** the player's bar has a Chapters menu (the chapters with their times, the one playing
  checked; a click goes there), disabled and saying so when the item has none. Editorial no longer promises a paused
  side column it never had.
- **Cinematic's player:** the bar's Audio and subtitles button opens the player panel's own Audio and subtitles part (one
  place for the job), and the window's glass island no longer floats over the video.
- **Home videos and music videos play** in Nixie's player, alone like a film (they could only say "can't play here").

**The keyboard**

- **A film or an episode page opens with the keyboard on Play** in every theme (it was on the top bar's Back); Back and
  Forward still put it back where it was.
- **In the player,** Tab reaches the prompts first while they show, then runs left to right; after the player, the
  keyboard is back on the page's Play in every theme (Drive-in left it nowhere). With F1's shortcut sheet open over the
  player, the player's keys no longer act under it.
- **R keeps your place, and only once.** Holding R or F5 refreshes the page once (it reloaded on every auto-repeat), a
  second R while the page is still loading joins the first, and the keyboard goes back to the button it was on (Trailer,
  not Play) or the card it was on (not a card out of view). On a slow server, if you move first (a key, a click, the wheel,
  the search box), the refresh leaves the keyboard where you put it. R on a closed list box (Audio, Subtitles) picks the
  entry starting with R instead of refreshing; F5 and Ctrl+R still refresh there.
- **Ctrl+F has one owner,** the window's shortcuts: like every shortcut it does nothing while you type in a box.

**Fixes from the first bug hunt**

- **The trailer theatre keeps the keyboard.** While a trailer plays, Tab and Shift+Tab stay inside it, Esc and Back always
  close it, and every other shortcut (Ctrl+F, /, R, F1, Alt+Home, Ctrl+,) and a page's own keys (Home's N and C, Ctrl+Z)
  do nothing. Before, Ctrl+F moved the keyboard into the search box under the dim, and Esc then no longer closed it.
  A click on the dim's top band closes it too: that band was still the window's title bar, and a click there dragged the
  window (a double click maximized it).
- **After "Choose a look", the old Home lets go.** Classic's, Cinematic's and Editorial's Home listen to the page's data
  only while shown, as Drive-in's did: the Home you left could close the new one's "Removed from Continue Watching ·
  Undo" under your pointer.
- **Update checks survive a clock change.** When GitHub asks Nixie to wait, the wait is kept for a day at most, a wait
  that a clock set back put days ahead counts as over, and Check now says which day ("wait until tomorrow at 09:00").

**Fixes from the second bug hunt**

- **No crash on Back to a collection.** Back from a film to its collection, with that film past the first in the grid,
  could close Nixie ("Layout cycle detected" as the page came back). The page now puts the keyboard on the card once its
  grid is drawn, and a failure in work the window had queued is logged instead of closing the app.
- **A page never takes the keyboard back from you.** If you move while a collection, a library, the Libraries page or a
  film is loading (Ctrl+F and a few letters, a click, the wheel), the page leaves the keyboard where you put it when it
  comes in. Before, a slow collection moved it from the search box to Play, and the next letter you typed refreshed the
  page.
- **A collection keeps its Order and Hide watched** across R and Back, as a library keeps its sort and filters.
- **R works again at once** when the place it would put back is not there (the keyboard on the top bar, a film watched on
  another device): it no longer ignored every R for six seconds.

**Trailers**

- **YouTube trailers play again.** Every YouTube trailer showed YouTube's "Video player configuration error" (Error 153)
  in the theatre: YouTube now plays an embedded video only for a player it can identify, and the theatre gave it none. The
  trailer now plays inside a small page of Nixie's own (answered by the app itself, nothing downloaded), which tells YouTube
  who is playing it, the way YouTube asks apps to.
- **Nixie's own message when YouTube won't play one.** If its owner allows it only on YouTube, it was removed, YouTube
  refuses the player, or nothing at all happens for about 20 seconds (an ad that plays first is left to play), the theatre
  says "This trailer can't play in Nixie" and why, with Watch on YouTube and Close (the keyboard on Close). Narrator reads
  it.
- **The keyboard stays where you put it in the theatre.** Once you Tab or click into the video, the page finishing its load
  no longer moves the keyboard back to Close (a Space meant for the player closed the theatre), and a held Enter that
  closed it no longer opens it again from Trailer.
- **The theatre keeps nothing.** Its web view is private: YouTube's cookies and stored data end when it closes.
- **No browser unless you choose it.** The Trailer button never opens the browser by itself any more: a trailer on
  another site opens the theatre with the same message and an Open in browser button naming the site ("It's on
  vimeo.com, which Nixie can't play"). The browser opens only from that button, or from a link you click inside
  YouTube's player. A held Enter on Trailer opens the theatre once (it used to press Close and open it again).

**Verified, and the known limits**

- The release build runs every test of both suites, the libmpv tests included (they were skipped), and stops if any test
  did not run.

- Every theme runs the keyboard matrix, the streams' harness scripts and the review's measurements as checks
  (`then-140-checks.ps1`): the top bar on one line, the loading placeholders where the cards land, every library's items
  opening, the focus named after every navigation, Narrator's names carrying the numbers on screen, the empty states, and
  in the player no prompt over the time or the seek bar and its labels at 4.5:1.
- Editorial has no list view (View offers its poster sizes only).
- Drive-in's chapter bulbs on the console come later; its Chapters menu is in the bar.
- Three checks are by hand, not off-screen: open the player and press Space before any click, then move the mouse (the
  controls must come back); Esc inside YouTube's own player in the trailer theatre; and one real trailer plays in the
  theatre, with sound.

## 1.3.1

- **Trailers play in Nixie.** The Trailer button no longer sends you to the browser.
  - A **YouTube trailer** plays in a **theatre window** over the page: the page dims, the trailer plays at about 60 % of
    the window's width with its title and Close. Esc, Close or a click on the dimmed page close it, and the keyboard goes
    back to the Trailer button. It uses YouTube's privacy-enhanced player (youtube-nocookie.com) in a locked-down web view
    that may load nothing else; "Watch on YouTube" and any other link open in your browser.
  - A **trailer file on your server** plays in Nixie's player, like any video, and comes first when there are both.
  - Other trailer links still open in the browser.
- **Drive-in's theatre is a little drive-in:** a small outdoor screen on two posts under a bulb-lit marquee reading
  NOW SHOWING and the title, the dusk sky and the striped sun around it, and two cars with their speaker posts in front.
  Cinematic and Editorial frame the trailer in their own glass; Classic in the shared glass frame.
- **R refreshes the page** (F5 and Ctrl+R too): Home, a library, a See all grid, an item, series or season page, search
  results and the Diary load again from your server, in place: the card the keyboard was on keeps it, and Narrator says
  "Refreshed". Not while you type in a box, in a dialog or menu, or in the player; Settings has nothing to refresh.
- **Update checks are now on by default** (Settings > Check for updates to turn them off); Nixie checks each time it
  opens, and **Check now** asks at once. When a newer version is out, a notice above the page says so in every layout,
  on one row with Download and install, Release notes and Dismiss; nothing is downloaded until you click. Nothing is
  sent but the request for the latest release. If you had turned the check on before and then off, it stays off.
- **F1 closes the shortcut sheet too.** F1 and ? open the list of keyboard shortcuts; pressed again while it is open, they
  close it, and the keyboard goes back where it was. Esc and Close still close it.
- **Keyboard controls are the same in every theme, playing or paused.** The player's keys go through one router that takes
  each key before whatever control has the focus, so they work at once after you use the mouse: after a click on Play,
  Pause, the seek bar, the volume or the video, and right after unpausing, without waiting for the controls to hide.
  - Space always plays and pauses; Enter presses the button the keyboard is on. After the volume, speed or audio and
    subtitles menu closed, Space no longer opens it again, and with Full screen focused it no longer leaves full screen.
  - The player's buttons and the seek bar no longer keep the keyboard after a click (Tab still reaches each one).
  - In Cinematic's player tabs the arrows move between the tabs, and Esc closes its panel even after a click opened it.
  - A held Space, M, F or Shift+N does its job once; held arrows still seek and change the volume.
- **Double click:** a double click on the video goes full screen (or back) and keeps playing or paused as it was, also on
  the dark fade at the top and bottom of the video; a double click on a control never goes full screen.
- **Editorial's library:** the arrows go along the library (Right from a letter's last title no longer skips the next
  one), and Page Up and Page Down move a page of rows, as in the other themes.
- **Fixes from the library and collections review:**
  - **Playlists open.** A click or Enter on a playlist did nothing; it now opens with its items in the playlist's own
    order (the Sort button says "Playlist order" until you pick another sort).
  - **Cinematic's library preview shows the title you are on:** the still under the pointer, else the one the keyboard
    is on, else the first in view, and it follows every sort, filter and scroll. Its Play no longer plays a film the
    grid has moved past or filtered out, and with nothing left to show it goes. The place line and the A to Z mark
    follow the first title in view.
  - **Names sort the way Jellyfin files them:** "The Matrix" sorts and jumps under M, in every layout.
  - **Drive-in's player:** the Skip and Next prompts sit above the nixie console, no longer over the time left or the
    seek bar's end.
  - **Narrator:** the next-episode countdown names the button that stops it ("Keep watching", "Watch credits"), and
    Editorial's Sort button's name starts with the words it shows ("A to Z").

## 1.3.0

Nixie now has **four layouts to choose from**: not new colours on the same pages, but Home, the series and season pages,
the movie and episode pages, Library, the player's controls and the sign-in screen laid out anew for each.

- **Four layout themes.**
  - **Drive-in** (the default for new installs): a drive-in at dusk, drawn in vector shapes: a banded sky, the striped sun,
    hills, 1950s cars and a motel sign.
    - **Home:** the featured title on the **outdoor screen**, Resume focused as you arrive and the time left in
      **nixie tubes**; the motel sign's neon **Now showing** and the **Coming up** board of your next episodes, one
      button each; **marquee** row headers.
    - **Series and seasons:** the title and actions on a marquee board over the backdrop, the **SHOWTIMES** board of the
      whole season (Enter plays an episode) and the seasons as **nixie tubes**, the one shown lit. Films and episodes
      sit under the same board, Play with the time left in tubes.
    - **Library:** a **letter board** with the library's name on a marquee, its count in tubes and the A to Z as letter
      tiles (letters no title starts with stay dimmed).
    - **The player:** the bottom bar is a **nixie console** over the video (elapsed, remaining and the volume in tubes,
      the seek bar a lit neon tube), and the top bar shows when the film ends.
    - **Sign-in:** the form on the screen of a drive-in **lot**.
    - **Compact Home** (below) folds the scene into a short strip.
  - **Cinematic:** the artwork first, as in a cinema: dark around the pictures in Light too, with the top
    bar a **floating glass island**.
    - **Home:** one title **fills the window** under the island (its art, title, facts and Resume with the time left), a
      thumbnail pager, and the **Up next** shelf (Continue Watching, then Next Up) over the foot of the art; the
      libraries' "New in" shelves follow.
    - **16:9 stills everywhere,** with the title's art on each and a **focus zoom** with a neon rim (no zoom with reduced
      motion).
    - **Series, seasons, films and episodes** on one **full-bleed** stage: the series with season tabs and its episodes
      as a shelf of stills under the actions.
    - **Library:** the focused title fills a **preview stage** with its own Play; the library's sections (All,
      Unwatched, Favorites, Recently added) are tabs, with the A–Z jump on the grid's header line.
    - **The player:** a **tabs panel** drops from the top bar (Info, Episodes, Chapters, Audio and subtitles).
    - **Sign-in:** a dusk scene drawn around the form: the road, a saguaro and the sky.
  - **Editorial:** a magazine for a big library: big type, a smaller hero and more titles per screen,
    with a sunset rule along the foot of the top bar.
    - **Home** pairs a hero tile ("Tonight": what you watched last, with Resume) with a numbered **Up next** list (in
      progress, then next episodes, each one click), then a big-type **genre strip** that picks the shelf below it.
    - **Details in place:** a poster opens its details under its row (Down goes in, Up and Esc come back); "Full
      details" in its menu opens the item's page.
    - **Series and seasons:** a **Seasons panel** with each season's progress ("2 of 8 watched", "New"), and the whole
      season as a **grid of stills with synopses**, four across at 1920 px, with Hide watched.
    - **Library:** the library's name in big type, **genre chips** with counts, Unwatched and Favorites chips, and the
      grid in **letter sections** with the A–Z jump on the section bar.
    - **The player:** its two bars in the page's margins over the night scrims.
  - **Classic:** the 1.2 layout, exactly as it was.

  Search results, people, collections, Diary, Settings, the server administration, dialogs and menus are the same in
  every theme, and so are the desert-sunset colours, Dark, Light, Solid mode and high contrast.
- **Switch at any time, without a restart.** The page you are on comes back in the new layout with your place kept (the
  item that had focus and each row's position) and the top bar as it was, search text included. Back still goes where it
  went: the pages behind take the new layout as you reach them. The change fades across in a fifth of a second (at once
  with reduced motion), and Narrator says "Theme changed to <name>".
- **Settings > Appearance** shows the four themes as small previews, with the chosen theme's own options below them.
  After the first sign-in, a one-time **"Choose a look"** step offers the same previews.
- **Upgrades start on Classic**, so nothing moves under you until you choose; **new installs start on Drive-in**.
- **Compact Home** (Drive-in, in Settings > Appearance) folds Home's drive-in scene into a short strip, for more rows on
  the first screen.

## 1.2.0

Seaglass is now **Nixie**, after the 1950s nixie tube, whose digits glow neon orange-pink. The GitHub repository keeps
its name (`fluentfin-mpv`).

- **The new name.** The app is `Nixie.exe` (the launcher at the top of the folder, and `app\Nixie.exe`). Release files
  are `Nixie-1.2.0-win-x64.zip`, `.msi`, `-sources.zip` and `.txt`. The window and title bar, About, the Start menu
  shortcut, Settings > Apps (publisher Nixie) and the installer say Nixie.
- **Updating from Seaglass or FluentFin MPV.** Installing the `.msi` replaces an installed Seaglass or FluentFin MPV
  (same upgrade code), into `%LOCALAPPDATA%\Programs\Nixie`; the old Start menu entry goes, so pin Nixie to the taskbar
  again if you had pinned the old app. Seaglass 1.1.x's own "Download and install" finds this release too: it also
  carries the installer as `Seaglass-1.2.0-win-x64.msi`.
- **Your data comes along.** The first start copies `%LOCALAPPDATA%\Seaglass` (or `%LOCALAPPDATA%\FluentFinMpv` when
  Seaglass holds no settings) to `%LOCALAPPDATA%\Nixie` and leaves the old folder as it was: saved servers and
  sign-ins, settings, the journal (a consistent copy even while the old app runs) and the mpv backend's configuration;
  old logs and downloaded updates are left behind. If the copy fails, Nixie says so, uses the old folder for that
  session and tries again at the next start.
- **The server sees Nixie, on the same device.** A saved sign-in is your user name and a password protected for your
  Windows account (no access token is saved), and the app signs in again with them at every start. The copied
  `LocalSettings.json` keeps the key that password needs, so it still works, and nobody has to type it again. The sign-in
  and the mpv backend send the client name Nixie with this PC's device id, the same one Seaglass sent: the server sees the
  same device sign in as Nixie and gives it a new token. What the server keeps per user, such as Continue Watching and
  played state, is untouched.
- **A new icon:** a nixie tube whose glowing digit is a play triangle, hot pink to orange on deep maroon, drawn from
  vector shapes (`tools\icon\make-icon.ps1`) for every size from 16 to 256 px. The installer's pictures match.
- **For scripts:** the environment variables are `NIXIE_THEME`, `NIXIE_FULLSCREEN` and `NIXIE_TESTS_ON_DESKTOP`; the
  `SEAGLASS_*` names still work. The design notes moved to `docs\design\DESIGN.md` and `DESIGN-RESEARCH.md`.
- **A top bar instead of the side rail.** Home, your libraries (each its own tab while they fit, else in a Libraries
  menu), Diary and the libraries you add to the top bar are tabs in the window's one bar, with search and the Account
  menu beside them. The tab you are on is underlined; Left and Right move between tabs, and a narrow window folds the
  tabs into one menu and search into a button. Settings is in the Account menu (and Ctrl+,). Home and the item pages run
  their artwork up under the bar, which darkens to keep its text readable. The server administration and the Playback
  reports page have their sections as tabs along the top too: no side pane is left anywhere.
- **The desert-sunset look.** Deep plum glass with a hot-pink accent in the dark theme, pale peach glass with crimson in
  the light one. Sign-in, the server page and empty or failed pages sit on a dusk scene (a striped sun over desert
  hills, which moves for 20 seconds and then rests); the rest of the app has a strip of hills at the bottom. The app's
  name glows like a nixie tube on the sign-in card and stands in the top bar. Solid mode and high contrast still have no
  glass and no motion.
- **One set of buttons.** Every button is one of six kinds (Primary, Secondary, Subtle, Destructive, Link and Tab) in
  two sizes, 44 and 32 px, with 8 px corners and the same hover, pressed, focus and disabled looks everywhere. A
  destructive confirmation draws its confirm in the danger colour and keeps Cancel the default.
- **Sign-in and server pages.** Errors are said on the page in plain words (a wrong password, a server that is off, an
  HTTPS certificate problem), with progress while the app waits. The server page's button says Connect; Quick Connect
  says when its code expires or was refused; "Change" waits while you sign in. Narrator hears each state.
- **Empty and failed pages** say what happened and what to do, with Try again or Refresh, and Narrator hears them.
- **Home.**
  - **Continue Watching stays clean:** "Remove from Continue Watching" in a card's menu takes it out at once, with Undo
    (and Ctrl+Z) for a few seconds; Settings > Appearance can hide items not played for 30, 60 or 90 days (on this PC only).
  - The hero features what is new to you (the latest unwatched items, then Next Up), not what Continue Watching already
    shows, edge to edge under the top bar.
  - N goes to the Next Up row and C to Continue Watching; a row's arrows, shown when it has more than fits, are
    larger and at full strength.
- **Libraries.** One scrolling grid instead of pages. The bar says the sort ("Sort: Name"); the Sort menu also holds
  Ascending and Descending. Filter is lists of check boxes with counts (genres, years, ratings, tags) and says how many
  are on; an A–Z jump goes to a letter; Back from an item returns to its card. The Libraries page has tiles that fill the
  row with the name under the art.
- **Item pages and cards.**
  - Buttons are named for what they act on ("Mark Inception as watched"), Play says what it plays ("Resume S1 E4",
    "Play from start"), and "Your rating" sits in the action row.
  - Watched and Favourite show the server's state everywhere and stay in step; marking a whole series or season
    watched offers Undo. The "…" menu on an item page leaves out Watched and Favourite, which are the buttons beside it.
  - Episode numbers are written one way everywhere, "S1 E4" (and "S2 E5–E6" for a double episode): cards, rows, the
    hero, Continue Watching, the player.
  - Audio and subtitle choices are plain words ("English (5.1)", "Spanish (Forced)").
  - The series page lists the episodes with a season picker, and a link opens the season's own page.
- **Search.** The arrows only move through the suggestions; Enter opens a results page grouped by type.
- **The player** (Nixie's controls).
  - **Previous and Next** buttons, **speed** from 0.5× to 2× ([ and ], Backspace for normal), and **subtitle delay**
    (Z and X).
  - Near the end, a **Next episode** countdown with "Watch credits" and "Keep watching"; turning auto-play off in
    Settings stops it. Leaving with Next 10 seconds into the credits still counts the episode as watched.
  - Trickplay thumbnails over the seek bar; one Audio and subtitles panel; the timecode easier to read.
  - **Esc only leaves full screen** (it never stops the video); a click pauses at once; Alt+Enter toggles full screen.
  - **Between episodes** the volume you set carries over, and the next episode keeps your audio and subtitle choice.
- **Server administration** asks before anything that cannot be undone, by name: Restart and Shut down, deleting a
  library, a user, a user's password, an image, a subtitle or a segment. Add library creates one, Scan all libraries
  scans, Edit metadata's Revert puts back what was loaded and Save sends only what changed.
- **Smaller things.** Jellyseerr's address can be changed once connected; "Show more" on an overview tells Narrator
  whether the text is open; a card focused by Narrator stays the card it is on (it could jump to the row's remembered
  card, so its menu acted on another item); the Windows Media Player bar says what each button does and stops playback
  here only after you pick another device to play on.

## 1.1.3

- **Copy Download URL is gone: it put your access token on the clipboard.** The link it copied carried your Jellyfin
  sign-in token, so anything that could read the clipboard (or Windows' clipboard history) could use your account. If you
  ever pasted one somewhere, sign out of Seaglass and sign in again: signing out ends that token on the server.
- **Delete asks first.** Delete in an item's menu now opens a question that names the item (a season's says Season), with
  Cancel as the default, so Enter or Escape keeps everything. Removing a server or a saved sign-in in Settings asks the
  same way, naming the server or the user.
- **Item menus only offer what works.** Play all from here, Shuffle, Add to playlist, Add to collection and Play On did
  nothing and are gone. Edit metadata, Edit images, Identify and Refresh metadata show only for server administrators
  (Edit subtitles also for users allowed to manage subtitles), as in Jellyfin's web app. A poster whose menu would be
  empty has no More button.
- **A simpler rail and tidier Settings.**
  - **Rail:** only places to go: Home, Libraries, Diary and Settings, and Settings is marked while it is open.
    Contribute moved to Settings > About; Jellyseerr, which showed for everyone, moved to Settings > Integrations.
  - **Settings:** every group has a title, in the order you need them: Appearance, Playback, Audio and subtitles,
    Servers and accounts, Integrations, Advanced and About.
  - **About:** the version and the licence, Check for updates, Keyboard shortcuts, Report a problem and Contribute.
  - The player list shows only when there is more than one player to choose, and "Play the next episode automatically"
    only for Windows Media Player, the one player that follows it.
- **Season pages and libraries, by keyboard and Narrator.**
  - **Episodes:** each episode is one Tab stop (it was five buttons). Up/Down/Home/End move between episodes, Enter
    plays, and the Menu key or Shift+F10 opens its menu (Episode details, favourite and the rest). Narrator reads
    "S1E4 Title, watched" and "4 of 8".
  - **Library and See all grids:** one Tab stop that comes back to the card you left; the arrows in all four
    directions, Home/End and PageUp/PageDown. Narrator says each card's place in the whole library ("12 of 320"), not in
    its page of 100.
  - **Leaving with Up and Down** goes to what is above or below on the page: Up from the first row reaches the hero again,
    and a See all grid no longer sends the focus to the title bar.
  - Narrator no longer says "100% watched" for an episode that is not finished.
- **Full screen without flashes.** Going in and out of full screen (with Seaglass's player controls) now shows black for
  a moment (about 40-90 ms) instead of whatever is behind the window, which in a dark room was a bright flash of the
  desktop.
  - Leaving the player from full screen no longer hides the window first.
  - Going back to a window no longer shows a stale, smaller picture for a frame.
  - Holding F or Esc no longer flips full screen over and over or leaves the player.
  - Subtitles move to their new place with the switch, not just after it.
  - A double click to go full screen no longer pauses and unpauses playback.
  - `SEAGLASS_FULLSCREEN=cloak` brings back 1.1.2's way to compare, `none` turns the hiding off.
- **A smoother volume bar.** With the wheel, the bar glides on from where it is instead of emptying and refilling on
  every notch, and a smooth wheel or touchpad that turns back no longer spends its first part undoing the other way.
- **One glass for menus, tooltips and dialogs.** Menus, context menus, flyouts, tooltips, the player's audio, volume and
  subtitle menus, and every dialog share the same glass, 12 px corners, light edge and text colour; opaque in Solid
  mode, system colours in high contrast. Menus no longer stack two blurs, a dialog draws its glass once, short dialogs
  (a sign-in error, a yes/no question) keep a readable width, and long dialog titles wrap.
- **Progress you can see on any poster.** Progress bars on posters and episode thumbnails sit on a dark track that runs
  the bar's whole height, in the light aqua in both themes; before, the bar sat on the artwork itself and could vanish on
  a poster of about its own lightness. The watched mark on episode thumbnails is the same aqua with a dark check.
- **Accent details:** links and secondary accent text use Seaglass's aqua instead of Windows' accent colour, and in high
  contrast the Home hero's text takes the system text colour (it disappeared on the light contrast themes).

## 1.1.2

- **A cleaner, glassier Seaglass.**
  - **Glass:** clean neutral glass everywhere, with a sea-glass aqua accent. A floating glass navigation rail, the hero's text on glass, and page sections, Settings and Diary on glass panels with a thin lit edge and a soft shadow.
  - **Backdrop:** the current title's artwork becomes a smooth, dark colour field behind the window, tinted only faintly by the title.
  - **Posters:** soft rounded corners, plain titles underneath.
  - **Motion:** in Full glass mode, a light that follows the pointer over panels and posters, and pages that settle in.
  - **Light theme:** a new light glass theme.
  - Solid mode and high contrast stay fully opaque.
- **A bigger volume indicator:** changing the volume with the wheel or the keys shows a larger, animated glass slider that fills smoothly, shows Muted, and is read by Narrator.
- **Smoother full screen:** going in and out of full screen no longer shows half-drawn frames. The window is hidden for a moment while it resizes, and comes back to exactly its old size and place.
- **Skip intro more often, without server admin:**
  - **Chapters:** the file's chapters (Intro, Opening, OP, Recap, Credits, Ending…) give Skip buttons when the server has none.
  - **Learned intros:** after you skip an intro by hand once, Seaglass offers it on the rest of the season (saved on this PC; Settings can forget them).
  - **Online lookups (opt-in):** Settings > Look up intros online asks TheIntroDB, and AniSkip for anime. It sends only the show's public ID, season, episode and length, for the episode playing; results are kept in memory for the session only.

- **A friendlier installer.** The MSI now opens a welcome page (Install / Cancel; nothing to accept, it says where the
  GPL licence and the source are), shows progress, and ends with "Launch Seaglass" ticked. Seaglass-style pictures,
  and Settings > Apps shows the publisher, the version, the icon, the website, help and update links. Every program in
  the package (Seaglass.exe, the launcher, the backend) has company, product, description and copyright in
  Properties > Details. There is still no code signing: SmartScreen says "Unknown publisher".
- **Fewer antivirus false alarms.** The backend's PyInstaller bootloader is compiled from source (MinGW-w64 gcc)
  instead of using the prebuilt one, and the build checks that nothing is UPX-packed.
- **Check for updates (off by default).** Settings > Check for updates: once a day Seaglass asks GitHub's Releases
  whether a newer version exists (nothing else is sent) and shows a quiet bar with Download and install (the MSI and its
  checksum, verified) and Release notes; a portable copy opens the release page instead.
- **An upgrade test** (`tools\release\upgrade-test.ps1`): installs the published MSI, runs the new one over it and checks
  the result; it refuses to run where Seaglass is already installed.
- **Rows scroll by axis, not by mode.** The mouse wheel always scrolls the page, even over a row; the tilt wheel,
  Shift+wheel and a sideways swipe move the row. Every row (Continue Watching, Next Up, Recently Added, Seasons, More Like
  This, Cast) is one control with always-visible arrows, a peek of the next card and a **See all** that opens the row as a
  grid.
- **Keyboard and gamepad, TV style:** one Tab stop per row (it returns to the card you left), Left/Right, Home/End along
  the row, Up/Down between rows, a focused card kept clear of the edges. A card is one Tab stop; Play, Watched and
  Favorite are in its menu (Menu key or Shift+F10). The hero's dots are one control with arrow keys, and a visible pause.
- **Narrator:** each row is a named list with "n of m" cards under a heading.
- Fixed: Tab never reached the later Recently Added rows on Home or the later episodes of a season.

## 1.1.1

- **Mouse back and forward.** Mouse buttons 4 and 5, Alt+Left/Right and the keyboard's Back/Forward keys go back and
  forward between pages, like a browser. Forward never starts playback again.
- **Keyboard shortcuts everywhere**, listed on a new shortcut sheet (**?** or **F1**, also in Settings and the player):
  - **Pages:** Ctrl+F, Ctrl+E or / search; Alt+Home Home; Ctrl+, Settings.
  - **Player:**
    - Space/K play-pause; ←/→ 5 s; J/L or Ctrl+←/→ 10 s, matching the on-screen buttons; Shift+←/→ 30 s.
    - 0–9 jump to a tenth; Home start; S skip; Shift+N/P next/previous.
    - ↑/↓ volume; M mute; C subtitles on/off; V next subtitle; B next audio track; F or F11 full screen; Esc leave.
  - No shortcut fires while you type. `docs\SHORTCUTS.md` has the full map.
- **Subtitle text size**: a Text size slider (50–200 %) in the player's subtitles menu, applied while you drag and
  remembered for every video.
- **Rounded rectangles** instead of oblong pill shapes for buttons, chips and the search box; round icon buttons stay
  round.
- **A smaller install**: the release leaves out .NET desktop pieces Seaglass never uses (Windows Forms, Visual Basic,
  WPF themes) and two unused backend modules: 759 files instead of 789.

## 1.1.0

FluentFin MPV is now **Seaglass**, with a new glassy look inspired by the Apple TV app (`docs\design\DESIGN.md`, then `SEAGLASS.md`;
the research behind it: `docs\design\DESIGN-RESEARCH.md`).

- **Glass.** The navigation rail, title bar, search, menus, dialogs, the hero's text, page sections and Settings sit on
  frosted glass with a lit edge; the current page's artwork, softened, tints the whole window and drifts slowly. Posters
  and artwork stay solid. Settings > Appearance > Glass: Automatic (follows Windows' transparency, animation and
  high-contrast settings), Full, Reduced (no motion) or Solid (no translucency). The accent is sea-glass aqua.
- **Home** opens on a hero of up to five items (Continue Watching first) with Resume and More info; it moves on every
  7 s (not while you point at it, and not with animations off), and never autoplays trailers. Rows have new cards that
  lift (and, in Full, tilt toward the pointer with a soft sheen); artwork fades in over a blurred placeholder
  (BlurHash) and is decoded at display size.
- **Item pages** (movie, series, season, episode): a full-width backdrop with the title's logo, a row of chips (year,
  rating, score, runtime, resolution, HDR, audio), Play as the one highlighted action, the journal as one glass card,
  cast, episode cards, season pills and Up next.
- **The player's own controls**: on a dark gradient (no blur over the video), a round play/pause, ±10/30 s, a thin
  seek bar with the time under the pointer, Skip intro/credits and Next as pills, auto-hiding after 3 s.
- **Contribute** opens this project's repository (it opened upstream FluentFin's).

- **The new name.** The app is `Seaglass.exe` (the launcher at the top of the folder, and `app\Seaglass.exe`). Release
  files are `Seaglass-1.1.0-win-x64.zip`, `.msi`, `-sources.zip` and `.txt`. The window and title bar, About, the dashboard,
  the Start menu shortcut and the installer say Seaglass. Installing the `.msi` replaces an installed FluentFin MPV (same
  upgrade code), into `%LOCALAPPDATA%\Programs\Seaglass`. The C# namespaces, project files and folders stay `FluentFin.*`
  so upstream FluentFin merges keep applying, and the GitHub repository keeps its name.
- **A new icon:** a frosted sea-glass pebble with a play triangle, for the window, taskbar, launcher, installer and the
  package logos. `tools\icon\make-icon.ps1` draws it.
- **Your data is copied, not moved.** The data folder is now `%LOCALAPPDATA%\Seaglass`. On the first start, if it does not
  exist and `%LOCALAPPDATA%\FluentFinMpv` does, the old folder is copied into it (recursively) and the old one is left
  untouched; the log says so. The journal is copied with SQLite's backup, so it is whole even while FluentFin MPV runs.
  If the copy fails, nothing is half-copied: Seaglass uses the old folder for that session, says so, and tries again at
  the next start. `--data-dir` is unchanged.
- **The client name sent to Jellyfin is "Seaglass"** (the UI and the playback backend both use it). Your server will show
  a new client in its dashboard and device list, and may ask you to sign in once.

## 1.0.1

- **An installer.** `FluentFinMPV-1.0.1-win-x64.msi` installs FluentFin MPV for your Windows user (no administrator
  rights needed) into `%LOCALAPPDATA%\Programs\FluentFin MPV`, with a Start menu shortcut. Uninstall it in Settings >
  Apps; your settings and data stay. A later installer replaces an earlier version. The zip stays, for a portable copy.
- **The program is easy to find in the zip.** The folder's top now holds only `FluentFin.exe`, `README.txt`, `LICENSE`
  and `THIRD-PARTY-NOTICES.txt`, plus an `app\` folder with everything else (in 1.0.0, `FluentFin.exe` was one of 675
  files and folders). The top `FluentFin.exe` is a small launcher that starts `app\FluentFin.exe` with the same
  arguments; shortcuts go to it. Settings and data are where they were.
- **English only.** FluentFin's own text is English, so the release no longer carries 134 folders of translations for
  Windows' built-in controls (21 MB). On a Windows set to another language, those controls' text (a text box's
  right-click menu, for example) is now English too.

## 1.0.0 (first public release)

A portable zip for Windows 10/11 x64: unzip it and run `FluentFin.exe`. .NET, the Windows App SDK, the playback
backend (with its own Python 3.14.10) and libmpv are inside; nothing is installed. Its `README.txt` says what it needs
and where it keeps your data (`%LOCALAPPDATA%\FluentFinMpv`, or the folder given with `--data-dir`).

### What it is

FluentFin's WinUI 3 interface with [jellyfin-mpv-shim](https://github.com/jellyfin/jellyfin-mpv-shim) as its playback
engine, running headless as a child process and talking to FluentFin over a stdio protocol (`docs/BRIDGE.md`). The
server sees one session, FluentFin's, and only the backend reports playback.

- **Two kinds of player controls** (Settings > Playback > Player controls). By default FluentFin's own, drawn over an
  mpv that runs inside FluentFin (the libmpv in the zip: MSYS2's mpv 0.42.0 package and its pinned dependencies, whose
  exact sources ship with the release). Or mpv's own bar, [uosc](https://github.com/tomasklaen/uosc)
  in FluentFin's look (the shim's bar as its fallback), with mpv in a window inside FluentFin's: chosen in Settings, or
  used automatically, with a notice, when libmpv cannot load on the PC. mpv's controls run mpv.exe from PATH.
  FluentFin's controls: seek, play/pause, ±10/30 s, Skip intro and Skip credits (a button above the seek bar while the
  server marks a segment, and the S key), Next episode (with the next episode's name, off at the end of the queue),
  volume, audio and subtitle menus, full screen.
- **The shim's playback**: PlaybackInfo and the direct play / transcode decision, track selection and remembered
  tracks, next episode, the media segments behind Skip intro/credits (which ones are offered is the shim's setting),
  trickplay previews with mpv's controls, progress reporting.
- **A TV journal**: what you watched, per server and user, with ratings, reviews, rewatches, filters and CSV/JSON
  export; kept on this PC.
- **A faster Home**, loading, error and empty states with Try again, Settings > Playback, keyboard and Narrator work,
  and feedback while signing out. README.md has the full list.

### Verified

- The automated suites: the UI tests (`FluentFin.Core.Tests`, `FluentFin.Tests`), the backend's bridge tests
  (the full backend suite last ran before the final backend change, with known module timeouts under load), the
  bridge smoke test and the end-to-end harness, which drives the real backend against a fake Jellyfin server.
- The release zip itself (`tools\release\verify-package.ps1`): unzipped outside the repository and run off-screen
  against the fake server, with a PATH of Windows' own folders only (no Python, no mpv) and no backend configured:
  sign-in, an episode played and stopped with the default settings (FluentFin's controls on the bundled libmpv), the
  same with mpv's controls (mpv on PATH), mpv's controls without mpv (the page says to switch to FluentFin's controls
  or install mpv, nothing is reported), a data folder whose saved player is VLC (it plays with MPV), and the
  self-test. Every process the app
  started and every DLL they loaded came from the package or from Windows, the backend was the bundled one, nothing
  was written into the package folder, and closing the app (or killing it) ended the backend.
- A real Jellyfin server: the developer's own (remote, HTTPS, signed in as a user who is not an administrator) has
  been used with it: sign-in, browsing and playback, with FluentFin's controls.

### Known limits

- **Not code-signed**: Windows SmartScreen warns on the first start ("More info", "Run anyway").
- **Real-server paths not seen yet**: a real transcode, and its restart on an audio, subtitle or quality change; how a
  server handles a duplicate Stopped report.
- **Not verified on screen** with FluentFin's controls: HDR on an HDR display, a DPI change, independent flip.
- **When libmpv cannot load on a PC, FluentFin falls back to mpv's controls** and says why (README.txt names any
  graphics-driver DLL libmpv needs). **mpv's controls need mpv.exe on PATH** (`winget install mpv-player.mpv-CI.MSVC`);
  the package does not include it, and without it the player says so.
- **Two players**: MPV (jellyfin-mpv-shim) and Windows Media Player. Upstream FluentFin's VLC and Flyleaf players are
  not in the release (their libraries are left out); a saved choice of either plays with MPV.
- With the mpv player: no SyncPlay, and remote "play next" / "play last" are not supported.
- The backend's own messages are in English.
- **Encrypted DVDs aren't supported** (nothing played from a Jellyfin server needs it): the release has no libdvdcss.
  The `libmpv\libdvdcss-2.dll` it ships is FluentFin MPV's stub, which lets libmpv's DVD libraries load and fails every
  call.
- **With FluentFin's controls, no trickplay previews or Up Next card yet** (Skip and Next are there); mpv's controls
  have both.
- More, with where each lives: `docs/KNOWN-ISSUES.md`.
