# feat/breaking-news

Finishing Breaking News into a playable game and moving it to Testing (#25).

## Discoveries & Deviations
- The old service was a Mad Libs teleprompter with no scoring and three hardcoded scripts; the frontend used browser speech recognition. Both were rewritten.
- Voice tracking was dropped. The anchor taps Next line, which works on every phone and browser.
- Added scoring: 100 points per vote for a writer, 50 to the anchor per writer who says they kept a straight face.
- Added writer bulletins that interrupt the broadcast once per writer.
- The room's round clock is reused as each story's writing clock: the service resets RoundEndTime per story and clears it during the broadcast and vote, so the platform countdown and pause keep working. TICK nudges close writing at the buzzer (no server timer), as in Hot Potato.
- The `SubmitBreakingNewsSlot` hub method is kept (covered by GameHubIdentityTests); the new frontend sends SUBMIT_SLOT through SubmitAction.

## 4a. Blockers & Risks
- The migration `PromoteBreakingNewsToTesting` and the regenerated catalogue will conflict with other branches that change the games list; regenerate whichever merges second.

## 4b. Quick Wins
- More scripts can be added to `backend/BoardGameHub.Api/Data/BreakingNewsScripts.json` with no code change.

## 4c. Deferred Items
- Sound effects (a news sting on Go live) and a game card picture are left for the batch that adds pictures and status badges.
- Karma specs were written but run in CI only (no browser in the cloud workspace).
