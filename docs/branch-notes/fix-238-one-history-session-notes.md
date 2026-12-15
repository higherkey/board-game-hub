# Branch Notes: fix/238-one-history-session

## 1. Discoveries & Deviations
- Build on #256 (#219 lifecycle), already merged to `dev`, and record immutable completion snapshots once per logical game, using the existing GameSession primary key.
- Reuse schema-3 room envelopes and the existing persistence worker; no EF migration or new worker.
- Backend build passed and all 1,041 backend tests passed after the auth integration test switched to an ephemeral, test-scoped Data Protection provider. Restore still reports two NU1900 warnings because api.nuget.org is unreachable for vulnerability metadata.

## 2. Blockers & Risks (4a)
- Terminal history capture can race with supported undo after a win; if the worker persists the first result before the undo, history can disagree with the replayed game. Two existing Four in a Row tests require undo after a win. Resolve with durable history correction or an explicit decision to disable terminal undo.
- Full suite cannot pass in this restricted environment until the auth integration test uses a writable, test-scoped Data Protection key store.

## 3. Quick Wins (4b)
- Replace per-round history writes with immutable per-game snapshots; persist and retry through the existing worker with matching-payload acknowledgement.
- Keep the auth lockout integration test self-contained with ephemeral Data Protection keys instead of writing to the user profile.

## 4. Deferred Items (4c)
- Add a transactional outbox for durable history delivery across queue loss, process crash, room deletion and TTL expiry. Estimate: 5–8 points; labels: `enhancement`, `backend`, `data-integrity`.
- Reconcile Babble final host-review corrections with immutable history capture. Estimate: 2–3 points; labels: `bug`, `gameplay`, `history`.
- Keep #188 private-state filtering separate. Estimate: existing issue; confirm scope/status before sizing further.
