import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PictureBingoTableComponent } from './picture-bingo-table.component';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { SignalRService } from '../../../../services/signalr.service';
import { T0, bingoRoom, bingoState, iso } from '../picture-bingo.testing';
import { PictureBingoState } from '../picture-bingo.models';

describe('PictureBingoTableComponent', () => {
  let fixture: ComponentFixture<PictureBingoTableComponent>;
  let component: PictureBingoTableComponent;
  let signalR: { sendGameAction: jasmine.Spy };

  function show(state: PictureBingoState): HTMLElement {
    fixture.componentRef.setInput('room', bingoRoom(state));
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  beforeEach(async () => {
    signalR = { sendGameAction: jasmine.createSpy('sendGameAction') };
    await TestBed.configureTestingModule({
      imports: [PictureBingoTableComponent],
      providers: [GameChromeService, { provide: SignalRService, useValue: signalR }]
    }).compileComponents();
    fixture = TestBed.createComponent(PictureBingoTableComponent);
    component = fixture.componentInstance;
    fixture.componentRef.setInput('myConnectionId', 'tv');
  });

  afterEach(() => fixture.destroy());

  it('shows the called picture, the shape and the scores, and fills the room chrome', () => {
    const el = show(bingoState({ calls: ['cat', 'dog'], callNumber: 2 }));
    expect(el.querySelector('.bingo-call-name')!.textContent).toContain('Dog');
    expect(el.querySelector('.bingo-shape .bingo-label')!.textContent).toContain('A line');
    expect(el.querySelectorAll('.bingo-shape-grid .is-on').length).toBe(4);
    expect(el.querySelectorAll('.bingo-history li').length).toBe(1);
    expect(el.querySelector('app-tableau-ring')!.textContent).toContain('Mia and Grandma');
    const chrome = TestBed.inject(GameChromeService);
    expect(chrome.status()).toBe('Find a line');
    expect(chrome.progress()).toBe('Round 1 of 3');
    expect(chrome.rules()).not.toBeNull();
    expect(chrome.ended()).toBeFalse();
  });

  it('waits for the first call, and glows for a golden one', () => {
    expect(show(bingoState({ calls: [], callNumber: 0, currentCall: '' })).querySelector('.bingo-ready')).not.toBeNull();
    const el = show(bingoState({ currentCallGolden: true, callNumber: 2 }));
    expect(el.querySelector('.bingo-call.is-golden')).not.toBeNull();
    expect(el.querySelector('.bingo-call-golden')!.textContent).toContain('Mark any square');
  });

  it('shows the other shapes', () => {
    const el = show(bingoState({ shape: 'BigX', round: 3 }));
    expect(el.querySelectorAll('.bingo-shape-grid .is-on').length).toBe(8);
    expect(component.shape.label).toBe('Big X');
  });

  it('announces a bingo, no bingo, and the winner', () => {
    expect(show(bingoState({ phase: 'RoundOver', roundWinnerIds: ['p2'] })).querySelector('.bingo-announce')!.textContent)
      .toContain('Mia and Grandma');
    expect(show(bingoState({ phase: 'RoundOver' })).querySelector('.bingo-announce')!.textContent).toContain('No bingo');
    const el = show(bingoState({ phase: 'GameOver', winnerIds: ['p1'] }));
    expect(el.querySelector('.bingo-announce')!.textContent).toContain('Isaac');
    expect(el.querySelector('.bingo-announce')!.textContent).toContain('wins!');
    expect(TestBed.inject(GameChromeService).ended()).toBeTrue();
    expect(show(bingoState({ phase: 'GameOver', winnerIds: ['p1', 'p2'] })).querySelector('.bingo-announce')!.textContent).toContain('tie');
  });

  it('asks for each call when the server time comes', () => {
    show(bingoState({ nextCallAt: iso(T0 + 8000) }));
    component.tick(T0 + 1000);
    expect(signalR.sendGameAction).not.toHaveBeenCalled();
    component.tick(T0 + 8000);
    expect(signalR.sendGameAction).toHaveBeenCalledWith('NEXT_CALL', { callNumber: 1 });
  });
});
