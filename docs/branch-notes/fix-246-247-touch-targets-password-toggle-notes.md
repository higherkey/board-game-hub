# Branch Notes: fix/246-247-touch-targets-password-toggle

> **Status:** in-review · **Next:** CI ui-quality run on the PR · **Updated:** 2026-11-29

## 1. Discoveries & Deviations
- The header toggle and the Login and Sign Up links already had 44px minimums on dev (global `.btn`/`.btn-sm` and `.mobile-toggle`), so #246's 24.8x35.6px measurement predates the redesign. This raises them to the issue's 48px.
- The password toggles keep `aria-controls` and a label that names the action (Show password / Hide password) instead of `aria-pressed`, so the name and the state never disagree.

## 2. Blockers & Risks (4a)
- Karma and Playwright could not run in the authoring workspace (no Chromium, browser download blocked). `ng build --configuration=azure_dev` passes; the new ui-quality checks run in the frontend CI job.

## 3. Quick Wins (4b)
- Eight pixels between the menu toggle and the logo link at 576px and below (was 6.4px).

## 4. Deferred Items (4c)
- Global `.btn-sm` is still 44px site-wide; raising every small button to 48px is a wider design call.
