# Scatterbrain Game Flow

Everyone gets the same letter and twelve categories, and writes one answer per category before the clock runs out.
Answers nobody else wrote score. Then the table checks the answers together.

## 1. Setup (Lobby)
- **Timer**: the round clock (180 seconds if none is set).
- **Letter Mode**: Normal, Hard or True Random.
- **List**: a numbered list, or a generated one from a seed. The host's list is used first and the lists after it
  follow in later rounds.
- **Rounds**: the room's round count. A game never repeats a letter or a list until it has used them all.

## 2. Writing (`phase = Writing`)
- **Hand**: the answer sheet. Drafts save as you type (`SUBMIT_DRAFT` with the round number).
- **Table**: the letter, the clock, the categories, how many answers each player has written, and how many final
  sheets are in.
- **Host**: Pause, Resume and End writing, from a Hand or the Table. End writing stops the clock for everyone.
- **Buzzer**: when the clock runs out, each Hand gets five seconds to finish the answer it is typing; every other
  field locks. Then the Hand sends its final sheet (`SUBMIT_ANSWERS` with `final: true`).
- **Moving on**: checking starts once every connected Hand has sent its final sheet, or two seconds after the grace
  if one never arrives (its last draft counts). Hands and the Table send `TICK` to nudge the server.

## 3. Checking (`phase = Validation`)
- Every answer is shown with its mark: **Scores**, **Matched** (someone else wrote it too), **Wrong letter**,
  **Thrown out** or **Blank**, and its points. Marks update live as answers are struck or voted on.
- **Host strike**: the host can strike an answer out, or restore it. Not a blank, and not one under a vote.
- **Challenge**: any player can challenge someone else's answer, one at a time. The challenger counts as a vote to
  throw it out. Every connected player votes Keep or Throw out; the vote closes once they all have.
  Most votes wins, and a tie keeps the answer. The host can close a stuck vote with the votes cast so far.
- **Score the round**: the host scores the round once no vote is open. The room's End round does the same, and
  settles an open vote with the votes cast so far.

## 4. Results (`phase = Result`)
- **Hand**: your points this round, your total and place, the standings, and your answers with their marks.
- **Table**: the round's standings and every answer.
- The room's round flow takes over: next round, or the final results after the last round.

## Scoring
- An answer must start with the letter. A leading "the", "a" or "an" is ignored, so "The Beatles" counts for B.
- One point for every word that starts with the letter ("Big Brown Bear" for B scores 3).
- Answers match ignoring case, punctuation and a leading article, and matching answers score nothing.
- Struck or thrown-out answers score nothing, and don't spoil a matching answer someone else wrote.
