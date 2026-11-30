# Nom de Code

**Status:** Testing
**Players:** 4-12
**Time:** 20 Minutes
**Genre:** Teams, Word, Social

## Game Overview
Two teams, Red and Blue, race to find their secret agents on a 5x5 grid of words. Each team has a spymaster who sees the key and gives one-word clues; everyone else on the team is an agent who guesses. Find all your agents first to win, and never touch the assassin.

## Rules
1. **Teams:** the game starts on a team screen with players dealt onto Red and Blue and a spymaster picked for each. Anyone can switch teams or take the key; the host can shuffle and presses Start once each team has a spymaster and at least one agent.
2. **The grid:** 25 words. The team that goes first (random) has 9 agents, the other 8. There are 7 bystanders and 1 assassin.
3. **Clue:** the active spymaster types one word and a number (1 to 9). The clue can't be a word on the board, or part of one (no "Fire" while "Firework" is showing).
4. **Point, then guess:** agents tap a word to point at it, so their teammates see everyone's suggestions, then press Guess. A stray tap never guesses.
5. **Outcomes:** your own agent lets you keep going, up to one more guess than the number. A bystander or the other team's agent ends your turn. The assassin ends the game and your team loses.
6. **End turn:** after at least one guess, agents can stop early.
7. **Winning:** the first team with all its agents found wins, even if the last one was found by the other team.

## Components & Architecture
* `NomDeCodeService` (`GameType.NomDeCode`, 13): team setup, dealing the grid from `NomDeCodeWords`, clue checks, pointing, guesses, turn passing and the win. It marks the room finished itself, so the room's round count never ends the game.
* `NomDeCodeGameComponent`: one component for both devices.
  * **Table:** the scoreboard, the current clue and the big grid, with agents' pointers on the cards.
  * **Spymaster's Hand:** the grid with the key tinted in, and the clue box on their turn.
  * **Agent's Hand:** the grid to point at, the Guess and End turn buttons, and the recent clues.
* Without a Table every Hand shows the grid, so the game also plays on phones alone.

## Implementation notes
* Late joiners go to the smaller team. If a spymaster drops mid-game, their teammates get a "Take the key" button; a team left with only its spymaster lets the spymaster guess.
* Scores: each player scores the agents their team found, plus 10 for the winning team, so game history shows who won.
* The whole key is shown once the game ends; cards nobody guessed are faded.
* The key travels to every device in the room's state (only spymaster screens draw it). Per-connection filtering of hidden information is #188.
