import { ComponentFixture, TestBed } from '@angular/core/testing';
import { OneAndOnlyGameComponent } from './one-and-only-game.component';
import { SignalRService } from '../../../../services/signalr.service';
import { MockSignalRService } from '../../../../testing/mock-signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { oaoRoom, oaoState } from '../one-and-only.testing';

describe('OneAndOnlyGameComponent', () => {
  let fixture: ComponentFixture<OneAndOnlyGameComponent>;
  let component: OneAndOnlyGameComponent;
  let signalR: MockSignalRService;
  let chrome: GameChromeService;

  beforeEach(async () => {
    signalR = new MockSignalRService();
    await TestBed.configureTestingModule({
      imports: [OneAndOnlyGameComponent],
      providers: [{ provide: SignalRService, useValue: signalR }, GameChromeService]
    }).compileComponents();
    chrome = TestBed.inject(GameChromeService);
    fixture = TestBed.createComponent(OneAndOnlyGameComponent);
    component = fixture.componentInstance;
  });

  it('shows the Table on a screen and a Hand on a phone', () => {
    component.room = oaoRoom(oaoState());
    component.isScreen = true;
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('app-one-and-only-board')).toBeTruthy();

    const phone = TestBed.createComponent(OneAndOnlyGameComponent);
    phone.componentInstance.room = oaoRoom(oaoState());
    phone.componentInstance.myConnectionId = 'p2';
    phone.detectChanges();
    expect(phone.nativeElement.querySelector('app-one-and-only-player')).toBeTruthy();
  });

  it('publishes status, progress, the team score and the rules', () => {
    component.room = oaoRoom(oaoState({ correct: 2 }));
    component.myConnectionId = 'p2';
    fixture.detectChanges();
    component.ngOnChanges();
    expect(chrome.status()).toBe('Write a clue for Isaac');
    expect(chrome.progress()).toBe('Card 1 of 5');
    expect(chrome.scores()?.[0].score).toBe('2 of 5');
    expect(chrome.rules()).toBeTruthy();
  });

  it('sends actions through the room connection', () => {
    component.room = oaoRoom(oaoState());
    component.send({ type: 'SHOW_CLUES' });
    expect(signalR.sendGameAction).toHaveBeenCalledWith('SHOW_CLUES', {});
  });

  it('nudges the server once when the last writer drops out', () => {
    const state = oaoState({ clues: [{ playerId: 'p2', text: 'Trunk', duplicate: false, struckBy: '' }] });
    const room = oaoRoom(state);
    (room.players.find(p => p.connectionId === 'p3') as { isConnected?: boolean }).isConnected = false;
    component.room = room;
    component.isScreen = true;
    component.ngOnChanges();
    component.ngOnChanges();
    expect(signalR.sendGameAction).toHaveBeenCalledOnceWith('SYNC', {});
  });

  it('leaves the nudge to the TV when there is one', () => {
    const state = oaoState({ clues: [{ playerId: 'p2', text: 'Trunk', duplicate: false, struckBy: '' }] });
    const room = oaoRoom(state);
    (room.players.find(p => p.connectionId === 'p3') as { isConnected?: boolean }).isConnected = false;
    component.room = room;
    component.myConnectionId = 'p1';
    component.ngOnChanges();
    expect(signalR.sendGameAction).not.toHaveBeenCalled();
  });
});
