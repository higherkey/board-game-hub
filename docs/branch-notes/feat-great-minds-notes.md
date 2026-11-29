# feat/great-minds notes

## Discoveries & Deviations
- Great Minds already had a service, hub methods and four frontend components, but Table devices were dealt cards, the host could only watch, play was touch-only, a miss only removed each player's lowest lower card, and clearing level 12 never ended the game.
- Replaced the four components with one `GreatMindsComponent` for Table and Hand (Hot Potato's pattern) and moved animations from hub `GameEvent`s to a `momentId` in state, so a refresh never replays them.
- Sync now needs everyone's agreement, as the original design brief asked, instead of firing on one tap.
- Presence (card lift) moved off the state pipeline to a direct hub relay.
- Kept the design brief's numbers: 12 levels for every team size, lives = Hands, rewards after levels 3, 6 and 9.

## Blockers & Risks (4a)
- Karma specs could not run in the cloud workspace (no browser); CI runs them. The specs type-check and the app builds.
- Other new-game PRs add migrations and regenerate the catalogue at the same time; whichever merges second regenerates.

## Quick Wins (4b)
- None.

## Deferred Items (4c)
- Per-player state projection so devices don't receive other players' hands (platform-wide, not Great Minds only).
- Optional sounds, like Hot Potato's.
