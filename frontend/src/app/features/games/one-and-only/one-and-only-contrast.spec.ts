import { TestBed } from '@angular/core/testing';
import { OneAndOnlyBoardComponent } from './one-and-only-board/one-and-only-board.component';
import { OneAndOnlyPlayerComponent } from './one-and-only-player/one-and-only-player.component';
import { OneAndOnlyClue, OneAndOnlyState } from './one-and-only.models';
import { oaoRoom, oaoState } from './one-and-only.testing';

/*
 * Rendered-contrast guard. The global stylesheet is loaded in tests, so this catches page-level rules
 * (such as the global heading colour) overriding One & Only's dark stage. Floors are WCAG 2.2 AA;
 * the palette's APCA scores are documented on the tokens in one-and-only.scss.
 */
const ctx = document.createElement('canvas').getContext('2d', { willReadFrequently: true })!;

function rgba(css: string): [number, number, number, number] {
  ctx.clearRect(0, 0, 1, 1);
  ctx.fillStyle = '#000';
  ctx.fillStyle = css;
  ctx.fillRect(0, 0, 1, 1);
  const [r, g, b, a] = ctx.getImageData(0, 0, 1, 1).data;
  return [r, g, b, a / 255];
}

function luminance([r, g, b]: number[]): number {
  const lin = (c: number) => { c /= 255; return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4; };
  return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
}

/** The first opaque background behind an element. */
function backgroundOf(el: Element | null): number[] {
  for (; el; el = el.parentElement) {
    const [r, g, b, a] = rgba(getComputedStyle(el).backgroundColor);
    if (a > 0.95) return [r, g, b];
  }
  return [255, 255, 255];
}

function failures(root: HTMLElement): string[] {
  const out: string[] = [];
  root.querySelectorAll<HTMLElement>('*').forEach(el => {
    const ownText = [...el.childNodes].some(n => n.nodeType === Node.TEXT_NODE && n.textContent!.trim());
    if (!ownText || el.closest('.sr-only, .oao-paused') || !el.getClientRects().length) return;
    const style = getComputedStyle(el);
    const [r, g, b] = rgba(style.color);
    const bg = backgroundOf(el);
    const [hi, lo] = [luminance([r, g, b]), luminance(bg)].sort((x, y) => y - x);
    const ratio = (hi + 0.05) / (lo + 0.05);
    const px = parseFloat(style.fontSize);
    const large = px >= 24 || (px >= 18.66 && Number(style.fontWeight) >= 700);
    const floor = large ? 3 : 4.5;
    if (ratio < floor) out.push(`${el.tagName.toLowerCase()}.${el.className} "${el.textContent!.trim().slice(0, 30)}" ${ratio.toFixed(2)}:1 < ${floor}`);
  });
  return out;
}

const clues: OneAndOnlyClue[] = [
  { playerId: 'p2', text: 'Trunk', duplicate: false, struckBy: '' },
  { playerId: 'p3', text: 'Trunk', duplicate: true, struckBy: '' }
];

const asked: OneAndOnlyClue[] = [
  { playerId: 'p2', text: 'Trunk', duplicate: false, struckBy: '', proposedBy: 'p3' },
  { playerId: 'p3', text: 'Grey', duplicate: false, struckBy: 'p2', proposedBy: '' }
];

const phases: [string, Partial<OneAndOnlyState>][] = [
  ['Picking', { phase: 'Picking', word: '', pickedNumber: 0 }],
  ['Checking with a host approving', { phase: 'Checking', clues: asked, approvers: ['p2'] }],
  ['Writing', { clues: [clues[0]] }],
  ['Checking', { phase: 'Checking', clues }],
  ['Guessing', { phase: 'Guessing', clues }],
  ['Reveal (wrong)', { phase: 'Reveal', clues, result: 'Wrong', guess: 'Mouse', burnedCard: true }],
  ['Reveal (right)', { phase: 'Reveal', clues, result: 'Correct', guess: 'Elephant' }],
  ['Game over', { phase: 'GameOver', correct: 3, history: [
    { word: 'Elephant', guesserId: 'p1', guess: 'Elephant', result: 'Correct', cluesShown: 2 },
    { word: 'Piano', guesserId: 'p2', guess: 'Organ', result: 'Wrong', cluesShown: 1 },
    { word: 'Moon', guesserId: 'p3', guess: '', result: 'Passed', cluesShown: 0 }
  ] }]
];

describe('One & Only rendered contrast', () => {
  beforeEach(() => TestBed.configureTestingModule({ imports: [OneAndOnlyBoardComponent, OneAndOnlyPlayerComponent] }));

  for (const [label, overrides] of phases) {
    it(`Table text meets WCAG AA during ${label}`, () => {
      const fixture = TestBed.createComponent(OneAndOnlyBoardComponent);
      fixture.componentInstance.room = oaoRoom(oaoState(overrides));
      fixture.detectChanges();
      expect(failures(fixture.nativeElement)).toEqual([]);
    });

    for (const me of ['p1', 'p2']) {
      it(`Hand text meets WCAG AA during ${label} as ${me === 'p1' ? 'the guesser' : 'a clue giver'}`, () => {
        const fixture = TestBed.createComponent(OneAndOnlyPlayerComponent);
        fixture.componentInstance.room = oaoRoom(oaoState(overrides));
        fixture.componentInstance.myConnectionId = me;
        fixture.componentInstance.ngOnChanges();
        fixture.detectChanges();
        expect(failures(fixture.nativeElement)).toEqual([]);
      });
    }
  }
});
