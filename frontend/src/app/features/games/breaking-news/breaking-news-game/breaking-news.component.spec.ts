import { ComponentFixture, TestBed } from '@angular/core/testing';
import { BreakingNewsComponent } from './breaking-news.component';
import { BreakingNewsState, standings, writerCards } from './breaking-news.models';
import { Room, SignalRService } from '../../../../services/signalr.service';
import { GameChromeService } from '../../../game-room/services/game-chrome.service';

describe('BreakingNewsComponent', () => {
  let fixture: ComponentFixture<BreakingNewsComponent>;
  let component: BreakingNewsComponent;
  let transport: jasmine.SpyObj<SignalRService>;
  let chrome: GameChromeService;
  let state: BreakingNewsState;

  const players = [
    { connectionId: 'screen', name: 'Table', isScreen: true },
    { connectionId: 'p1', name: 'isaac', isScreen: false },
    { connectionId: 'p2', name: 'Winter', isScreen: false },
    { connectionId: 'p3', name: 'Ada', isScreen: false }
  ];

  const onAir: Partial<BreakingNewsState> = {
    phase: 'Broadcast',
    currentLine: 0,
    slots: [
      { id: 0, type: 'A describing word', ownerId: 'p2', currentValue: 'wobbly', isFallback: false },
      { id: 1, type: 'An animal', ownerId: 'p3', currentValue: 'llamas', isFallback: true }
    ],
    broadcast: [
      { segments: [{ text: 'Tonight is ', authorId: '', isBlank: false }, { text: 'wobbly', authorId: 'p2', isBlank: true }], bulletinBy: '' },
      { segments: [{ text: 'A moose is loose', authorId: 'p3', isBlank: false }], bulletinBy: 'p3' },
      { segments: [{ text: 'Watch out for ', authorId: '', isBlank: false }, { text: 'llamas', authorId: '', isBlank: true }], bulletinBy: null }
    ]
  };

  function show(patch: Partial<BreakingNewsState> = {}, room: Partial<Room> = {}): void {
    state = { ...state, ...patch };
    fixture.componentRef.setInput('room', {
      gameData: state, state: 'Playing', isPaused: false, players, roundEndTime: '2026-11-29T12:01:00Z', ...room
    } as unknown as Room);
    fixture.detectChanges();
  }

  function viewAs(id: string, extra: { isHost?: boolean; isTable?: boolean } = {}): void {
    fixture.componentRef.setInput('myConnectionId', id);
    fixture.componentRef.setInput('isHost', !!extra.isHost);
    fixture.componentRef.setInput('isTable', !!extra.isTable);
    fixture.componentRef.setInput('isScreen', !!extra.isTable);
    fixture.detectChanges();
  }

  const text = (): string => fixture.nativeElement.textContent;
  const button = (label: string): HTMLButtonElement | undefined =>
    Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>).find(b => b.textContent?.includes(label));

  beforeEach(async () => {
    transport = jasmine.createSpyObj('SignalRService', ['submitGameAction']);
    transport.submitGameAction.and.resolveTo();
    await TestBed.configureTestingModule({
      imports: [BreakingNewsComponent], providers: [{ provide: SignalRService, useValue: transport }, GameChromeService]
    }).compileComponents();
    fixture = TestBed.createComponent(BreakingNewsComponent);
    component = fixture.componentInstance;
    chrome = TestBed.inject(GameChromeService);
    state = {
      phase: 'Writing', playerOrder: ['p1', 'p2', 'p3'], names: { p1: 'isaac', p2: 'Winter', p3: 'Ada' },
      storyNumber: 1, totalStories: 3, writingSeconds: 60, anchorConnectionId: 'p1',
      scriptTitle: "Tonight's Weather", scriptIcon: '🌦️', scriptIndex: 0, scriptLines: [],
      slots: [
        { id: 0, type: 'A describing word', ownerId: 'p2', currentValue: '', isFallback: false },
        { id: 1, type: 'An animal', ownerId: 'p3', currentValue: '', isFallback: false },
        { id: 2, type: 'A food', ownerId: 'p2', currentValue: null, isFallback: false }
      ],
      usedScripts: [0], writers: ['p2', 'p3'], doneWriters: [], bulletins: {}, bulletinsPlayed: [],
      broadcast: [], currentLine: 0, votes: {}, straightFace: {}, storyPoints: {}, points: { p1: 0, p2: 100, p3: null }, winnerIds: []
    };
    fixture.componentRef.setInput('myConnectionId', 'p2');
    show();
  });

  it('gives a writer only their own blanks, and sends a word when they leave the box', async () => {
    const inputs = fixture.nativeElement.querySelectorAll('.notepad input') as NodeListOf<HTMLInputElement>;
    expect(inputs.length).toBe(2);
    expect(text()).toContain('A describing word');
    expect(text()).not.toContain('An animal');
    expect(chrome.status()).toBe('Fill in the blanks');
    expect(chrome.progress()).toBe('Story 1 of 3');

    component.setDraft(state.slots[0], '  wobbly ');
    await component.saveSlot(state.slots[0]);
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('SUBMIT_SLOT', { slotId: 0, value: 'wobbly' });

    // An unchanged word isn't sent again.
    transport.submitGameAction.calls.reset();
    show({ slots: [{ ...state.slots[0], currentValue: 'wobbly' }, state.slots[1], state.slots[2]] });
    await component.saveSlot(state.slots[0]);
    expect(transport.submitGameAction).not.toHaveBeenCalled();
  });

  it('saves everything still typed before pressing Done', async () => {
    component.setDraft(state.slots[2], 'soup');
    component.bulletinDraft = 'A goat is mayor';
    await component.toggleDone();
    expect(transport.submitGameAction.calls.allArgs()).toEqual([
      ['SUBMIT_SLOT', { slotId: 2, value: 'soup' }],
      ['SUBMIT_BULLETIN', { text: 'A goat is mayor' }],
      ['DONE', { done: true }]
    ]);

    transport.submitGameAction.calls.reset();
    show({ doneWriters: ['p2'] });
    expect(button("Wait, I'm still writing")).toBeDefined();
    await component.toggleDone();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('DONE', { done: false });
  });

  it('keeps the anchor in the dark while writers write, and lets them go live', async () => {
    viewAs('p1');
    expect(fixture.nativeElement.querySelector('.notepad')).toBeNull();
    expect(text()).toContain("You're the anchor!");
    expect(chrome.status()).toBe('You are the anchor. No peeking!');
    expect(text()).toContain('0 of 2 writers done');
    button('Go live now')!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('GO_LIVE', {});
  });

  it('shows the Table who is still writing, without any words', () => {
    show({ doneWriters: ['p3'], slots: [{ ...state.slots[0], currentValue: 'secret' }, state.slots[1], state.slots[2]] });
    viewAs('screen', { isTable: true });
    expect(text()).toContain('isaac is tonight\'s anchor');
    expect(text()).toContain('1 of 2 writers done');
    expect(text()).not.toContain('secret');
    expect(fixture.nativeElement.querySelectorAll('.writers li.done').length).toBe(1);
  });

  it('reveals the broadcast one line at a time, with writers\' words highlighted', async () => {
    show(onAir);
    viewAs('p1');
    expect(fixture.nativeElement.querySelectorAll('.teleprompter .line').length).toBe(1);
    expect(fixture.nativeElement.querySelector('.teleprompter mark').textContent).toBe('wobbly');
    expect(text()).not.toContain('moose');
    expect(chrome.status()).toBe('You are live! Read it out');
    expect(fixture.nativeElement.querySelector('.live-bug')).not.toBeNull();

    button('Next line')!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('NEXT_LINE', {});

    show({ currentLine: 2 });
    expect(fixture.nativeElement.querySelectorAll('.teleprompter .line').length).toBe(3);
    expect(fixture.nativeElement.querySelector('.is-bulletin').textContent).toContain('BREAKING');
    expect(button('Finish the broadcast')).toBeDefined();
  });

  it('lets a writer interrupt once with their bulletin, and never from the last line', async () => {
    show({ ...onAir, bulletins: { p2: 'Cheese prices soar', p3: null } });
    expect(button('Next line')).toBeUndefined();
    button('Interrupt')!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('INTERRUPT', {});

    show({ bulletinsPlayed: ['p2'] });
    expect(button('Interrupt')).toBeUndefined();
    show({ bulletinsPlayed: [], currentLine: 2 });
    expect(component.canInterrupt).toBeFalse();
  });

  it('asks a writer about the straight face before they vote, and never lets them vote for themselves', async () => {
    show({ ...onAir, phase: 'Voting' });
    expect(text()).toContain('Did isaac keep a straight face?');
    await component.vote('p3');
    expect(transport.submitGameAction).not.toHaveBeenCalled();

    component.straightFaceChoice = false;
    await component.vote('p2');
    expect(transport.submitGameAction).not.toHaveBeenCalled();
    await component.vote('p3');
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('VOTE', { writerId: 'p3', straightFace: false });
  });

  it('lets the anchor vote without the straight-face question, and the host count the votes', async () => {
    show({ ...onAir, phase: 'Voting' });
    viewAs('p1', { isHost: true });
    expect(text()).not.toContain('straight face?');
    await component.vote('p2');
    expect(transport.submitGameAction).toHaveBeenCalledWith('VOTE', { writerId: 'p2' });

    show({ votes: { p1: 'p2', p3: null } });
    expect(text()).toContain('1 vote in. You voted for Winter.');
    button('Count the votes now')!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledWith('CLOSE_VOTING', {});
  });

  it('credits only a writer\'s own words, not the spare ones', () => {
    const cards = writerCards({ ...state, ...onAir } as BreakingNewsState);
    expect(cards.find(c => c.id === 'p2')!.words).toEqual(['wobbly']);
    expect(cards.find(c => c.id === 'p3')!.words).toEqual([]);
    expect(cards.find(c => c.id === 'p3')!.bulletin).toBe('A moose is loose');
  });

  it('shows the standings after a story, treating patch tombstones as zero', async () => {
    show({ phase: 'Results', storyPoints: { p2: 200, p1: 50 }, points: { p1: 50, p2: 300, p3: null } });
    expect(standings(state).map(r => r.points)).toEqual([300, 50, 0]);
    expect(fixture.nativeElement.querySelector('.board li.me').textContent).toContain('+200');
    expect(button('Next story')).toBeUndefined();
    viewAs('p1');
    button('Next story')!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('NEXT_STORY', {});
    expect(chrome.scores()?.find(s => s.id === 'p2')?.score).toBe(300);
  });

  it('names the winners and gives the room a final status', () => {
    show({ phase: 'GameOver', winnerIds: ['p2', 'p3'] });
    expect(chrome.status()).toBe('Winter and Ada win');
    expect(chrome.ended()).toBeTrue();
    expect(chrome.progress()).toBe('');
    show({ winnerIds: ['p2'] });
    expect(chrome.status()).toBe('Winter wins');
  });

  it('keeps the writing clock going: the Table, host and anchor tick every second, others now and then', () => {
    component.tick();
    expect(transport.submitGameAction).not.toHaveBeenCalled();
    for (let i = 1; i < BreakingNewsComponent.BACKUP_TICK_EVERY; i++) component.tick();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('TICK', {});

    transport.submitGameAction.calls.reset();
    viewAs('p1');
    component.tick();
    expect(transport.submitGameAction).toHaveBeenCalledTimes(1);

    transport.submitGameAction.calls.reset();
    show({ ...onAir });
    component.tick();
    show({ phase: 'Writing' }, { roundEndTime: undefined });
    component.tick();
    expect(transport.submitGameAction).not.toHaveBeenCalled();
  });

  it('sends nothing while paused', async () => {
    show({}, { isPaused: true });
    expect(text()).toContain('Paused');
    await component.toggleDone();
    expect(transport.submitGameAction).not.toHaveBeenCalled();
  });
});
