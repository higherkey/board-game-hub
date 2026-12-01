# Sushi Train!

**Status:** Testing
**Players:** 2-5
**Time:** 20 Minutes
**Genre:** Drafting, Card Game, Family

## Game Overview
Plates of sushi roll past on the train. Over three rounds, everyone builds a meal one dish at a time: pick a dish from your hand, then pass the rest on. Most points after three rounds wins.

## Rules
1. **Deal:** each round deals 10 cards each with 2 players, 9 with 3, 8 with 4 and 7 with 5, from one 108-card deck that is not reshuffled between rounds.
2. **Pick and pass:** everyone picks one dish at the same time. When the last player picks, the dishes land on the plates and every hand passes to the next seat. You can change your pick until the last player locks in. The last card of a round is played for everyone.
3. **Scoring each round:** egg, salmon and squid nigiri score 1, 2 and 3; Wasabi triples the next nigiri taken after it; each pair of Tempura scores 5; each set of three Sashimi scores 10; Dumplings score 1, 3, 6, 10, then 15 for five or more; most Maki rolls scores 6 and second most 3 (ties split, rounded down, and a tie for first gives no second place).
4. **Chopsticks:** on a later turn, use them to take two dishes. They go back into the hand you pass.
5. **Pudding:** kept until the end. Most puddings scores 6, fewest loses 6 (no penalty with two players, nothing if everyone ties).
6. **Winning:** most points; a tie goes to more puddings, and a tie on both is shared.

## Components & Architecture
* `SushiTrainGameService` (`GameType.SushiTrain`, 11): dealing, picks, Chopsticks, passing in seat order (`PlayerOrder`), the round recap (`IsRoundOver` until `NEXT_ROUND`), scoring with per-round score lines, puddings and winners. It marks the game over itself.
* Actions: `SUBMIT_SELECTION { cardId }`, `TOGGLE_CHOPSTICKS`, `NEXT_ROUND` (anyone in the room), `PICK_FOR_AWAY` (anyone, once every connected player has picked and only disconnected ones are left).
* `SushiTrainGameComponent`: one component for both devices.
  * **Table:** every plate as it fills, who has picked, the round recap and the final ranking.
  * **Hand:** your hand to pick from, Chopsticks, who you pass to, and your plate. Without a Table, the other plates show too, so the game plays on phones alone.

## Implementation notes
* Table screens never get a seat. Late joiners watch and play next game.
* Hands travel to every device in the room's state (only your own is drawn). Per-connection filtering of hidden information is #188.
