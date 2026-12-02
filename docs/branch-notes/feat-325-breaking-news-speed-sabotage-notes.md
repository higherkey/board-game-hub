# feat/325-breaking-news-speed-sabotage: branch notes

Issue #325, phase 2 of docs/breaking-news-live-design.md: speed sabotage and the shared meter. Dead air and the runway are not in this branch (see 4c).

## Discoveries & Deviations
- Timing follows the design's server model. The room's RoundEndTime is the game time left (`BroadcastGameMs`), and speed windows (`SpeedSegments`) turn game time into script position. Pauses still work through the room clock.
- Speed windows are 10 s of game time. Speed up is 1.5x (shows TECHNICAL DIFFICULTIES on air); slow down is 0.6x (no banner, as the design says).
- A new window replaces any planned from that point, and the end is re-timed around the script's current position, so lines already read never move.
- The meter is shared (the design's default; open question 1 is still the user's call). It starts full, refills 5 per real second up to 100, and each window costs 50. It carries over between stories.
- Only writers can spend it, on air, and not during the countdown.
- Edits and interrupts now call the same re-time instead of shifting the end by the line's length. With speed 1x the result is the same as before (existing tests pass).

## 4a Blockers & Risks
- Dead air and the runway are not built. The whole script is built when the story goes live, so the script can't run out early. Dead air needs a runway rule first (see 4c).

## 4b Quick Wins
- None open.

## 4c Deferred Items
- Dead air and runway (design §2): needs progressive script delivery or a minimum broadcast length, and that's a design decision.
- Writers' desk uses Bootstrap icons and solid colours; check contrast on a real phone.
