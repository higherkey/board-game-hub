# Breaking News: live broadcast redesign (draft for review)

Breaking News stops being a fill-in-the-blanks game. The story goes on air almost at once and the
**writers sabotage the script while the anchor reads it live**. The anchor's job is to keep a
straight face and keep the broadcast going. Everyone else's job is to make that impossible.

Status: design for review. Nothing here is built yet. Decisions marked **(decide)** need an answer.

---

## 1. One story, start to finish

| Step | Length | Table (TV) | Anchor's phone | Writers' phones |
|---|---|---|---|---|
| **Format reveal** | ~8 s | This story's format and rule, e.g. *"Caveman Hour: one-syllable words only"* | Same, plus "You're on air in 20 s" | Same. Sometimes writers **vote between two formats** instead |
| **Pre-edit** | ~20 s | "Writers are tampering…" with a countdown | Waits (can't see the script) | Fill a few starter blanks and queue one Breaking interrupt |
| **On air** | 60-120 s | The teleprompter: auto-scrolling, big white on black, sabotage animated in | The same teleprompter, full screen | The live edit desk (below) |
| **Wrap** | ~20 s | Replay highlights, kudos rain | Kudos and the vote | Kudos and the vote |
| **Standings** | ~6 s | Scores | Scores | Scores |

The anchor seat moves on each story. The host's Rounds setting is how many stories are played.

## 2. The teleprompter (anchor's phone and the TV)

- **Classic look:** white on black, large type (anchor ~2.25rem, TV ~4rem), current line on a centre band, read lines fading up. It looks like a real autocue.
- **Auto-scroll:** a steady base speed (host setting: slow / normal / fast). The anchor can't stall.
- **Runway:** there's only so much script. Scroll too fast and the script runs out: **dead air**. The anchor has to ad-lib until the next line arrives, and the TV shows a DEAD AIR banner. Too slow can be just as bad: a backlog piles up and the next sabotage lands on top of it. This is why speed changes are a weapon.
- **Sabotage looks fun and distinct, but stays readable:** every edit is animated in its own style (see §4). All of them stay on the black background at full contrast, using colour, motion and a label rather than fading.

## 3. Sabotage: what writers can do live

Writers share a **sabotage meter** that refills over time and when the anchor slips (§6). Each action costs from it, so nobody can spam and everyone gets turns. **(decide: per-writer budget instead of a shared meter?)**

| Sabotage | What it does | Cost |
|---|---|---|
| **Fill a blank** | Highlighted blanks in the next few lines are open; first writer to fill one locks it. Unfilled blanks get the newsroom's spare word | Free |
| **Swap a word** | Tap any word in an unread line and type a replacement, like a word game rewriting a sentence. The swap glitches in | Low |
| **Breaking interrupt** | Drop a whole BREAKING line right after the current one: red banner, siren slide-in | Medium |
| **Stage direction** | A cue the anchor must act out on the next line: *(whispering)*, *(in a pirate voice)*, *(holding back tears)*. Pick from a list or write your own | Medium |
| **Speed up** | Teleprompter runs at 1.5x for 10 s. Shows *TECHNICAL DIFFICULTIES* | High |
| **Slow down** | 0.6x for 10 s: the anchor must fill time | High |

Writers see the upcoming script (the anchor never does), with tappable words and blanks. Edits
lock once the line is three lines from being read, so the TV never shows a line changing as it's spoken.

## 4. Events: the newsroom throws curveballs

Every 15-25 s, a **random event** pops up on one or two writers' phones with a short timer (8-10 s).
Not every event every story: each story draws a handful from a larger pool.

- **Type-in:** *"The weather lady quit. Type tomorrow's forecast in 3 words"* → becomes a line.
- **Choose one:** *"Sponsor break: pick a product"* (three silly options) → becomes a sponsored line.
- **Quick vote:** *"The anchor's mic picked something up. What did they really say?"* (two options) → the winner gets read next.
- **Wild cards:** *Teleprompter glitch* (next line shown backwards on the TV only), *Live caller* (a writer's message read as a viewer question), *Mirror mode* (anchor must repeat the last line in a new accent).

Triggered events (§6) use the same pool but fire on the anchor's slip-ups instead of the clock.

## 5. Formats: every story plays differently

Each story has a **format**: one restriction the anchor must follow, plus one twist to the rules.
The game assigns it, or sometimes the writers vote between two. **(decide: should the anchor ever get a pick?)**

| Format | Anchor's restriction | Twist |
|---|---|---|
| Caveman Hour | One-syllable words only when ad-libbing | Swaps are free |
| Taboo Desk | Can't say one word (shown to writers, not the anchor) | Writers try to sneak it in |
| Whisper Report | Whole story whispered | Stage directions cost double |
| Rhyme Time | Ad-libs must rhyme with the last line | Breaking interrupts are free |
| Speed Desk | Base speed fast | Slow-downs cost half |
| Straight News | No restriction | More events |

Six to start, with more added later. No format repeats until all have been played.

## 6. Slips and triggers

- **Slip!** Any writer taps **Slip!** when the anchor breaks the rule: laughs, says the taboo word, uses a long word in Caveman Hour, and so on.
- **Confirmation:** if more than half the writers tap within 3 s, it counts. The TV flashes the slip, the sabotage meter refills, and a **triggered event** goes out.
- **Anchor's counter:** the anchor sees "Slips: 2" and loses straight-face points for each one.
- **Grace:** one free slip per story, so the first laugh is fun rather than a punishment. **(decide)**

## 7. Kudos and scoring

Both live reactions and an end-of-story vote, as agreed.

- **Live laughs:** while a line is on air, anyone not responsible for it taps a laugh button. Laughs score the writer who sabotaged that line (10 points per laugh, capped per line).
- **Kudos:** after the story, everyone gives the anchor kudos chips: **Good TV voice**, **Great execution**, **Best save**, **Never cracked**. Each kudos is worth 50 points, and the TV shows them raining in.
- **The vote:** everyone votes for the **Saboteur of the story** (100 points per vote, not yourself).
- **Anchor:** 50 points per kudos, plus a bonus for slips under the grace, minus 25 per confirmed slip beyond it.

## 8. Table vs Hand

- **Table:** the broadcast as the audience sees it. Teleprompter, sabotage animations, BREAKING banners, slip flashes, dead air, kudos rain. It never shows a writer's draft or the queued edits.
- **Anchor's Hand:** the teleprompter only, with their format reminder and slip count. No edit desk, so they can't see what's coming.
- **Writers' Hands:** the edit desk (upcoming lines, blanks, swaps, sabotage buttons with meter costs), event pop-ups, **Slip!** and **Laugh** buttons.

## 9. Server model (sketch)

- The phases above replace today's `Writing → Broadcast → Voting`: `FormatReveal → PreEdit → OnAir → Wrap → Standings`.
- **Server clock:** the server owns `ScrollStartedAt`, `Speed` and a list of speed segments. Every device computes the scroll position from the shared server clock (already synced for round timers), so the TV and the phones stay in step without streaming positions.
- **Edits:** stored as an append-only `Edits` list (`lineId`, `wordIndex`, `kind`, `text`, `authorId`, `appliedAt`). Lines lock by position, and the server rejects edits to locked lines.
- **Events:** `ActiveEvents` with target writer, expiry and result. Driven by the existing `TICK` nudge plus slip triggers.
- **Meter, slips, laughs and kudos:** counters on the state. Scores fold into the existing `Points`.
- Scripts gain marked **edit points** (suggested swap words, stage-direction slots) alongside blanks. The twelve existing scripts can be extended rather than rewritten.

## 10. Delivery plan

Each phase is playable on its own and goes in as its own PR:

1. **On air core:** auto-scroll teleprompter on Table and anchor, pre-edit with blanks, live blanks, word swaps, Breaking interrupts, end vote. Replaces the current game.
2. **Speed and dead air:** speed-up and slow-down sabotage, the runway, dead air, the sabotage meter.
3. **Formats and slips:** the six formats, writers voting on formats, Slip! and triggered events.
4. **Events and kudos:** the event pool, live laughs, kudos chips, the wrap replay.
5. **Polish:** stage directions with custom text, sound cues, more scripts and formats.

## Open questions

1. Shared sabotage meter for all writers, or a personal budget each? (Shared encourages teamwork; personal is fairer.)
2. Should the anchor ever choose the format, or only writers and the game?
3. One free slip per story, or none?
4. Is a 3-line edit lock right, or should edits be allowed closer to the reading line for more chaos (with the risk of the TV changing a line mid-read)?
5. Keep the twelve current scripts and extend them with edit points, or write new scripts designed for live sabotage?
