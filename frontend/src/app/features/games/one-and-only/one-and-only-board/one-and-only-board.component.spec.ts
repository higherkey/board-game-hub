import { ComponentFixture, TestBed } from '@angular/core/testing';
import { OneAndOnlyBoardComponent } from './one-and-only-board.component';
import { OneAndOnlyState } from '../one-and-only.models';
import { oaoRoom, oaoState } from '../one-and-only.testing';

describe('OneAndOnlyBoardComponent', () => {
  let fixture: ComponentFixture<OneAndOnlyBoardComponent>;
  let component: OneAndOnlyBoardComponent;

  function render(state: OneAndOnlyState): HTMLElement {
    component.room = oaoRoom(state);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [OneAndOnlyBoardComponent] }).compileComponents();
    fixture = TestBed.createComponent(OneAndOnlyBoardComponent);
    component = fixture.componentInstance;
  });

  it('never shows the word while the guesser can see the TV', () => {
    for (const phase of ['Writing', 'Checking', 'Guessing'] as const) {
      const el = render(oaoState({ phase, clues: [{ playerId: 'p2', text: 'Trunk', duplicate: false, struckBy: '' }] }));
      expect(el.textContent).not.toContain('Elephant');
    }
  });

  it('shows who is guessing and who has written', () => {
    const el = render(oaoState({ clues: [{ playerId: 'p2', text: 'Trunk', duplicate: false, struckBy: '' }] }));
    expect(el.textContent).toContain('Isaac');
    const done = el.querySelectorAll('.oao-writers .is-done');
    expect(done.length).toBe(1);
    expect(done[0].textContent).toContain('Grandma');
  });

  it('shows only the surviving clues while guessing', () => {
    const el = render(oaoState({
      phase: 'Guessing',
      clues: [
        { playerId: 'p2', text: 'Trunk', duplicate: false, struckBy: '' },
        { playerId: 'p3', text: 'Peanut', duplicate: false, struckBy: 'p2' }
      ]
    }));
    const clues = Array.from(el.querySelectorAll('.oao-clues .oao-clue-text')).map(e => e.textContent?.trim());
    expect(clues).toEqual(['Trunk']);
    expect(el.textContent).toContain('1 clue was crossed out');
  });

  it('reveals the word and moves on with the current turn', () => {
    const emitted: unknown[] = [];
    component.action.subscribe(e => emitted.push(e));
    const el = render(oaoState({ phase: 'Reveal', result: 'Correct', turn: 4, cardsUsed: 1 }));
    expect(el.textContent).toContain('Elephant');
    (el.querySelector('.oao-btn') as HTMLButtonElement).click();
    expect(emitted).toEqual([{ type: 'NEXT_WORD', payload: { turn: 4 } }]);
  });

  it('shows the final score', () => {
    const el = render(oaoState({
      phase: 'GameOver', correct: 4, totalCards: 5,
      history: [{ word: 'Elephant', guesserId: 'p1', guess: 'Elephant', result: 'Correct', cluesShown: 2 }]
    }));
    expect(el.textContent).toContain('4 of 5');
    expect(el.textContent).toContain('Amazing teamwork');
  });
});
