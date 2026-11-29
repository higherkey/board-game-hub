# Hot Potato (original design)

**Status:** Testing
**Players:** 2-16
**Time:** 5 Minutes
**Genre:** Party, Family, Real-Time

## Game Overview
A ticking potato jumps between phones. Whoever holds it taps anywhere to toss it to a surprise player. When it pops, the holder gets splatted and everyone else gets a star. Nobody is ever out, and the most stars after the last potato wins. Pictures, colours and sounds carry the game, so players who can't read yet can play.

## Rules
1. **Ready:** a 3 second "Get ready!" before each potato.
2. **Catch:** the potato lands on a random player. Their whole phone becomes one big TAP! button.
3. **Toss:** tap to send it to someone else, at random. It never goes straight back to the player who just threw it (unless only two are playing). A short catch delay stops instant double-taps.
4. **Pop:** the fuse is a secret 8 to 20 seconds. The potato wobbles and ticks faster as it heats up. On the pop, the holder gets a splat and everyone else gets +1 star.
5. **Potatoes:** the host's Rounds setting is how many potatoes are played (default 5).

## Components & Architecture
* `HotPotatoGameService` (`GameType.HotPotato`, 19): seats players, runs the hidden fuse from `TICK` nudges, handles `TOSS`, scores stars and ends the game.
* `HotPotatoComponent`: one component for both devices.
  * **Table:** players around a circle with coloured initial badges and star counts; the potato glides to its holder.
  * **Hand:** the giant toss button while holding; a "watch out" screen with the holder's badge otherwise; Splat or Phew after each pop; your stars in the footer.
* `PotatoSounds`: Web Audio ticks, catch, toss and pop, with mute remembered per device.

## Implementation notes
* Late joiners are seated at the next tick; leavers are dropped, and a potato held by a disconnected player moves on.
* The phones stay quiet on a pop unless it popped on them, so the Table's bang is the one everyone hears.
* Reduced-motion users get no wobble, bounce or glide.
