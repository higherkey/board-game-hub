import { ComponentFixture, TestBed } from '@angular/core/testing';
import { BreakingNewsComponent } from './breaking-news.component';
import { BreakingNewsState, broadcastElapsedMs, lineMs, scrollPosition, standings, timeSpanMs, totalMs, writerCards } from './breaking-news.models';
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
    msPerWord: 500,
    editsLeft: { p2: 4, p3: 0 },
    laughs: [],
    laughsEarned: {},
    breakingEarned: [],
    broadcast: [
      { id: 0, segments: [{ text: 'Tonight', authorId: '', isBlank: false }, { text: 'is', authorId: '', isBlank: false }, { text: 'wobbly', authorId: 'p2', isBlank: true }], bulletinBy: '' },
      { id: 1, segments: [{ text: 'A moose is loose', authorId: 'p3', isBlank: false }], bulletinBy: 'p3' },
      { id: 2, segments: [{ text: 'Watch', authorId: '', isBlank: false }, { text: 'out', authorId: '', isBlank: false }, { text: 'for', authorId: '', isBlank: false }, { text: 'llamas', authorId: '', isBlank: true }], bulletinBy: null },
      { id: 3, segments: [{ text: 'Goodnight', authorId: '', isBlank: false }, { text: 'kangaroos', authorId: 'p3', isBlank: false, editedBy: 'p3', original: 'everyone' }], bulletinBy: null }
    ]
  };

  const words = (selector: string): string[] =>
    Array.from(fixture.nativeElement.querySelectorAll(selector) as NodeListOf<HTMLElement>).map(e => e.textContent!.trim());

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
      scriptTitle: "Tonight's Weather", scriptIcon: '🌦️', scriptIconClass: 'bi-cloud-sun', scriptIndex: 0, scriptLines: [],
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

  it('renders the script icon as a decorative Bootstrap Icon', () => {
    const icon = fixture.nativeElement.querySelector('.desk .icon i') as HTMLElement;
    expect(icon.classList).toContain('bi-cloud-sun');
    expect(icon.parentElement?.getAttribute('aria-hidden')).toBe('true');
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

  it('shows the anchor the whole script on a white-on-black teleprompter that scrolls by itself', () => {
    show(onAir);
    viewAs('p1');
    expect(fixture.nativeElement.querySelector('.prompter.is-anchor')).not.toBeNull();
    expect(fixture.nativeElement.querySelectorAll('.pline').length).toBe(4);
    expect(words('.w.blank')).toContain('wobbly');
    expect(words('.w.edited')).toEqual(['kangaroos']);
    expect(fixture.nativeElement.querySelector('.pline.is-bulletin .breaking-tag').textContent).toContain('BREAKING');
    expect(chrome.status()).toBe('You are live! Read it out');
    expect(fixture.nativeElement.querySelector('.live-bug')).not.toBeNull();
    // No buttons to drive it: it scrolls, and the anchor has nothing to edit.
    expect(button('Next line')).toBeUndefined();
    expect(fixture.nativeElement.querySelector('.upcoming')).toBeNull();
    expect(button('Laugh')).toBeUndefined();
  });

  it('lets a writer swap a word in a line the anchor hasn\'t reached, but not the line on air or the next one', async () => {
    show(onAir);
    expect(chrome.status()).toBe('Sabotage the script!');
    expect(text()).toContain('4 swaps left');
    const upcoming = words('.upcoming .word');
    expect(upcoming).toEqual(['Watch', 'out', 'for', 'llamas', 'Goodnight', 'kangaroos']);
    expect(upcoming).not.toContain('Tonight');

    button('Watch')!.click();
    fixture.detectChanges();
    expect(text()).toContain('Swap Watch for');
    component.editText = '  Run ';
    await component.applyEdit();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('EDIT_WORD', { lineId: 2, index: 0, text: 'Run' });

    // As it scrolls on, the next lines lock.
    component.scrollLine = 1;
    fixture.detectChanges();
    expect(words('.upcoming .word')).toEqual(['Goodnight', 'kangaroos']);

    show({ editsLeft: { p2: 0 } });
    expect(fixture.nativeElement.querySelector('.upcoming')).toBeNull();
    expect(text()).toContain("You've used your swaps");
  });

  it('lets anyone but the anchor laugh at the line on air once, and the Table counts them', async () => {
    show(onAir);
    viewAs('p3');
    button('Laugh')!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('LAUGH', { lineId: 0 });

    show({ laughs: ['0:p3', '0:p2'] });
    expect(button('Laughed')!.disabled).toBeTrue();
    viewAs('screen', { isTable: true });
    expect(fixture.nativeElement.querySelector('.pline .laughs').textContent).toContain('2');
  });

  it('shows a writer how close they are to earning Breaking News, then lets them cut in once', async () => {
    show({ ...onAir, laughsEarned: { p2: 1 }, bulletins: { p2: 'Cheese prices soar' } });
    expect(text()).toContain('(1 of 2)');
    expect(button('Breaking News!')).toBeUndefined();

    show({ breakingEarned: ['p2'] });
    expect(text()).toContain('You earned Breaking News!');
    expect(component.breakingText).toBe('Cheese prices soar');
    button('Breaking News!')!.click();
    await fixture.whenStable();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('INTERRUPT', { text: 'Cheese prices soar' });

    show({ bulletinsPlayed: ['p2'] });
    expect(button('Breaking News!')).toBeUndefined();
    expect(text()).toContain('Your Breaking News aired');
  });

  it('times the teleprompter from the room clock, standing still while paused', () => {
    const live = { ...state, ...onAir } as BreakingNewsState;
    const total = totalMs(live);
    expect(lineMs(live, live.broadcast[0])).toBe(2500);
    const ends = Date.parse('2026-11-29T12:01:00Z');

    expect(broadcastElapsedMs(live, { roundEndTime: '2026-11-29T12:01:00Z' }, ends - total - 1000)).toBe(-1000);
    expect(scrollPosition(live, -1000)).toEqual({ line: 0, progress: 0 });
    expect(scrollPosition(live, 2500 + 1250).line).toBe(1);
    expect(scrollPosition(live, total + 5).line).toBe(3);

    // Paused with 3 s left: the same place however long the pause.
    expect(timeSpanMs('00:00:03.5000000')).toBe(3500);
    expect(timeSpanMs('1.00:00:01')).toBe(86401000);
    const paused = { isPaused: true, roundEndTime: '2026-11-29T12:01:00Z', timeRemainingWhenPaused: '00:00:03' };
    expect(broadcastElapsedMs(live, paused, ends + 600000)).toBe(total - 3000);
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

  it('credits a writer\'s own words and live swaps, not the spare ones', () => {
    const cards = writerCards({ ...state, ...onAir } as BreakingNewsState);
    expect(cards.find(c => c.id === 'p2')!.words).toEqual(['wobbly']);
    // Ada's spare word isn't hers, but the word she swapped in live is.
    expect(cards.find(c => c.id === 'p3')!.words).toEqual(['kangaroos']);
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

    // On air the clock keepers tick too, so the server moves the line along and opens the vote on time.
    transport.submitGameAction.calls.reset();
    show({ ...onAir });
    component.tick();
    expect(transport.submitGameAction).toHaveBeenCalledOnceWith('TICK', {});

    transport.submitGameAction.calls.reset();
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
