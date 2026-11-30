# Branch Notes: feat/26-deepfake-testing

> **Status:** in-review · **Next:** CI, then merge into dev · **Updated:** 2026-11-30

## 1. Discoveries & Deviations
- The old Deepfake was half-built: the category was never set, the turn order was never filled at start, the frontend compared enum numbers while the server sends strings, each device drew on a canvas of its own height, clients picked their own ink, and Screens were seated as players. This branch rewrites the server game and both screens.
- Strokes are stored as 0–1 points on a fixed 4:3 canvas, so a line lands in the same place on every device. The server normalises paths (2–600 points, clamped, rounded) and assigns each artist's ink.
- Rule choices: two laps of one line each; the AI never draws first and the start seat rotates; nobody is the AI twice running; a tied vote lets the AI escape; a caught AI gets one forgiving guess (case, accents, punctuation, a/an/the, simple plurals). Scoring: AI +2 if it escapes or guesses, each artist +1 if the AI is caught and misses.
- Minimum players drops from 4 to 3 and the timer is NotApplicable; the host's Rounds setting is the number of rounds.
- One component serves both Table and Hand, chosen by `isScreen`; the rules move into the shared rules drawer.
- Merge the Breaking News catalogue and migration metadata from `dev`. On pull requests, SonarQube runs the full backend test suite and Render CI runs its deployment guardrails.

## 2. Blockers & Risks (4a)
- The platform sends the whole game state to every client, so the secret word is in the AI's browser data. Fixing that needs per-player state redaction, which no game has yet.

## 3. Quick Wins (4b)
- The host or the Table can skip an artist who dropped out, count the votes when only missing players are left, or end a guess the AI left. If the AI leaves, the round is called off with no points.

## 4. Deferred Items (4c)
- The old `DeepfakeStroke`/`DeepfakeVote`/`DeepfakeAiGuess` hub methods and their SignalR wrappers stay for older clients; the new screens use `sendGameAction`.
