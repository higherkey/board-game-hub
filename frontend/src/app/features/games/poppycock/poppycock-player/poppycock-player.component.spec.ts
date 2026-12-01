import { ComponentFixture, TestBed, fakeAsync, flushMicrotasks } from '@angular/core/testing';
import { PoppycockPlayerComponent } from './poppycock-player.component';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { poppyRoom, poppyState, votingState } from '../poppycock.testing';

describe('PoppycockPlayerComponent', () => {
  let fixture: ComponentFixture<PoppycockPlayerComponent>;
  let component: PoppycockPlayerComponent;
  let signalR: { submitGameAction: jasmine.Spy; nextRound: jasmine.Spy; playAgain: jasmine.Spy };

  function show(room: Room, me: string): HTMLElement {
    fixture.componentRef.setInput('myConnectionId', me);
    fixture.componentRef.setInput('isHost', me === 'p1');
    fixture.componentRef.setInput('room', room);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  beforeEach(async () => {
    signalR = {
      submitGameAction: jasmine.createSpy('submitGameAction').and.resolveTo(),
      nextRound: jasmine.createSpy('nextRound').and.resolveTo(),
      playAgain: jasmine.createSpy('playAgain').and.resolveTo()
    };
    await TestBed.configureTestingModule({
      imports: [PoppycockPlayerComponent],
      providers: [GameChromeService, { provide: SignalRService, useValue: signalR }]
    }).compileComponents();
    fixture = TestBed.createComponent(PoppycockPlayerComponent);
    component = fixture.componentInstance;
  });

  afterEach(() => fixture.destroy());

  it('lets a writer send a fake, then shows it with a way to change it', fakeAsync(() => {
    let el = show(poppyRoom(poppyState()), 'p2');
    expect(el.textContent).not.toContain('hoping they will share');
    component.draft = '  A small Scottish boat ';
    fixture.detectChanges();
    (el.querySelector('.poppy-write button[type=submit]') as HTMLButtonElement).click();
    flushMicrotasks();
    expect(signalR.submitGameAction).toHaveBeenCalledWith('SUBMIT_DEFINITION', { definition: 'A small Scottish boat' });

    el = show(poppyRoom(poppyState({ playerSubmissions: { p2: 'A small Scottish boat' } })), 'p2');
    expect(el.querySelector('.poppy-sent-text')!.textContent).toContain('A small Scottish boat');
    (el.querySelector('.poppy-btn--quiet') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(component.draft).toBe('A small Scottish boat');
    expect(el.querySelector('textarea')).not.toBeNull();
  }));

  it('shows the Dasher the answer and the fakes to judge, and lets them open the vote', () => {
    const el = show(poppyRoom(poppyState({ playerSubmissions: { p2: 'To gaze at people eating' } })), 'p1');
    expect(el.querySelector('.poppy-secret-text')!.textContent).toContain('hoping they will share');
    expect(el.querySelector('.poppy-incoming-text')!.textContent).toContain('To gaze at people eating');

    (el.querySelector('.poppy-chip') as HTMLButtonElement).click();
    expect(signalR.submitGameAction).toHaveBeenCalledWith('MARK_SPOT_ON', { playerId: 'p2' });

    const open = el.querySelector('.poppy-btn') as HTMLButtonElement;
    expect(open.textContent).toContain('Open the vote now');
    open.click();
    expect(signalR.submitGameAction).toHaveBeenCalledWith('START_VOTING', {});
  });

  it('tells a spot-on writer they scored and skip the vote', () => {
    const state = poppyState({ playerSubmissions: { p2: 'Staring at food' }, correctSubmissions: ['p2'] });
    const el = show(poppyRoom(state), 'p2');
    expect(el.querySelector('.poppy-big')!.textContent).toContain('Spot on!');
    expect(el.querySelector('.poppy-btn--quiet')).toBeNull();
  });

  it('lets a voter pick any choice but their own, and marks the pick at once', fakeAsync(() => {
    const el = show(poppyRoom(votingState()), 'p2');
    const choices = Array.from(el.querySelectorAll<HTMLButtonElement>('.poppy-choice'));
    expect(choices.length).toBe(3);
    expect(choices[2].disabled).toBeTrue();
    expect(choices[2].textContent).toContain('Yours');

    choices[1].click();
    fixture.detectChanges();
    expect(choices[1].classList).toContain('is-picked');
    flushMicrotasks();
    expect(signalR.submitGameAction).toHaveBeenCalledWith('SUBMIT_VOTE', { votedId: 'REAL' });
  }));

  it('keeps the Dasher out of the vote but lets them reveal early', () => {
    const el = show(poppyRoom(votingState({ votes: { p2: 'REAL' } })), 'p1');
    expect(el.querySelectorAll('.poppy-choice').length).toBe(0);
    expect(el.textContent).toContain("You don't vote as the Dasher");
    (el.querySelector('.poppy-link') as HTMLButtonElement).click();
    expect(signalR.submitGameAction).toHaveBeenCalledWith('REVEAL', {});
  });

  it('shows each player how they did, and gives the host the next round', () => {
    const state = votingState({ phase: 'Result', votes: { p2: 'REAL', p3: 'p2' }, scored: true });
    let el = show(poppyRoom(state, true, { p2: 3 }), 'p2');
    expect(el.textContent).toContain('You found the truth. +2');
    expect(el.textContent).toContain('Your fake fooled 1 player. +1');
    expect(el.querySelector('.poppy-big')!.textContent).toContain('+3 this round');
    expect(el.textContent).toContain('Waiting for Isaac');

    el = show(poppyRoom(state, true, {}), 'p1');
    (el.querySelector('.poppy-btn') as HTMLButtonElement).click();
    expect(signalR.nextRound).toHaveBeenCalled();
  });

  it('fills the room chrome with status, round and scores', () => {
    show(poppyRoom(poppyState()), 'p2');
    const chrome = TestBed.inject(GameChromeService);
    expect(chrome.status()).toBe('Writing fakes: 0 of 2 in');
    expect(chrome.progress()).toBe('Round 1 of 3');
    expect(chrome.rules()).not.toBeNull();
  });
});
