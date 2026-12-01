import { ComponentFixture, TestBed } from '@angular/core/testing';
import { BehaviorSubject } from 'rxjs';
import { GreatMindsComponent } from './great-minds.component';
import { cardColor, GreatMindsState, listNames, seatsFor } from './great-minds.models';
import { Room, SignalRService } from '../../../services/signalr.service';
import { GameChromeService } from '../../game-room/services/game-chrome.service';

describe('GreatMindsComponent', () => {
  let fixture: ComponentFixture<GreatMindsComponent>;
  let component: GreatMindsComponent;
  let transport: jasmine.SpyObj<SignalRService> & { gameEvents$: BehaviorSubject<{ type: string; payload: any } | null> };
  let chrome: GameChromeService;
  let state: GreatMindsState;

  const players = [
    { connectionId: 'tv', name: 'Table', isScreen: true },
    { connectionId: 'p1', name: 'Isaac', isScreen: false },
    { connectionId: 'p2', name: 'Ada', isScreen: false }
  ];

  function show(patch: Partial<GreatMindsState> = {}, room: Partial<Room> = {}): void {
    state = { ...state, ...patch };
    fixture.componentRef.setInput('room', { gameData: state, state: 'Playing', isPaused: false, players, ...room } as unknown as Room);
    fixture.detectChanges();
  }

  const text = (): string => fixture.nativeElement.textContent;
  const button = (label: string): HTMLButtonElement | undefined =>
    Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>).find(b => b.textContent?.includes(label));
  const pointer = (type: string, clientY: number): PointerEvent => ({ type, clientY, pointerId: 1, target: null } as unknown as PointerEvent);

  beforeEach(async () => {
    transport = Object.assign(jasmine.createSpyObj('SignalRService', ['submitGameAction', 'sendGreatMindsPresence']), {
      gameEvents$: new BehaviorSubject<{ type: string; payload: any } | null>(null)
    });
    transport.submitGameAction.and.resolveTo();
    await TestBed.configureTestingModule({
      imports: [GreatMindsComponent], providers: [{ provide: SignalRService, useValue: transport }, GameChromeService]
    }).compileComponents();
    fixture = TestBed.createComponent(GreatMindsComponent);
    component = fixture.componentInstance;
    chrome = TestBed.inject(GameChromeService);
    state = {
      phase: 'Playing', currentLevel: 2, lives: 2, syncTokens: 1, levelsCleared: 1, won: false,
      playerOrder: ['p1', 'p2'], names: { p1: 'Isaac', p2: 'Ada' },
      playerHands: { p1: [14, 63], p2: [40] }, readyIds: [],
      topCard: 9, playedCards: [9], syncProposal: null, lastMiss: null, lastSync: null, rewardForLevel: null,
      lastMoment: 'Played', lastMomentBy: 'p2', momentId: 4
    };
    fixture.componentRef.setInput('myConnectionId', 'p1');
    show();
  });

  it('shows my lowest card to lift, my next cards, and the team', () => {
    expect(fixture.nativeElement.querySelector('.lift-number').textContent.trim()).toBe('14');
    expect(fixture.nativeElement.querySelector('.hand li').textContent.trim()).toBe('63');
    expect(fixture.nativeElement.querySelector('.top-card').textContent.trim()).toBe('9');
    expect(text()).toContain('Ada');
    expect(chrome.status()).toBe('Play in order. No talking!');
    expect(chrome.progress()).toBe('Level 2 of 12');
    expect(chrome.rules()).not.toBeNull();
  });

  it('plays my lowest card when I lift it high enough and let go', async () => {
    component.onLiftStart(pointer('pointerdown', 500));
    component.onLiftMove(pointer('pointermove', 500 - GreatMindsComponent.LIFT_TO_PLAY));
    expect(component.lift).toBe(1);
    expect(transport.sendGreatMindsPresence).toHaveBeenCalledWith(1);
    component.onLiftEnd();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('PLAY_CARD', { cardValue: 14 });
    expect(component.lift).toBe(0);
    expect(transport.sendGreatMindsPresence).toHaveBeenCalledWith(0);
  });

  it('does not play a card that was only half lifted, or only tapped', () => {
    component.onLiftStart(pointer('pointerdown', 500));
    component.onLiftMove(pointer('pointermove', 450));
    component.onLiftEnd();
    component.onCardClick({ detail: 1 } as MouseEvent);
    expect(transport.submitGameAction).not.toHaveBeenCalled();
    expect(component.lift).toBe(0);
  });

  it('lets keyboard players play with Enter on the card', async () => {
    component.onCardClick({ detail: 0 } as MouseEvent);
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('PLAY_CARD', { cardValue: 14 });
  });

  it('asks everyone to ready up before play opens', async () => {
    show({ phase: 'Focus', readyIds: ['p2'] });
    expect(fixture.nativeElement.querySelector('.lift-card')).toBeNull();
    expect(chrome.status()).toBe('Get focused, then tap Ready');
    button("I'm ready")!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('READY', {});

    show({ phase: 'Focus', readyIds: ['p1'] });
    expect(text()).toContain('Waiting for Ada');
    expect(button("I'm ready")).toBeUndefined();
  });

  it('explains a miss in plain words', () => {
    show({ phase: 'Focus', lives: 1, lastMiss: { playedBy: 'p2', playedCard: 50, discarded: { p1: [14, 30] } }, lastMoment: 'Miss', momentId: 5 });
    expect(text()).toContain('Ada played 50, but your 14 and 30 were lower.');
  });

  it('shows what a Sync laid face up, lowest first', () => {
    show({ lastSync: { p2: 40, p1: 14 } });
    const laid = Array.from(fixture.nativeElement.querySelectorAll('.laid li') as NodeListOf<HTMLElement>).map(li => li.textContent?.trim());
    expect(laid).toEqual(['14 You', '40 Ada']);
  });

  it('lets me ask for a Sync, and lets others agree or say no', async () => {
    button('Ask for a Sync')!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledWith('PROPOSE_SYNC', {});

    show({ syncProposal: { proposedBy: 'p2', agreed: ['p2'] }, lastMoment: 'SyncProposed', momentId: 5 });
    expect(fixture.nativeElement.querySelector('.lift-card')).toBeNull();
    expect(chrome.status()).toBe('Ada wants to Sync');
    button('Agree')!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledWith('AGREE_SYNC', {});
    button('Not now')!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledWith('DECLINE_SYNC', {});
  });

  it('hides the Sync button when the team has none left', () => {
    show({ syncTokens: 0 });
    expect(button('Ask for a Sync')).toBeUndefined();
  });

  it('sits out a player who joined mid-level', () => {
    fixture.componentRef.setInput('myConnectionId', 'late');
    fixture.detectChanges();
    expect(text()).toContain("You'll get cards when the next level is dealt.");
    expect(fixture.nativeElement.querySelector('.lift-card')).toBeNull();
  });

  it('never sends actions while the room is paused', async () => {
    show({}, { isPaused: true });
    await component.playLowest();
    await component.ready();
    expect(transport.submitGameAction).not.toHaveBeenCalled();
  });

  it('shows the Table the stack, the trail and how high each player is lifting', () => {
    fixture.componentRef.setInput('isScreen', true);
    fixture.componentRef.setInput('myConnectionId', 'tv');
    show({ playedCards: [3, 9] });
    transport.gameEvents$.next({ type: 'GM_PRESENCE', payload: { connectionId: 'p2', value: 0.6 } });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.lift-card')).toBeNull();
    expect(fixture.nativeElement.querySelectorAll('.trail li').length).toBe(2);
    expect(text()).toContain('3 cards left');
    expect(component.presenceOf('p2')).toBe(0.6);
    expect(text()).toContain('Isaac');
  });

  it('ends the game with the team result', () => {
    show({ currentLevel: 8, targetLevel: 8 });
    expect(chrome.progress()).toBe('Level 8 of 8');
    show({ phase: 'GameOver', won: true, levelsCleared: 8, currentLevel: 8, targetLevel: 8, lastMoment: 'Won', momentId: 9 }, { state: 'Finished' });
    expect(text()).toContain('Great minds think alike!');
    expect(text()).toContain('cleared all 8 levels');
    expect(chrome.ended()).toBeTrue();
    expect(chrome.status()).toBe('You cleared every level!');

    show({ phase: 'GameOver', won: false, levelsCleared: 4, lastMoment: 'Lost', momentId: 10 }, { state: 'Finished' });
    expect(text()).toContain('Your team cleared 4 levels.');
  });

  it('buzzes my phone on a miss, but not again after a refresh', () => {
    const vibrate = spyOn(globalThis.navigator, 'vibrate').and.returnValue(true);
    show({ phase: 'Focus', lastMoment: 'Miss', momentId: 5, lastMiss: { playedBy: 'p2', playedCard: 50, discarded: { p1: [14] } } });
    expect(vibrate).toHaveBeenCalledTimes(1);
    show({ phase: 'Focus', readyIds: ['p2'] });
    expect(vibrate).toHaveBeenCalledTimes(1);
  });
});

describe('Great Minds models', () => {
  it('names a list the way people say it', () => {
    expect(listNames([])).toBe('');
    expect(listNames(['Ada'])).toBe('Ada');
    expect(listNames(['Ada', 'Sam', 'Lee'])).toBe('Ada, Sam and Lee');
  });

  it('colours low cards cool and high cards warm', () => {
    expect(cardColor(0)).toBe('var(--bg-surface-2)');
    expect(cardColor(1)).toContain(' 230)');
    expect(cardColor(100)).toContain(' 330)');
  });

  it('builds seats with cards left, readiness and Sync votes', () => {
    const seats = seatsFor({
      playerOrder: ['a', 'b'], names: { a: 'Ada' }, playerHands: {}, playerHandCounts: { a: 2, b: 0 }, readyIds: ['a'],
      syncProposal: { proposedBy: 'b', agreed: ['b'] }
    } as unknown as GreatMindsState, 'b');
    expect(seats).toEqual([
      { id: 'a', name: 'Ada', cardsLeft: 2, ready: true, agreed: false, isMe: false },
      { id: 'b', name: 'Player', cardsLeft: 0, ready: false, agreed: true, isMe: true }
    ]);
  });
});
