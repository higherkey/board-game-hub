# Breaking News (original design)

**Status:** Testing
**Players:** 3-10
**Time:** 15 Minutes
**Genre:** Party, Humor, Social

## Game Overview
One player is the news anchor and everyone else is a writer. Writers secretly fill in the blanks of the anchor's script, then the story goes live on a teleprompter that scrolls by itself. While it rolls, writers swap words in the lines the anchor hasn't reached yet, laugh at the good ones, and earn a Breaking News interrupt with enough laughs. Everyone votes for the funniest writer, and the anchor's seat moves on.

A fuller live design (formats, events, slips, kudos, speed sabotage) is in `docs/breaking-news-live-design.md`. This is its first playable step.

## Rules
1. **Set up:** each writer gets some of the script's blanks ("An animal", "A verb ending in -ing") and can draft a Breaking News line. Writing ends when every writer presses Done, when the host's timer runs out, or when the anchor or host presses Go live. A blank nobody filled gets the newsroom's spare word, which scores for nobody.
2. **On air:** after a 3-second countdown the teleprompter scrolls by itself, white on black. Each line stays up for its words (450 ms a word, at least 2.5 s). The Table, the anchor and the writers all see it in step.
3. **Live swaps:** each writer gets 4 swaps per story. They tap any word in a line the anchor hasn't reached and type a replacement. The line being read and the next one are locked. A swap that makes a line longer moves the end of the broadcast, never the lines already read.
4. **Laughs:** everyone but the anchor can laugh once at the line on air (or the one just read). Each laugh gives 10 points to every writer with words in that line, except the person laughing.
5. **Breaking News:** two laughs on your words earn you one Breaking News interrupt. It cuts in right after the line being read, with the line you drafted or something new.
6. **Vote:** everyone votes for the writer who made it funniest (not themselves). Writers also say whether the anchor kept a straight face. 100 points to a writer per vote, 50 points to the anchor per straight-face yes.
7. **Stories:** the host's Rounds setting is how many stories are played (default 5), and the timer is how long writers get for setup each story (default 60 seconds; 0 means no clock). Most points after the last story wins.

## Components & Architecture
* `BreakingNewsGameService` (`GameType.BreakingNews`, 4): seats players, deals blanks round-robin, runs the writing clock from `TICK` nudges, builds the broadcast word by word, applies live swaps (`EDIT_WORD`), laughs (`LAUGH`) and earned interrupts (`INTERRUPT`), counts votes and rotates the anchor.
* **Broadcast clock:** on air, the room's `RoundEndTime` is when the last line ends. Line n starts at `RoundEndTime` minus the length of lines n onward, so every device scrolls in step from one value, and the room's pause and resume (which move `RoundEndTime`) pause the teleprompter too. The broadcast ends when that clock runs out or the host ends the round.
* `BreakingNewsScripts`: twelve original, family-friendly scripts, kept in `Data/BreakingNewsScripts.json` and embedded in the API. `{n}` is blank n and `{anchor}` is the anchor's name.
* `BreakingNewsComponent`: one component for both devices.
  * **Table:** who's anchoring and who's still writing, then the big teleprompter, the voting cards and the standings.
  * **Hand:** a writer's notepad, then the teleprompter with the edit desk (upcoming words to swap, Laugh, Breaking News); the anchor's full-screen teleprompter; the vote and the standings.

## Implementation notes
* Every device receives the whole state, as in every game here, so the screens hide other writers' words until the broadcast.
* Words are sent when a writer leaves the box, presses Enter or presses Done, not on every key, which keeps undo snapshots small.
* Late joiners are seated at the next action and write from the next story. A writer who drops out doesn't hold up Done or the vote, and the anchor seat skips players who aren't connected.
* The teleprompter scrolls from the shared server clock in a `requestAnimationFrame` loop outside Angular; the page only redraws when the line on air changes.
