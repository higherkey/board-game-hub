# Branch Notes: feat/378-computer-only-mode

## 1. Discoveries & Deviations
- The 21 Table-optional games already played without a Table; the gaps were the join default, the copy, and Hand views stretched across wide screens.
- A desktop sweep of all 21 Hand views at 1280x720: most stretched edge to edge. Fix: cap the Hand at 760px from 992px up (`game-room` `.game-surface--hand`); Tables are untouched.
- `phone-ready.ts` / `isPhoneReady` renamed to `table-optional.ts` / `isTableOptional`, since computers qualify too.
- Join default: a computer joining someone else's room is a Player; the computer creating the room and tablets stay the Table. A saved role still wins.
- Shared single-computer play is split out to #379.
- Peer review: tablets wider than 768px report as non-mobile, so the default also checks the tablet user agent; the Hand cap binds to `stateService.isScreen` (the flag that picks the component) so a reconnecting Table never shrinks; the Deepfake cap uses the Table rule's offset so Tables are unchanged.

## 2. Blockers & Risks (4a)
- None.

## 3. Quick Wins (4b)
- Done: specs for the Universal Translator and Symbology components, the new code that failed SonarCloud's coverage gate on #377 (74.8% vs 80%).
- Done: Wisecrack prompt text was white on a white card (on phones too).
- Done: Deepfake's drawing paper fits a laptop screen's height.
- Done: player-facing "on your phone" copy reworded (Hot Potato, Animal Sounds and Picture Bingo rules, Scatterbrain).
- Done: the Wisecrack e2e raced with the battle ending on the last vote; now it waits for every screen first.

## 4. Deferred Items (4c)
- Symbology and Universal Translator are styled with Tailwind classes, but Tailwind isn't installed, so both games render unstyled with low-contrast text on every device. Restyle them with the site's own classes. (bug, M)
- Some Hand views need scrolling on a 720px-tall laptop for their main action: Breaking News writer "I'm done", Clover Minded clue 3 and up, Scatterbrain submit, One & Only number picker. (enhancement, S)
