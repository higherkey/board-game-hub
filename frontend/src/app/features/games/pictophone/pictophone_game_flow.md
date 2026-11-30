# Pictophone Game Flow

Matches `PictophoneService.cs`.

1. **Prompting**: every seated Hand writes a prompt. A Table screen holds no book.
2. **Drawing / Guessing**: books move one seat on after each page, in the order the table sat down. An even table keeps its books for the first drawing, so owners draw their own prompt and every book ends on a guess. Drawing gets the room timer; writing gets half of it, at least 30 seconds.
3. **Time up**: phones hand in what they have at 0. After a 3.5 second grace any client's `TICK` makes the server hand in drafts (or a blank page) for anyone still missing. The host can also move on early.
4. **Reveal**: the host steps through every book page by page (`REVEAL_NEXT`, `REVEAL_PREVIOUS`). Players star pages they love, not their own; each star is a point for the page's author.
5. **GameOver**: the host finishes from the last page (`FINISH`). The Table shows the favourite page and the stars.

The host's End round from the game menu hands everyone's pages in and jumps to the reveal; during the reveal it ends the game.
