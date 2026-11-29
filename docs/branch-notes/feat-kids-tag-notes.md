# feat/kids-tag

Adds a Kids tag so games little kids can play are easy to find on the shelf.

## Discoveries & Deviations
- Games already carry comma-separated tags in AppDbContext seeds, and the shelf already builds playlists from tags, so Kids is a tag, not a new column. No schema change.
- Tagged Kids: Pictophone (drawing), Four in a Row (no reading), Warships (tap a grid), Farkle (roll dice, the app scores), and the four family games built for little kids that merged into dev the same day: Animal Sounds, Hot Potato, Cauldron Chaos, Picture Bingo. Left out: Yacht (pick scoring categories by name), Sushi Train (set-collection scoring), and the word, bluffing and deduction games.
- Shelf: a "Little kids" playlist comes first, each kids game shows a "For little kids" badge, and /shelf?list=kids opens that playlist directly. The home page links to it. The detail page already lists tags, so Kids shows there with no change.
- Kids games are listed once in AppDbContext.KidsGameIds rather than by editing each seed's Tags literal: Sonar's duplication check normalizes literals, so every edited seed line counted as duplicated new code. Same model, same catalogue; the migration loops over a table for the same reason.
- Migration TagKidsGames (regenerated with dotnet ef after the four new games merged, so it runs after theirs) updates the eight seed rows; the bundled catalogue is regenerated to match.
- SonarCloud failed the PR on 28.6% duplication: the EF Designer file is a generated copy of the model snapshot, and in a small PR it dominates new code. With Isaac's yes, migration Designer files and the snapshot are now in sonar.cpd.exclusions (they were already out of coverage).

## How a new game gets tagged
- Add its Id to KidsGameIds in AppDbContext; WithKidsTag appends Kids to that seed's Tags. For a game added in a new migration, that migration carries the tag. For an existing game, add an UpdateData migration like TagKidsGames.
- Run npm --prefix frontend run catalogue:generate. CI's catalogue:check fails if this is skipped.
- Frontend code should use isKidsGame or KIDS_TAG from shared/game-tags.ts rather than the string.

## Blockers & Risks (4a)
- Checked locally: backend tests pass, catalogue:check passes, no pending model changes, and the migration script updates only the eight Tags rows. Karma specs ran in CI only (no browser download in this environment).
- Other branches adding games will also touch AppDbContextModelSnapshot.cs and the generated catalogue; whichever merges second needs a regenerate.

## Quick Wins (4b)
- None outstanding.

## Deferred Items (4c)
- A Kids filter in the room's game picker, if hosts pick games there rather than from the shelf.
