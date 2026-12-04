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

  it('asks clue givers to draw when the host has drawing on, and sends the drawing', () => {
    const el = render(oaoState({ drawClues: true }), 'p2');
    expect(el.querySelector('app-canvas-draw')).not.toBeNull();
    expect(el.querySelector('#oao-clue')).toBeNull();
    expect(component.canSend).toBeFalse();
    component.drawing = 'data:image/png;base64,iVBORw0KGgo=';
    expect(component.canSend).toBeTrue();
    component.sendClue();
    expect(emitted).toEqual([{ type: 'SUBMIT_CLUE', payload: { drawing: 'data:image/png;base64,iVBORw0KGgo=' } }]);
  });

  it('shows the guesser a drawn clue as a picture, not as text', () => {
    const state = oaoState({
      phase: 'Guessing',
      drawClues: true,
      clues: [{ playerId: 'p2', text: '', drawing: 'data:image/png;base64,AAAA', duplicate: false, struckBy: '' }]
    });
    const el = render(state, 'p1');
    const art = el.querySelector<HTMLImageElement>('img.oao-clue-art');
    expect(art?.getAttribute('src')).toBe('data:image/png;base64,AAAA');
    expect(art?.alt).toBe('Drawing by Grandma');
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

  describe('picking one of five words', () => {
    const picking = () => oaoState({ phase: 'Picking', word: '', pickedNumber: 0 });

    it('lets the guesser pick a number without showing any word', () => {
      const el = render(picking(), 'p1');
      const buttons = [...el.querySelectorAll<HTMLButtonElement>('.oao-pick')];
      expect(buttons.map(b => b.textContent?.trim())).toEqual(['1', '2', '3', '4', '5']);
      for (const word of picking().options!) expect(el.textContent).not.toContain(word);

      buttons[3].click();
      expect(emitted).toEqual([{ type: 'PICK_WORD', payload: { number: 4, turn: 1 } }]);
    });

    it('tells clue givers to wait, and lets them pick when the guesser is away', () => {
      let el = render(picking(), 'p2');
      expect(el.textContent).toContain('Picking a word');
      expect(el.querySelector('.oao-pick')).toBeNull();
      expect(el.textContent).not.toContain('pick for them');

      const room = oaoRoom(picking());
      (room.players.find(p => p.connectionId === 'p1') as { isConnected?: boolean }).isConnected = false;
      component.room = room;
      component.ngOnChanges();
      fixture.detectChanges();
      el = fixture.nativeElement;
      [...el.querySelectorAll<HTMLButtonElement>('button')].find(b => b.textContent?.includes('pick for them'))!.click();
      expect(emitted).toEqual([{ type: 'PICK_WORD', payload: { turn: 1 } }]);
    });

    it('shows clue givers which number was picked', () => {
      const el = render(oaoState(), 'p2');
      expect(el.textContent).toContain('picked #3');
      expect(el.textContent).toContain('Elephant');
    });
  });

  describe('host approval while checking', () => {
    const checking = (clues: OneAndOnlyState['clues']) =>
      oaoState({ phase: 'Checking', approvers: ['p2'], clues });
    const clue = (playerId: string, text: string, extra: Partial<OneAndOnlyState['clues'][number]> = {}) =>
      ({ playerId, text, duplicate: false, struckBy: '', proposedBy: '', ...extra });

    it('lets a clue giver ask the host, and hides Show from them', () => {
      const el = render(checking([clue('p2', 'Trunk'), clue('p3', 'Tusk')]), 'p3');
      expect(el.textContent).toContain('ask Grandma');
      expect([...el.querySelectorAll('button')].some(b => b.textContent?.includes('Show'))).toBeFalse();
      expect(el.textContent).toContain('Waiting for');

      el.querySelector<HTMLButtonElement>('.oao-check-item')!.click();
      expect(emitted).toEqual([{ type: 'STRIKE_CLUE', payload: { playerId: 'p2' } }]);
    });

    it('locks clues the host crossed out or someone else asked about', () => {
      const el = render(checking([clue('p2', 'Trunk', { struckBy: 'p2' }), clue('p4', 'Tusk', { proposedBy: 'p4' })]), 'p3');
      const items = [...el.querySelectorAll<HTMLButtonElement>('.oao-check-item')];
      expect(items.every(b => b.disabled)).toBeTrue();
    });

    it('gives the host Cross out and Keep it for each request, plus Show', () => {
      const el = render(checking([clue('p2', 'Trunk'), clue('p3', 'Tusk', { proposedBy: 'p3' })]), 'p2');
      const review = el.querySelector('.oao-review')!;
      expect(review).toBeTruthy();
      const [crossOut, keep] = [...review.querySelectorAll<HTMLButtonElement>('button')];
      crossOut.click();
      keep.click();
      expect(emitted).toEqual([
        { type: 'REVIEW_STRIKE', payload: { playerId: 'p3', approve: true } },
        { type: 'REVIEW_STRIKE', payload: { playerId: 'p3', approve: false } }
      ]);
      expect(el.textContent).toContain('1 request is waiting');
      expect([...el.querySelectorAll('button')].some(b => b.textContent?.includes('Show'))).toBeTrue();
    });
  });
});
