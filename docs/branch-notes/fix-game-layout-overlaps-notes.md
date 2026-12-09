# fix/game-layout-overlaps

## Discoveries & Deviations

- Audited every playable game (22) with a local Playwright script: one Table at 1920x1080 and two to four Hands at 390x844, captured in the lobby, in play, after End round and after End game. Each capture was checked by eye at native size and by an in-page detector for overlapping text, clipped text and horizontal page scroll. The script stays local; it is not part of this branch.
- The global `.btn` is `display: inline-flex`, which swallows the space between an icon and its label ("☆STAR IT"). A `column-gap` on `.btn` restores it everywhere; buttons that already space the icon with an `me-*`/`ms-*` utility opt out so they do not get double spacing.
- On a phone the game bar cut the instruction off at one line, usually losing the part that says what to do. It now wraps to two balanced lines and clamps there.
- The Hand lobby could not scroll: the Sound Effects setting and the "Waiting for the host" note sat under the tab bar, unreachable. The lobby/entry stage now scrolls on its own.
- Clover-Minded: on the Hand the 90px cards could not hold four words, so the side words spilled over the neighbouring cards. The prep cards are now 150px (pool cards 100px), word size scales with the card, words keep clear of the corners, and side words use vertical writing instead of a rotate (a rotated tag swung half its length out of the card). Note that the side words use physical `left`/`right`: logical insets resolve in the tag's own vertical writing mode. On a TV-sized Table the board is scaled up 1.6x with `zoom`, so it no longer sits small in an empty screen.
- Nom de Code: the spymaster tag shared a line with the name, which truncated the name on a phone. The tag now sits under the name.
- One & Only: the big Table headline's line-height let descenders touch the next line; the Table also pushed its last block against the bottom edge. Both fixed, and hints use `text-wrap: balance`.
- Scatterbrain: the sheet header aligned the big letter to the label baseline, so the letter rode into the label above it. Aligned to the start.
- Hot Potato: the potato covered the holder's name. It now sits on the badge's shoulder.
- Pictophone: on a phone the Submit label squeezed the text field to a few letters. The button is icon-only below `sm`, with an `aria-label`.
- Deepfake: the Table results stacked under the paper and ran off the bottom; on the Table they now sit side by side. The dots in the vote list had double spacing (margin plus gap).

## Blockers & Risks (4a)

- `zoom` on the Clover-Minded Table board relies on current browsers reporting zoomed `getBoundingClientRect` values, which Chrome, Edge, Safari and Firefox now all do; the drag tethers read those rects.
- Coverage is lobby, first play screen, round end and game end. Mid-round phases that need real moves (votes, reveals, guesses) were not driven by the script; anything only visible there was not audited.

## Quick Wins (4b)

- None beyond the fixes above.

## Deferred Items (4c)

- Universal Translator, Warships, Wisecrack and Symbology are written with Tailwind utility classes, but the app does not include Tailwind. They render unstyled: white text on the cream background, no panel backgrounds, and Symbology's Material icon names show as text ("delete Remove"). They need a restyle in the app's own design language, which is bigger than a spacing fix.
- Warships is still a placeholder ("Waiting for game implementation"), and its title runs into the Help/Rules button.
- Several Table screens are top-heavy or small on a TV (Scatterbrain, Great Minds, Cauldron Chaos): content hugs the top with most of the screen empty.
- Calling End round on the first round of One & Only, Breaking News, Four in a Row, Great Minds and Clover-Minded moves the room to Game over while the Table keeps showing the in-play view.
