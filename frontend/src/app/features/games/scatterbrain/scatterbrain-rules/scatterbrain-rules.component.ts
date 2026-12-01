import { ChangeDetectionStrategy, Component } from '@angular/core';

/** The rules sheet, shared by the Table and the Hand. */
@Component({
  selector: 'app-scatterbrain-rules',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p>Everyone gets the same letter and twelve categories. Before the clock runs out, write one answer for each category that starts with the letter.</p>
    <p><strong>Scoring:</strong> an answer scores only if nobody else wrote the same thing. It gets a point for every word that starts with the letter, so "Big Brown Bear" for B is 3 points. A leading "The", "A" or "An" doesn't count, so "The Beatles" works for B.</p>
    <p><strong>Checking:</strong> when time is up, everyone's answers are shown. Tap Challenge on an answer you think doesn't fit, and everyone votes. More "Throw out" votes than "Keep" votes strikes it, and a tie keeps it. The host can also strike an answer straight away.</p>
    <p>Your answers save as you type. When time is up you get five seconds to finish the answer you're typing. Most points after the last round wins.</p>
  `
})
export class ScatterbrainRulesComponent {}
