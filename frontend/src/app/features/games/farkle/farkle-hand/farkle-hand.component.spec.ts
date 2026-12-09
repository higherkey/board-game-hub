import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FarkleHandComponent, FarklePhase } from './farkle-hand';
import { SignalRService } from '../../../../services/signalr.service';
import { CommonModule } from '@angular/common';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';
import { BehaviorSubject } from 'rxjs';

describe('FarkleHandComponent', () => {
  let component: FarkleHandComponent;
  let fixture: ComponentFixture<FarkleHandComponent>;
  let mockSignalRService: jasmine.SpyObj<SignalRService>;

  beforeEach(async () => {
    mockSignalRService = jasmine.createSpyObj('SignalRService', ['sendGameAction', 'reconnectRoom'], {
      connectionStatus$: new BehaviorSubject('Connected')
    });

    await TestBed.configureTestingModule({
      imports: [FarkleHandComponent, CommonModule],
      providers: [
        { provide: SignalRService, useValue: mockSignalRService },
        GameChromeService
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(FarkleHandComponent);
    component = fixture.componentInstance;
    
    // Mock standard platform inputs
    component.room = {
      code: 'TEST',
      players: [],
      state: 'Playing',
      gameType: 'Farkle',
      settings: { timerDurationSeconds: 0, letterMode: 0 },
      gameData: {
        activePlayerId: 'p1',
        rollId: 2,
        currentTurnScore: 250,
        dice: [
          { value: 1, isHeld: false, isReserved: true, isScoring: true },
          { value: 5, isHeld: false, isReserved: false, isScoring: true },
          { value: 2, isHeld: false, isReserved: false, isScoring: false },
          { value: 3, isHeld: false, isReserved: false, isScoring: false },
          { value: 4, isHeld: false, isReserved: false, isScoring: false },
          { value: 6, isHeld: false, isReserved: false, isScoring: false }
        ],
        phase: FarklePhase.Picking,
        playerStates: {
          'p1': { playerId: 'p1', playerName: 'Player 1', totalScore: 1000, lastTurnScore: 0, isFinalTurn: false }
        }
      },
      roundNumber: 1,
      isPaused: false,
      roundScores: {},
      nextGameVotes: {},
      undoSettings: { allowVoting: true, hostOnly: false }
    } as any;
    component.myConnectionId = 'p1';
    
    fixture.detectChanges();
  });

  it('should create', () => {
    expect(component).toBeTruthy();
  });

  it('should call roll action', () => {
    component.roll();
    expect(mockSignalRService.sendGameAction).toHaveBeenCalledWith('ROLL', { rollId: 2 });
  });

  it('should call bank action', () => {
    component.bank();
    expect(mockSignalRService.sendGameAction).toHaveBeenCalledWith('BANK', { rollId: 2 });
  });

  it('explains a first bank under the opening threshold next to the greyed-out Bank button', () => {
    Object.assign(component.room.gameData as any, {
      currentTurnScore: 0, bankableScore: null, pendingTurnScore: 100,
      bankBlockedReason: 'OpeningThreshold', openingThreshold: 500
    });
    fixture.detectChanges();

    const el: HTMLElement = fixture.nativeElement;
    const bank = el.querySelector<HTMLButtonElement>('.farkle-btn.bank')!;
    const hint = el.querySelector('#farkle-bank-hint')!;
    expect(bank.disabled).toBeTrue();
    expect(bank.textContent).toContain('Bank 100');
    expect(hint.textContent).toContain('Your first bank needs 500 to get on the board. You have 100, so try to get 400 more.');
    expect(bank.getAttribute('aria-describedby')).toBe('farkle-bank-hint');
  });

  it('explains a kept die that does not score', () => {
    Object.assign(component.room.gameData as any, { bankableScore: null, pendingTurnScore: null, bankBlockedReason: 'NonScoringDice' });
    fixture.detectChanges();
    expect(component.bankHint).toBe('A die you kept does not score. Tap it again to put it back.');
  });

  it('shows no hint when Bank is available', () => {
    Object.assign(component.room.gameData as any, { bankableScore: 350, pendingTurnScore: 350, bankBlockedReason: null });
    fixture.detectChanges();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.querySelector('#farkle-bank-hint')).toBeNull();
    expect(el.querySelector<HTMLButtonElement>('.farkle-btn.bank')!.getAttribute('aria-describedby')).toBeNull();
  });

  it('should call toggleDie action', () => {
    component.toggleDie(2);
    expect(mockSignalRService.sendGameAction).toHaveBeenCalledWith('TOGGLE_DIE', { index: 2, rollId: 2 });
  });

  it('keeps banked dice out of the rolling tray and taps the original server die index', () => {
    const gameData = component.room.gameData;
    const dice = gameData.dice.map((die: object, index: number) => index === 0 ? { ...die, isHeld: true } : die);
    fixture.componentRef.setInput('room', { ...component.room, gameData: { ...gameData, dice } });
    fixture.detectChanges();

    const trays = fixture.nativeElement.querySelectorAll('app-dice-tray');
    expect(trays.length).toBe(2);
    expect(trays[1].querySelector('[role=group]').getAttribute('aria-label')).toBe('Banked dice');
    const button = trays[0].querySelector('button');
    button.click();
    expect(mockSignalRService.sendGameAction).toHaveBeenCalledOnceWith('TOGGLE_DIE', { index: 1, rollId: 2 });
  });

  it('offers reconnect and does not send taps before room recovery', () => {
    mockSignalRService.connectionStatus$.next('Disconnected');
    fixture.detectChanges();
    component.toggleDie(1);
    expect(mockSignalRService.sendGameAction).not.toHaveBeenCalled();
    const reconnect = fixture.nativeElement.querySelector('app-action-dock button') as HTMLButtonElement;
    expect(reconnect.textContent).toContain('Reconnect');
    reconnect.click();
    expect(mockSignalRService.reconnectRoom).toHaveBeenCalled();
  });

  it('should correctly count dice for roll label', () => {
    // 1 is reserved, so 5 dice remaining to roll
    expect(component.getRollCount()).toBe(5);
  });

  it("publishes my turn, the turn score and the rules to the room chrome", () => {
    fixture.componentRef.setInput("room", { ...component.room });
    fixture.detectChanges();
    const chrome = TestBed.inject(GameChromeService);
    expect(chrome.status()).toBe("Your turn");
    expect(chrome.progress()).toBe("Turn score 250");
    expect(chrome.scores()!).toHaveSize(1);
    expect(chrome.rules()).not.toBeNull();
    expect(chrome.ended()).toBeFalse();
    fixture.componentRef.setInput("room", { ...component.room, gameData: { ...component.room.gameData, phase: FarklePhase.GameOver, winningPlayerId: "p1" } });
    fixture.detectChanges();
    expect(chrome.ended()).toBeTrue();
  });

  it("keeps everyone's scores under my dice", () => {
    expect(fixture.nativeElement.querySelector(".farkle-hand-scores app-tableau-ring")!.textContent).toContain("Player 1");
  });

  it("leaves status, rules and waiting text to the room chrome, and docks Roll and Bank", () => {
    const el: HTMLElement = fixture.nativeElement;
    for (const gone of [".status-bar", ".rules-btn", ".scoring-aid-overlay", ".not-my-turn"]) expect(el.querySelector(gone)).withContext(gone).toBeNull();
    const dock = el.querySelector("app-action-dock")!;
    expect(dock.textContent).toContain("Roll");
    expect(dock.textContent).toContain("Bank");
  });

  it('should group dice correctly for kept vs reroll', () => {
    const keeping = component.getGroupedDice('keeping');
    const reroll = component.getGroupedDice('reroll');
    
    expect(keeping.length).toBe(1); // The reserved one
    expect(reroll.length).toBe(5);
  });
});
