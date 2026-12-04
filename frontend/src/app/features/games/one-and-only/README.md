# One & Only

**Status:** Testing
**Players:** 3-7
**Genre:** Cooperative, Word, Party

## Game overview
A team word game. Each card, one player picks one of five secret words by number and then guesses it. Everyone else writes one clue, and clues that match each other cancel out before the guesser sees them, so the trick is to be helpful without being obvious.

## Rules
1. **Picking:** the guesser's card has five words. They pick a number from 1 to 5 without seeing them; clue givers and the TV wait. If the guesser is away, any clue giver can pick at random for them.
2. **Writing:** the guesser waits. Clue givers see the word on their phones and draw one clue each (the host's Draw clues setting, on by default). A drawing has no letters or numbers; that's an honour rule, stated in the rules drawer. With Draw clues off, clue givers write one word instead: it can't be the word, a plural of it, or a piece of it (three letters or more). Clues can be changed until the last one is in.
3. **Checking:** typed clues that are the same word, ignoring case, accents, spaces and simple plurals, are crossed out automatically. Drawings aren't matched by the rules: clue givers cross out any that are too alike by hand. When a host is on a phone and isn't the guesser, clue givers tap a clue to ask the host to cross it out, and the host approves or keeps it, crosses clues out directly, and shows the guesser. Requests still waiting when the host shows the clues keep their clue in. With no host on a phone (the host is the Table only, is guessing, or dropped out), clue givers cross clues out directly and any of them can show the guesser.
4. **Guessing:** the guesser sees the clues that are left, on the TV and on their phone, and makes one guess or passes.
5. **Reveal:** right scores a card for the team. A pass loses this card. A wrong guess loses this card and the next one.
6. **Stack:** the host's Cards setting is how many cards are played (default 12). The guesser moves one seat along each card.

## Components & architecture
* `OneAndOnlyService` (`GameType.OneAndOnly`, 3): deals words from `OneAndOnlyWords`, checks clues and guesses, crosses out matches, scores the team and ends the game. The whole stack is one platform round.
* `OneAndOnlyGameComponent`: picks the Table or Hand view, publishes status and rules to the room chrome, and sends `SYNC` if a writer drops out with every other clue in.
  * **Table (`OneAndOnlyBoardComponent`):** guesser's name and who has written; the surviving clues; the reveal; the final score and every card.
  * **Hand (`OneAndOnlyPlayerComponent`):** the word and a one-word clue box for clue givers; the check list; the guess box and Pass for the guesser.
* `one-and-only.models.ts` mirrors the server's clue rules so phones explain a rejected clue before sending it.

## Implementation notes
* Actions: `PICK_WORD` (`number`, `turn`; without `number` a clue giver picks at random for an away guesser), `SUBMIT_CLUE` (`drawing`, a PNG data URL, when Draw clues is on; `clue`, one word, when it's off), `STRIKE_CLUE` (a host strikes directly, others ask), `REVIEW_STRIKE` (`playerId`, `approve`; hosts only), `SHOW_CLUES`, `SUBMIT_GUESS`, `NEXT_WORD` and `SKIP_WORD` (both carry `turn`), and `SYNC`.
* The room state goes to every device, so the five words and the picked word are in the guesser's phone data even though no screen shows them.
* Drawn clues ride in the room state, so they stay small: the Hand shrinks each drawing to 200 px (`one-and-only-drawing.ts`), and the server caps it at `MaxDrawingLength` (30,000 characters) to fit SignalR's default 32 KB frame. Drawings are never auto-matched.
* `approvers` is recomputed on every action: connected host Hands (`IsHost`, `HostPlayerId` or the creator) other than the guesser.
* If the guesser drops out mid-guess, anyone can skip the word (counted as a pass). Late joiners are seated on the next action and write from then on.
