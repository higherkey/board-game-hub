import { ComponentFixture, TestBed, discardPeriodicTasks, fakeAsync, flushMicrotasks } from '@angular/core/testing';
import { PictureBingoHandComponent } from './picture-bingo-hand.component';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { T0, bingoRoom, bingoState, iso } from '../picture-bingo.testing';
import { PictureBingoState } from '../picture-bingo.models';

describe('PictureBingoHandComponent', () => {
  let fixture: ComponentFixture<PictureBingoHandComponent>;
  let component: PictureBingoHandComponent;
  let signalR: { sendGameAction: jasmine.Spy; submitGameAction: jasmine.Spy };

  function show(state: PictureBingoState, room: Room = bingoRoom(state)): HTMLElement {
    fixture.componentRef.setInput('room', room);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const squares = () => Array.from((fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('.bingo-square'));

  beforeEach(async () => {
    signalR = {
      sendGameAction: jasmine.createSpy('sendGameAction'),
      submitGameAction: jasmine.createSpy('submitGameAction').and.resolveTo()
    };
    await TestBed.configureTestingModule({
      imports: [PictureBingoHandComponent],
      providers: [GameChromeService, { provide: SignalRService, useValue: signalR }]
    }).compileComponents();
    fixture = TestBed.createComponent(PictureBingoHandComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('myConnectionId', 'p1');
  });

  afterEach(() => fixture.destroy());

  it('shows my 16 pictures and the round shape, and fills the room chrome', () => {
    const el = show(bingoState());
    expect(squares().length).toBe(16);
    expect(squares()[0].getAttribute('aria-label')).toBe('Dog');
    expect(el.querySelector('.bingo-now-shape')!.textContent).toContain('A line');
    const chrome = TestBed.inject(GameChromeService);
    expect(chrome.status()).toBe('Find a line');
    expect(chrome.scores()!.length).toBe(2);
    expect(chrome.rules()).not.toBeNull();
  });

  it('marks a called picture at once and sends the tap', fakeAsync(() => {
    show(bingoState());
    squares()[0].click();
    flushMicrotasks();
    expect(signalR.submitGameAction).toHaveBeenCalledWith('MARK', { index: 0 });
    expect(component.isMarked(0)).toBeTrue();
    fixture.detectChanges();
    expect(squares()[0].classList).toContain('is-marked');
    expect(squares()[0].getAttribute('aria-label')).toBe('Dog, marked');
    discardPeriodicTasks();
  }));

  it('lets the server decide on an uncalled picture, and rests after the server says no', fakeAsync(() => {
    const state = bingoState();
    show(state);
    component.mark(5);
    flushMicrotasks();
    expect(signalR.submitGameAction).toHaveBeenCalledWith('MARK', { index: 5 });
    expect(component.isMarked(5)).toBeFalse();

    state.cards['p1'].oopsUntil = iso(Date.now() + 2000);
    component.tick();
    fixture.detectChanges();
    expect(component.resting).toBeTrue();
    expect(component.canMark).toBeFalse();
    expect((fixture.nativeElement as HTMLElement).querySelector('.bingo-rest')).not.toBeNull();
    component.tick(Date.now() + 3000);
    expect(component.resting).toBeFalse();
    discardPeriodicTasks();
  }));

  it('undoes a tap that did not reach the game', fakeAsync(() => {
    signalR.submitGameAction.and.rejectWith(new Error('offline'));
    show(bingoState());
    component.mark(0);
    flushMicrotasks();
    expect(component.isMarked(0)).toBeFalse();
    expect(component.error).toContain('connection');
    discardPeriodicTasks();
  }));

  it('offers a golden wild mark, and lets a tie still count just after a bingo', () => {
    const state = bingoState();
    state.cards['p1'].wildMarks = 1;
    expect(show(state).querySelector('.bingo-wild')).not.toBeNull();

    show(bingoState({ phase: 'RoundOver', roundWinnerIds: ['p2'], tieGraceUntil: iso(Date.now() + 3000) }));
    expect(component.canMark).toBeTrue();
    expect((fixture.nativeElement as HTMLElement).querySelector('.bingo-announce')!.textContent).toContain('Bingo for Mia and Grandma');
    show(bingoState({ phase: 'RoundOver', roundWinnerIds: ['p2'], tieGraceUntil: iso(0) }));
    expect(component.canMark).toBeFalse();
  });

  it('celebrates my bingo and the end of the game', () => {
    expect(show(bingoState({ phase: 'RoundOver', roundWinnerIds: ['p1'] })).querySelector('.bingo-burst')!.textContent).toContain('Bingo!');
    expect(show(bingoState({ phase: 'RoundOver', round: 3 })).querySelector('.bingo-announce')!.textContent).toContain('No bingo');
    const el = show(bingoState({ phase: 'GameOver', winnerIds: ['p1'] }));
    expect(el.querySelector('.bingo-announce.is-final')!.textContent).toContain('You');
    expect(el.querySelector('.bingo-announce.is-final')!.textContent).toContain('win!');
    expect(component.canMark).toBeFalse();
  });

  it('adds, changes and removes a buddy, who gets the bigger pictures', () => {
    show(bingoState());
    component.editBuddy();
    component.buddyDraft = '  Mia ';
    component.saveBuddy();
    expect(signalR.sendGameAction).toHaveBeenCalledWith('SET_BUDDY', { name: 'Mia' });

    const state = bingoState();
    state.cards['p1'].buddyName = 'Mia';
    const el = show(state);
    expect(el.querySelector('.bingo-hand.has-buddy')).not.toBeNull();
    expect(el.querySelector('.bingo-buddy-name')!.textContent).toContain('Mia');
    component.removeBuddy();
    expect(signalR.sendGameAction).toHaveBeenCalledWith('SET_BUDDY', { name: '' });
  });

  it('asks for a card when I arrive late, once', () => {
    fixture.componentRef.setInput('myConnectionId', 'late');
    show(bingoState());
    show(bingoState({ callNumber: 2 }));
    expect(signalR.sendGameAction.calls.allArgs().filter(a => a[0] === 'JOIN').length).toBe(1);
    expect((fixture.nativeElement as HTMLElement).querySelector('.bingo-join')).not.toBeNull();
    component.join();
    expect(signalR.sendGameAction.calls.allArgs().filter(a => a[0] === 'JOIN').length).toBe(2);
  });

  it('keeps the calls coming when there is no Table, from the first phone only', () => {
    const state = bingoState({ nextCallAt: iso(T0) });
    show(state, bingoRoom(state, false));
    component.tick(T0 + 100);
    expect(signalR.sendGameAction).toHaveBeenCalledWith('NEXT_CALL', { callNumber: 1 });

    signalR.sendGameAction.calls.reset();
    show(state, bingoRoom(state, true));
    component.tick(T0 + 5000);
    expect(signalR.sendGameAction).not.toHaveBeenCalled();
  });
});
