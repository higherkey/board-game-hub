# feat/kids-tag

Adds a Kids tag so games little kids can play are easy to find on the shelf.

## Discoveries & Deviations
- Games already carry comma-separated tags in AppDbContext seeds, and the shelf already builds playlists from tags, so Kids is a tag, not a new column. No schema change.
- Tagged Kids: Pictophone (drawing), Four in a Row (no reading), Warships (tap a grid), Farkle (roll dice, the app scores). Left out: Yacht (pick scoring categories by name), Sushi Train (set-collection scoring), and the word, bluffing and deduction games.
- Shelf: a "Little kids" playlist comes first, each kids game shows a "For little kids" badge, and /shelf?list=kids opens that playlist directly. The home page links to it. The detail page already lists tags, so Kids shows there with no change.
- Migration TagKidsGames updates the four seed rows; the bundled catalogue is regenerated to match.

## How a new game gets tagged
- Add Kids to its Tags in AppDbContext seeds. For a game added in a new migration, that migration carries the tag. For an existing game, add an UpdateData migration like TagKidsGames.
- Run npm --prefix frontend run catalogue:generate. CI's catalogue:check fails if this is skipped.
- Frontend code should use isKidsGame or KIDS_TAG from shared/game-tags.ts rather than the string.

## Blockers & Risks (4a)
- The migration, its Designer file, the snapshot and the catalogue were written without the .NET SDK or frontend packages installed here; CI builds, checks the catalogue and runs the specs.
- Other branches adding games will also touch AppDbContextModelSnapshot.cs and the generated catalogue; whichever merges second needs a regenerate.

## Quick Wins (4b)
- None outstanding.

## Deferred Items (4c)
- A Kids filter in the room's game picker, if hosts pick games there rather than from the shelf.
