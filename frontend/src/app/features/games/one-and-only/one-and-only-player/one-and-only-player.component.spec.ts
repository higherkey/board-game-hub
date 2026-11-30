import { ComponentFixture, TestBed } from '@angular/core/testing';
import { OneAndOnlyPlayerComponent } from './one-and-only-player.component';
import { OneAndOnlyState } from '../one-and-only.models';
import { oaoRoom, oaoState } from '../one-and-only.testing';

describe('OneAndOnlyPlayerComponent', () => {
  let fixture: ComponentFixture<OneAndOnlyPlayerComponent>;
  let component: OneAndOnlyPlayerComponent;
  let emitted: { type: string; payload?: Record<string, unknown> }[];

  function render(state: OneAndOnlyState, me: string): HTMLElement {
    component.room = oaoRoom(state);
    component.myConnectionId = me;
    component.ngOnChanges();
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [OneAndOnlyPlayerComponent] }).compileComponents();
    fixture = TestBed.createComponent(OneAndOnlyPlayerComponent);
    component = fixture.componentInstance;
    emitted = [];
    component.action.subscribe(e => emitted.push(e));
  });

  it('hides the word from the guesser', () => {
    const el = render(oaoState(), 'p1');
    expect(el.textContent).not.toContain('Elephant');
    expect(el.textContent).toContain("You're guessing");
  });

  it('shows clue givers the word and sends a valid clue', () => {
    const el = render(oaoState(), 'p2');
    expect(el.textContent).toContain('Elephant');
    component.clue = '  Trunk ';
    expect(component.canSend).toBeTrue();
    component.sendClue();
    expect(emitted).toEqual([{ type: 'SUBMIT_CLUE', payload: { clue: 'Trunk' } }]);
  });

  it('explains a clue that is part of the word and will not send it', () => {
    render(oaoState(), 'p2');
    component.clue = 'phant';
    expect(component.problem).toBe('No pieces of the mystery word.');
    component.sendClue();
    expect(emitted).toEqual([]);
  });

  it('lets a clue giver cross out a clue, but not a matched one', () => {
    const state = oaoState({
      phase: 'Checking',
      clues: [
        { playerId: 'p2', text: 'Grey', duplicate: false, struckBy: '' },
        { playerId: 'p3', text: 'Trunk', duplicate: true, struckBy: '' }
      ]
    });
    render(state, 'p2');
    component.toggleStrike(state.clues[1]);
    component.toggleStrike(state.clues[0]);
    component.showClues();
    expect(emitted).toEqual([
      { type: 'STRIKE_CLUE', payload: { playerId: 'p2' } },
      { type: 'SHOW_CLUES' }
    ]);
  });

  it('gives the guesser the clues, a guess and a pass', () => {
    const el = render(oaoState({ phase: 'Guessing', clues: [{ playerId: 'p2', text: 'Trunk', duplicate: false, struckBy: '' }] }), 'p1');
    expect(el.textContent).toContain('Trunk');
    expect(el.textContent).not.toContain('Elephant');
    component.guess = 'Elephant';
    component.sendGuess();
    component.pass();
    expect(emitted).toEqual([
      { type: 'SUBMIT_GUESS', payload: { guess: 'Elephant', isPass: false } },
      { type: 'SUBMIT_GUESS', payload: { guess: '', isPass: true } }
    ]);
  });

  it('clears the boxes for a new card', () => {
    render(oaoState({ turn: 1 }), 'p2');
    component.clue = 'Trunk';
    render(oaoState({ turn: 2 }), 'p2');
    expect(component.clue).toBe('');
  });
});
