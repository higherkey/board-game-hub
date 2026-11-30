import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PoppycockBoardComponent } from './poppycock-board.component';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { poppyRoom, poppyState, votingState } from '../poppycock.testing';

describe('PoppycockBoardComponent', () => {
  let fixture: ComponentFixture<PoppycockBoardComponent>;
  let signalR: jasmine.SpyObj<SignalRService>;

  function show(room: Room, isHost = false): HTMLElement {
    fixture.componentRef.setInput('room', room);
    fixture.componentRef.setInput('isHost', isHost);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  beforeEach(() => {
    signalR = jasmine.createSpyObj<SignalRService>('SignalRService', ['sendGameAction', 'nextRound', 'playAgain']);
    TestBed.configureTestingModule({
      imports: [PoppycockBoardComponent],
      providers: [{ provide: SignalRService, useValue: signalR }]
    });
    fixture = TestBed.createComponent(PoppycockBoardComponent);
  });

  it('shows the prompt and who has written, but never the real answer or the fakes', () => {
    const el = show(poppyRoom(poppyState({ playerSubmissions: { p2: 'A small Scottish boat' } })));
    expect(el.querySelector('.poppy-word')!.textContent).toContain('Groke');
    expect(el.textContent).toContain('Isaac is the Dasher');
    expect(el.querySelectorAll('.poppy-seat').length).toBe(2);
    expect(el.querySelectorAll('.poppy-seat.is-done').length).toBe(1);
    expect(el.textContent).not.toContain('hoping they will share');
    expect(el.textContent).not.toContain('Scottish boat');
  });

  it('asks the Dasher to open the vote once everyone has written, and lets a host Table do it', () => {
    const el = show(poppyRoom(poppyState({ playerSubmissions: { p2: 'A boat', p3: 'A hat' } })), true);
    expect(el.querySelector('.poppy-callout')!.textContent).toContain('Isaac, open the vote');
    (el.querySelector('.poppy-btn') as HTMLButtonElement).click();
    expect(signalR.sendGameAction).toHaveBeenCalledWith('START_VOTING', {});
  });

  it('lists the shuffled choices with letters while everyone votes', () => {
    const el = show(poppyRoom(votingState({ votes: { p2: 'REAL' } })));
    const options = Array.from(el.querySelectorAll('.poppy-option'));
    expect(options.map(o => o.querySelector('.poppy-letter')!.textContent!.trim())).toEqual(['A', 'B', 'C']);
    expect(options[1].textContent).toContain('hoping they will share');
    expect(el.querySelectorAll('.poppy-seat.is-done').length).toBe(1);
    expect(el.textContent).not.toContain('Fooled');
  });

  it('reveals the truth, every fake and its author, and the round points', () => {
    const state = votingState({ phase: 'Result', votes: { p2: 'p3', p3: 'p2' }, dasherBonus: true, scored: true });
    const el = show(poppyRoom(state, true, { p1: 3, p2: 1, p3: 1 }), true);
    expect(el.querySelector('.poppy-truth')!.textContent).toContain('Nobody picked it');
    expect(el.querySelectorAll('.poppy-fake').length).toBe(2);
    expect(el.textContent).toContain('By Mia');
    expect(el.textContent).toContain('Fooled Grandma');
    expect(el.textContent).toContain('Isaac scores for the Dasher');
    expect(el.querySelectorAll('.poppy-points li').length).toBe(3);
    (el.querySelector('.poppy-btn') as HTMLButtonElement).click();
    expect(signalR.nextRound).toHaveBeenCalled();
  });

  it('offers Play again on the last round', () => {
    const room = { ...poppyRoom(votingState({ phase: 'Result' })), resultPhase: 'GameOver' } as Room;
    const el = show(room, true);
    expect(el.querySelector('.poppy-btn')!.textContent).toContain('Play again');
  });
});
