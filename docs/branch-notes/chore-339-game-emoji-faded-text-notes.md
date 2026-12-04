# chore/339-game-emoji-faded-text: branch notes

Issue #339: replace the emoji and the opacity-faded text that `npm run audit:games` (`game-style-audit.mjs`) reports across the games.

## Discoveries & Deviations
- Audit baseline on origin/dev: NO_EMOJIS 63 template lines, FADED_TEXT 28 rules. After this branch: NO_EMOJIS 0, FADED_TEXT 14 (all keyframe entrance fades, see 4c).
- Emoji became Bootstrap Icons (`<i class="bi …" aria-hidden="true">`) wherever the icon exists. Sushi Train's chopsticks lost their icon (text only). Hot Potato's potato is an inline SVG symbol (`#potato-art`), since Bootstrap has no potato.
- Faded text: text-bearing states now use an existing solid token (`--text-secondary`, `--text-light`, `--game-muted`) plus a dashed outline or italic. Cards and tokens on coloured backgrounds use `filter: grayscale()`, which keeps their luminance (so contrast holds) where opacity would blend them into the page.
- Hot Potato's tossing potato now uses `visibility: hidden` (it hid with `opacity: 0` before). The effect is the same, minus the 150 ms fade.
- Clover-Minded's tether lines drop from 50% opacity to a thinner solid stroke.
- The audit reports no new contrast failures or possible findings (compared per game).
- Scripted emoji in data (for example Breaking News `scriptIcon`, which comes from the backend's script list) is still shown as text. The audit doesn't read it.

## 4a Blockers & Risks
- The 14 remaining FADED_TEXT findings are `@keyframes` entrance fades (`from { opacity: 0 }`). They're animation, not dimmed text at rest. Decide whether to turn them into transform-only motion or exempt entrance keyframes in the audit.

## 4b Quick Wins
- Show the Hot Potato potato symbol on a phone to check the size against the old emoji.

## 4c Deferred Items
- Entrance keyframes (see 4a). Breaking News `scriptIcon` data emoji (a backend change).
- Breaking News script icons are emoji in backend data: #343.
