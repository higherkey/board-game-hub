# Breaking News (original design)

**Status:** Testing
**Players:** 3-10
**Time:** 15 Minutes
**Genre:** Party, Humor, Social

## Game Overview
One player is the news anchor and everyone else is a writer. Writers secretly fill in the blanks of the anchor's script on their phones and can add one surprise bulletin. Then the story goes live: the anchor reads it out line by line, seeing each line for the first time, while writers try to make them crack up. Everyone votes for the funniest writer, and the anchor's seat moves on.

## Rules
1. **Write:** each writer gets some of the script's blanks ("An animal", "A verb ending in -ing") and an optional bulletin. Words are hidden from everyone else until the broadcast. Writing ends when every writer presses Done, when the host's timer runs out, or when the anchor or host presses Go live.
2. **Spare words:** a blank nobody filled gets the newsroom's spare word, which scores for nobody.
3. **Broadcast:** the teleprompter shows the lines read so far, with the current line big and writers' words highlighted. The anchor (or the host, or the Table) taps Next line. Each writer can interrupt once: their bulletin drops in right after the current line, marked BREAKING.
4. **Vote:** everyone votes for the writer who made it funniest (not themselves). Writers also say whether the anchor kept a straight face. 100 points to a writer per vote, 50 points to the anchor per straight-face yes.
5. **Stories:** the host's Rounds setting is how many stories are played (default 5), and the timer is how long writers get each story (default 60 seconds; 0 means no clock). Most points after the last story wins.

## Components & Architecture
* `BreakingNewsGameService` (`GameType.BreakingNews`, 4): seats players, deals blanks round-robin, runs the writing clock from `TICK` nudges, builds the broadcast, inserts bulletins, counts votes and rotates the anchor. It resets the room's round clock for each story's writing, and clears it during the broadcast and vote.
* `BreakingNewsScripts`: twelve original, family-friendly scripts, kept in `Data/BreakingNewsScripts.json` and embedded in the API. `{n}` is blank n and `{anchor}` is the anchor's name.
* `BreakingNewsComponent`: one component for both devices.
  * **Table:** who's anchoring and who's still writing, then the big teleprompter, the voting cards and the standings.
  * **Hand:** a writer's notepad, the anchor's teleprompter with Next line, an Interrupt button, the vote, and the standings.

## Implementation notes
* Every device receives the whole state, as in every game here, so the screens hide other writers' words until the broadcast.
* Words are sent when a writer leaves the box, presses Enter or presses Done, not on every key, which keeps undo snapshots small.
* Late joiners are seated at the next action and write from the next story. A writer who drops out doesn't hold up Done or the vote, and the anchor seat skips players who aren't connected.
* The old voice-tracking teleprompter was dropped: the anchor taps Next line, which works on every phone.
