# fix/farkle-explain-bank-threshold

## Discoveries & Deviations

- The Hand's Bank button greys out for three different reasons, all decided in `FarkleService.GetBankableScore`: a kept die that does not score, nothing kept yet, or a first bank under the 500 opening threshold. The client only received `null`, so it could not say which.
- `FarkleState` now also sends `bankBlockedReason`, `pendingTurnScore` (what banking would score, even when not allowed yet) and `openingThreshold`. `BankableScore` is unchanged in meaning and is now derived from the other two.
- The Hand shows the reason in a line inside the action dock, directly above Roll and Bank, linked to the button with `aria-describedby`.
- The disabled Bank button now shows the running total ("Bank 400") instead of the turn score before this roll's kept dice ("Bank 0").
- Checked in Chrome on desktop and at 375x812 phone width; `text-wrap: balance` keeps the two-line message from stranding a word.

## Blockers & Risks (4a)

- None known.

## Quick Wins (4b)

- Explained the two other greyed-out cases (non-scoring kept die, nothing kept) with the same mechanism.

## Deferred Items (4c)

- Roll stays enabled while a non-scoring die is kept. That is existing behaviour, left untouched.
