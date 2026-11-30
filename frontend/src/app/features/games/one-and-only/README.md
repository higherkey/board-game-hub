# One & Only

**Status:** Testing
**Players:** 3-7
**Genre:** Cooperative, Word, Party

## Game overview
A team word game. Each card, one player guesses a mystery word. Everyone else writes one clue, and clues that match each other cancel out before the guesser sees them, so the trick is to be helpful without being obvious.

## Rules
1. **Writing:** the guesser waits. Clue givers see the word on their phones and write one word each. A clue can't be the word, a plural of it, or a piece of it (three letters or more). Clues can be changed until the last one is in.
2. **Checking:** clues that are the same word, ignoring case, accents, spaces and simple plurals, are crossed out automatically. Clue givers can tap to cross out (or keep) any other clue that is too alike, then show the guesser.
3. **Guessing:** the guesser sees the clues that are left, on the TV and on their phone, and makes one guess or passes.
4. **Reveal:** right scores a card for the team. A pass loses this card. A wrong guess loses this card and the next one.
5. **Stack:** the host's Rounds setting is how many cards are played (default 5). The guesser moves one seat along each card.

## Components & architecture
* `OneAndOnlyService` (`GameType.OneAndOnly`, 3): deals words from `OneAndOnlyWords`, checks clues and guesses, crosses out matches, scores the team and ends the game. The whole stack is one platform round.
* `OneAndOnlyGameComponent`: picks the Table or Hand view, publishes status and rules to the room chrome, and sends `SYNC` if a writer drops out with every other clue in.
  * **Table (`OneAndOnlyBoardComponent`):** guesser's name and who has written; the surviving clues; the reveal; the final score and every card.
  * **Hand (`OneAndOnlyPlayerComponent`):** the word and a one-word clue box for clue givers; the check list; the guess box and Pass for the guesser.
* `one-and-only.models.ts` mirrors the server's clue rules so phones explain a rejected clue before sending it.

## Implementation notes
* Actions: `SUBMIT_CLUE`, `STRIKE_CLUE`, `SHOW_CLUES`, `SUBMIT_GUESS`, `NEXT_WORD` and `SKIP_WORD` (both carry `turn`), and `SYNC`.
* The room state goes to every device, so the word is in the guesser's phone data even though no screen shows it.
* If the guesser drops out mid-guess, anyone can skip the word (counted as a pass). Late joiners are seated on the next action and write from then on.
