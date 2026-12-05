# feat/dark-mode

Built on `fix/game-layout-overlaps`; merge that first.

## Discoveries & Deviations

- The theme is per device and saved in `localStorage` (`bgh_theme`), never on the account: a TV in a bright living room and a phone in bed want different answers. The default follows the device (`prefers-color-scheme`). An inline script in `index.html` applies the saved choice before Angular boots, so the page never flashes the wrong theme. `ThemeService` keeps it current afterwards and also sets `data-bs-theme`, `color-scheme` and the browser's `theme-color`.
- The switch is three choices (Light, Dark, Device) rather than a toggle, because "follow my device" is a real answer that a two-state switch cannot give. It sits in the site header on wide screens, in the slide-down nav below 993px (the phone header has no room), in the footer, in the lobby's Room Menu and room header, and in the in-game menu.
- Palette design: the light theme is navy ink on parchment. Dark is the same table at night: a deep navy base (`#091423`) with parchment as the ink, so brand fills turn light and carry dark text. Accent teal and pink are lifted to hold contrast on the dark surfaces. Contrast was checked with WCAG and APCA for every text and surface pair.
- The light colour tokens moved from `:root` into `styles/_palette.scss` as mixins (`light`, `dark`). The values are unchanged, so light renders as before. The Bootstrap bridge (`--bs-primary: var(--primary)` and the rest) is restated in each palette mixin, because a custom property that points at another one resolves where it is declared, not where it is used.
- Colours that used to be hard-coded (white panels, grey borders, dark text) now read tokens. Where a light value had no exact token, the stylesheet uses a `var(--legacy-*, <old literal>)` token that only the dark palette defines, so light falls back to the literal byte for byte. `--scrim` (dialog backdrops) follows the same rule.
- Printed objects keep the light palette inside dark: game boxes, the shelf playlist, QR codes and drawing canvases. They are physical things on the table, and a QR code has to stay dark on light to scan. `.theme-light` brings the light palette back in for any subtree.
- Games with their own art direction keep it: Poppycock, Sushi Train, Yacht, Picture Bingo, Hot Potato, Farkle's felt and One & Only's navy board. The shared chrome around them (game bar, menus, sheets) follows the theme.
- Bootstrap's stock `.text-primary` blue is 3.5:1 on the dark surface. In dark it uses Bootstrap's own dark-tuned tint (`--bs-primary-text-emphasis`). A stray `.text-white` on a brand-filled button would leave white on parchment, so in dark those buttons keep their own text colour.
- Checked with the local Playwright audit from the overlaps branch, run in both themes: every game at every captured step on a Table and on phone Hands, and every public page on desktop and phone. Light was compared against a baseline taken before this branch; it differs only where the switches were added.

## Blockers & Risks (4a)

- Dialog backdrops read `--scrim` through `::backdrop`, which inherits custom properties only in current browsers (Chrome 122, Firefox 120, Safari 17.4). Older ones fall back to the light scrim, which is readable but lighter than intended.
- Components added later that hard-code white or grey will look wrong in dark. Prefer the tokens (`--bg-surface`, `--bg-surface-2`, `--border-color`, `--text-primary`, `--text-secondary`).

## Quick Wins (4b)

- None beyond the work above.

## Deferred Items (4c)

- Universal Translator, Warships, Wisecrack and Symbology use Tailwind classes the app does not load (see the overlaps notes). They are unstyled in both themes and were not themed here.
- The global `.text-primary` is Bootstrap blue in light while the brand ink is navy. That inconsistency predates this branch and was left as it is.
