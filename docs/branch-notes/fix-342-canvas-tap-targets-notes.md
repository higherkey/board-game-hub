# Branch Notes: fix/342-canvas-tap-targets

## 1. Discoveries & Deviations
- The shared canvas controls are used by One & Only and Pictophone; the existing `gap-2` utility already provides 8 px between them.
- Set 48 px minimum inline and block sizes, explicit accessible names, and a visible focus ring; moved fixed touch and cursor styles into SCSS.
- Full frontend suite: 1,039 passed; production build and Webcore audits passed.

## 2. Blockers & Risks (4a)
- Verify the controls on a real phone in both games before merge.

## 3. Quick Wins (4b)
- Added button types and hid the decorative icons from assistive technology.

## 4. Deferred Items (4c)
- None.
