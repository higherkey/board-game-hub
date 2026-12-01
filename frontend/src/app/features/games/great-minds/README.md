# Great Minds

**Status:** Testing
**Players:** 2-4 Hands, plus an optional Table
**Time:** About 20 minutes
**Genre:** Cooperative, Card Game, Social

## Game Overview
A cooperative game of silence and timing. The team plays numbered cards from 1 to 100 onto one stack in rising order, with no turns and no talking. The only signal is time: a player holding a 7 should play soon, a player holding a 92 should wait.

## Rules
1. **Deal:** level 1 deals one card to each Hand, level 2 two each, and so on. Cards come from a fresh, shuffled 1 to 100 deck each level.
2. **Focus:** play opens only when every connected Hand has tapped **I'm ready**.
3. **Play:** anyone may play their lowest card at any moment by lifting it up and letting go (Enter or Space on a keyboard). Only your lowest card can be played.
4. **Miss:** if a card is played while anyone holds a lower one, the team loses a life and every lower card, in every hand, is thrown away face up. Then the team refocuses and readies up again.
5. **Lives:** the team starts with one life per Hand. No lives left ends the game.
6. **Sync:** the team starts with one Sync. Anyone may ask for one during play. Play pauses for the vote. If everyone still holding cards agrees, each Hand lays its lowest card face up and the Sync is spent. Any one player can say no, and the token is kept.
7. **Rewards:** clearing levels 3, 6 and 9 earns +1 life and +1 Sync when there are levels left to play.
8. **Win:** clear 12 levels with two Hands, 10 with three, or eight with four. The starting team size sets the goal for the whole match. The team's score is the highest level it cleared.

## Components & Architecture
* `GreatMindsGameService` (`GameType.GreatMinds`, 12): deals, runs the ready check, plays cards, resolves misses and Sync votes, grants rewards and ends the game. Actions: `READY`, `PLAY_CARD` (`cardValue`), `PROPOSE_SYNC` (the old `SYNC_TOKEN` still works), `AGREE_SYNC`, `DECLINE_SYNC`.
* `GameHub.GreatMindsPresence`: relays how far a player is lifting their card (0 to 1) to the room as a `GM_PRESENCE` game event. It is never stored, so a lift costs no state broadcast or undo snapshot.
* `GreatMindsComponent`: one component for both devices.
  * **Table:** level, lives and Syncs; the stack with this level's trail; each player's cards left, ready ticks and a live lift meter; banners for a miss, a Sync and rewards.
  * **Hand:** the same team bar and a small stack; your lowest card as a big card to lift; your next cards; Ready, Sync vote and Sync request buttons.
* Card colours run from cool blue (1) to warm pink (100), so a number's place in the range is felt before it is read.

## Implementation notes
* Table devices (`isScreen`) never get cards. A Hand that joins mid-level sits in from the next deal.
* A Hand that leaves takes its cards with it; if that empties every hand, the level is cleared. Ready checks and Sync votes skip disconnected Hands.
* The room shows no clock (`TimerDurationSeconds = 0`), and a generic end-round request does not end the game: the cards decide.
* A Hand's phone buzzes on its own good play, on a miss, and when someone asks for a Sync. Reduced-motion users get no shake or glide.
* Known limit: like the platform's other card games, every hand is in the room state each device receives, so the server does not hide cards from a curious player.
