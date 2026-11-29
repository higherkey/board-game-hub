# feat/picture-bingo

Picture Bingo, a family bingo for 1 to 16 players with little kids in mind: the Table calls emoji pictures, every phone marks its own 4×4 card.
Three additions on top of plain bingo, as picked in planning: peek-a-boo calls, shape rounds with golden calls, and buddy cards.

## Discoveries & Deviations
- No server timers exist in the platform, so the Table (or, with no Table, the first connected phone) asks for `NEXT_CALL` / `NEXT_ROUND` when the server's `NextCallAt` / `NextRoundAt` passes. The server checks the time (750 ms early tolerance) and the call number, so repeats from several devices are harmless.
- Runs as a self-managed game (one platform round, like Yacht): `RoomLifecyclePolicy` treats `Phase == "GameOver"` as terminal.
- State has no nullable fields because merge patches cannot clear a value to null; "no time yet" is `DateTime.MinValue`, "no call yet" is an empty string.
- Peek-a-boo: the picture starts blurred and zoomed and comes into focus over 5 s. A correct mark in the first 3 s of a call earns a star (1 point); a bingo is 5. A tap on an uncalled picture rests the card for 2 s so tapping everything does not pay.
- Ties: after a bingo, other cards finishing on the same call have 3 s grace to count too.
- Calls prefer pictures still unmarked on someone's card, so rounds stay short for little ones.
- Buddy: a phone can name a little one playing alongside ("Mia and Grandma"); the card then shows bigger pictures without names.
- The EF migration (`20261129220000_AddPictureBingo`) and `game-catalogue.generated.ts` were written by hand because the .NET SDK and node_modules are not installed in the cloud session; the catalogue version hash was reproduced with the same algorithm as CatalogueExport and checked against the previous hash. CI is the first full compile and test run.

## Blockers & Risks (4a)
- Sibling branches for Hot Potato, Animal Sounds and the co-op control-panel game also add a `GameType` value and touch the same shared files (`Room.cs`, `Program.cs`, `RoomLifecyclePolicy.cs`, `AppDbContext.cs`, the model snapshot, the catalogue, `game.registry.ts`, `game-guides.ts`). GameType numbers were agreed across the sibling threads (Hot Potato 19, Picture Bingo 20, Animal Sounds 21, co-op control panel 22), so the enum will not collide; whichever merges second still regenerates its migration, model snapshot and catalogue hash on top of dev.

## Quick Wins (4b)
- Cover art in `game-box.component.ts` (a hand-drawn bingo card) instead of the default tangram.
- Spoken calls on the Table with the Web Speech API, for kids who cannot read the name.

## Deferred Items (4c)
- Kids tag or section: left to the sibling kids-section branch, so tags here are `Family,Party,Pictures`.
- Picture themes beyond animals and food.
