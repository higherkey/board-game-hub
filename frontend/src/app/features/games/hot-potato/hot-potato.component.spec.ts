import { ComponentFixture, TestBed } from '@angular/core/testing';
import { HotPotatoComponent } from './hot-potato.component';
import { HotPotatoState, seatsFor } from './hot-potato.models';
import { PotatoSounds } from './potato-sounds';
import { Room, SignalRService } from '../../../services/signalr.service';
import { GameChromeService } from '../../game-room/services/game-chrome.service';

describe('HotPotatoComponent', () => {
  let fixture: ComponentFixture<HotPotatoComponent>;
  let component: HotPotatoComponent;
  let transport: jasmine.SpyObj<SignalRService>;
  let chrome: GameChromeService;
  let state: HotPotatoState;

  const players = [
    { connectionId: 'screen', name: 'Table', isScreen: true },
    { connectionId: 'p1', name: 'isaac', isScreen: false },
    { connectionId: 'p2', name: 'Winter', isScreen: false },
    { connectionId: 'p3', name: 'Ada', isScreen: false }
  ];

  function show(patch: Partial<HotPotatoState> = {}, room: Partial<Room> = {}): void {
    state = { ...state, ...patch };
    fixture.componentRef.setInput('room', { gameData: state, state: 'Playing', isPaused: false, players, ...room } as unknown as Room);
    fixture.detectChanges();
  }

  beforeEach(async () => {
    transport = jasmine.createSpyObj('SignalRService', ['submitGameAction']);
    transport.submitGameAction.and.resolveTo();
    await TestBed.configureTestingModule({
      imports: [HotPotatoComponent], providers: [{ provide: SignalRService, useValue: transport }, GameChromeService]
    }).compileComponents();
    fixture = TestBed.createComponent(HotPotatoComponent);
    component = fixture.componentInstance;
    chrome = TestBed.inject(GameChromeService);
    // Tests stay silent.
    component.sounds.muted = true;
    spyOn(component.sounds, 'pop');
    spyOn(component.sounds, 'catch');
    state = {
      phase: 'Passing', playerOrder: ['p1', 'p2', 'p3'],
      names: { p1: 'isaac', p2: 'Winter', p3: 'Ada' },
      stars: { p1: 2, p2: 0, p3: null }, splats: { p1: 0, p2: 1, p3: 0 },
      holderId: 'p1', previousHolderId: '', tossId: 3, potatoNumber: 2, totalPotatoes: 5, heat: 0,
      poppedOnId: '', winnerIds: []
    };
    fixture.componentRef.setInput('myConnectionId', 'p1');
    show();
  });

  it('turns the holder\'s whole Hand into the toss button', async () => {
    const button: HTMLButtonElement = fixture.nativeElement.querySelector('.tap-zone');
    expect(button).not.toBeNull();
    expect(button.getAttribute('aria-label')).toBe('Toss the potato');
    expect(chrome.status()).toBe('You have the potato! Tap!');
    expect(chrome.progress()).toBe('Potato 2 of 5');

    button.click();
    expect(component.tossing).toBeTrue();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('TOSS', {});
    expect(component.tossing).toBeFalse();
  });

  it('shows everyone else who has the potato, with no button to press', async () => {
    fixture.componentRef.setInput('myConnectionId', 'p2');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.tap-zone')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('isaac has it');
    expect(fixture.nativeElement.querySelector('.waiting .badge').textContent.trim()).toBe('I');
    await component.toss();
    expect(transport.submitGameAction).not.toHaveBeenCalled();
  });

  it('sends one toss at a time and never while paused', async () => {
    const first = component.toss();
    await component.toss();
    await first;
    expect(transport.submitGameAction).toHaveBeenCalledTimes(1);

    transport.submitGameAction.calls.reset();
    show({}, { isPaused: true });
    expect(fixture.nativeElement.textContent).toContain('Paused');
    await component.toss();
    expect(transport.submitGameAction).not.toHaveBeenCalled();
  });

  it('shows the circle of players on the Table, with no toss button', () => {
    fixture.componentRef.setInput('isTable', true);
    fixture.componentRef.setInput('isScreen', true);
    fixture.detectChanges();
    const seats = fixture.nativeElement.querySelectorAll('.seat');
    expect(seats.length).toBe(3);
    expect(seats[0].classList).toContain('is-holding');
    expect(seats[2].textContent).toContain('0');
    expect(seats[2].querySelector('.stars .bi-star-fill')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('.tap-zone')).toBeNull();
    expect(chrome.status()).toBe('isaac has the potato');
    expect(component.potatoSpot).toEqual({ x: component.seats[0].x, y: component.seats[0].y });
  });

  it('cheers or splats each Hand when the potato pops, and buzzes only once', () => {
    show({ phase: 'Popped', poppedOnId: 'p1', holderId: 'p1' });
    expect(fixture.nativeElement.textContent).toContain('Splat!');
    expect(chrome.status()).toBe('Splat! It popped on you');
    expect(component.sounds.pop).toHaveBeenCalledTimes(1);

    show({ phase: 'Popped', poppedOnId: 'p1', holderId: 'p1' });
    expect(component.sounds.pop).toHaveBeenCalledTimes(1);

    fixture.componentRef.setInput('myConnectionId', 'p3');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Phew!');
  });

  it('plays the catch when the potato lands on me', () => {
    fixture.componentRef.setInput('myConnectionId', 'p2');
    show({ holderId: 'p2', previousHolderId: 'p1', tossId: 4 });
    expect(component.sounds.catch).toHaveBeenCalledTimes(1);
  });

  it('names the winners and gives the room a final status', () => {
    show({ phase: 'GameOver', poppedOnId: 'p2', winnerIds: ['p1', 'p3'] });
    expect(chrome.status()).toBe('isaac and Ada win');
    expect(chrome.ended()).toBeTrue();
    expect(chrome.progress()).toBe('');
    expect(fixture.nativeElement.querySelector('.bi-trophy-fill')).not.toBeNull();
    show({ winnerIds: ['p3'] });
    expect(chrome.status()).toBe('Ada wins');
  });

  it('shows Ready on every device', () => {
    show({ phase: 'Ready', holderId: '' });
    expect(fixture.nativeElement.textContent).toContain('Get ready!');
    expect(component.potatoSpot).toEqual({ x: 50, y: 50 });
  });

  it('counts my stars in the footer, treating patch tombstones as zero', () => {
    expect(fixture.nativeElement.querySelectorAll('.star-row span').length).toBe(2);
    expect(seatsFor(state)[2].stars).toBe(0);
  });

  it('keeps the clock going: the holder, host and Table tick every second, others now and then', () => {
    component.tick();
    expect(transport.submitGameAction).toHaveBeenCalledWith('TICK', {});

    transport.submitGameAction.calls.reset();
    fixture.componentRef.setInput('myConnectionId', 'p2');
    fixture.detectChanges();
    for (let i = 0; i < HotPotatoComponent.BACKUP_TICK_EVERY; i++) component.tick();
    expect(transport.submitGameAction).toHaveBeenCalledTimes(1);

    transport.submitGameAction.calls.reset();
    show({ phase: 'GameOver' });
    component.tick();
    expect(transport.submitGameAction).not.toHaveBeenCalled();
  });

  it('remembers mute between visits', () => {
    const store = new Map<string, string>();
    const storage = { getItem: (k: string) => store.get(k) ?? null, setItem: (k: string, v: string) => void store.set(k, v) };
    const sounds = new PotatoSounds(storage);
    expect(sounds.muted).toBeFalse();
    expect(sounds.toggleMute()).toBeTrue();
    expect(new PotatoSounds(storage).muted).toBeTrue();
    // Muted sounds are quiet no-ops.
    sounds.tick(2);
    sounds.toss();
    sounds.close();
  });

  it('toggles sound from its button', () => {
    const button: HTMLButtonElement = fixture.nativeElement.querySelector('.mute');
    const before = component.sounds.muted;
    button.click();
    expect(component.sounds.muted).toBe(!before);
  });
});
