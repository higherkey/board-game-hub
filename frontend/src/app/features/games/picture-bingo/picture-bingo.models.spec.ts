import { Room } from '../../../services/signalr.service';
import {
  BINGO_PICTURES, BingoPacer, PeekTracker, REVEAL_MS,
  bingoEntries, bingoProgress, bingoStatus, displayName, picture
} from './picture-bingo.models';
import { T0, bingoRoom, bingoState, iso } from './picture-bingo.testing';

describe('Picture Bingo models', () => {
  it('knows every picture the server can call, and falls back for an unknown one', () => {
    expect(Object.keys(BINGO_PICTURES).length).toBe(30);
    expect(picture('cow').name).toBe('Cow');
    expect(picture('nope').emoji).toBe('❔');
    expect(picture(null).name).toBe('');
  });

  it('names a buddy card after both players', () => {
    expect(displayName({ playerName: 'Grandma', buddyName: 'Mia' })).toBe('Mia and Grandma');
    expect(displayName({ playerName: 'Isaac', buddyName: '' })).toBe('Isaac');
    expect(displayName(undefined)).toBe('Someone');
  });

  it('describes the round, bingo and the end of the game', () => {
    expect(bingoStatus(null, 'p1')).toBe('');
    expect(bingoStatus(bingoState(), 'p1')).toBe('Find a line');
    expect(bingoStatus(bingoState({ shape: 'Corners' }), 'p1')).toBe('Find four corners');
    expect(bingoStatus(bingoState({ phase: 'RoundOver', roundWinnerIds: ['p1'] }), 'p1')).toBe('Bingo!');
    expect(bingoStatus(bingoState({ phase: 'RoundOver', roundWinnerIds: ['p2'] }), 'p1')).toBe('Bingo for Mia and Grandma');
    expect(bingoStatus(bingoState({ phase: 'RoundOver' }), 'p1')).toBe('No bingo this round');
    expect(bingoStatus(bingoState({ phase: 'GameOver', winnerIds: ['p2'] }), 'p1')).toBe('Mia and Grandma wins');
    expect(bingoStatus(bingoState({ phase: 'GameOver', winnerIds: ['p1', 'p2'] }), 'p1')).toBe('Isaac and Mia and Grandma tie');
    expect(bingoStatus(bingoState({ phase: 'GameOver' }), 'p1')).toBe('Game over');
    expect(bingoProgress(bingoState({ round: 2 }))).toBe('Round 2 of 3');
    expect(bingoProgress(bingoState({ phase: 'GameOver' }))).toBe('');
  });

  it('ranks the scores and marks me and the round winners', () => {
    const entries = bingoEntries(bingoState({ roundWinnerIds: ['p2'] }), 'p1');
    expect(entries.map(e => e.name)).toEqual(['Mia and Grandma', 'Isaac']);
    expect(entries[0].active).toBeTrue();
    expect(entries[1].isMe).toBeTrue();
    expect(bingoEntries(null, 'p1')).toEqual([]);
  });

  describe('BingoPacer', () => {
    it('lets the Table pace, or the first phone when there is no Table', () => {
      const state = bingoState();
      expect(BingoPacer.isPacer(bingoRoom(state), 'tv', true)).toBeTrue();
      expect(BingoPacer.isPacer(bingoRoom(state), 'p1', false)).toBeFalse();
      expect(BingoPacer.isPacer(bingoRoom(state, false), 'p1', false)).toBeTrue();
      expect(BingoPacer.isPacer(bingoRoom(state, false), 'p2', false)).toBeFalse();
      expect(BingoPacer.isPacer(null, 'p1', false)).toBeFalse();
    });

    it('asks for the next call when it is due, then waits before asking again', () => {
      const pacer = new BingoPacer();
      const room = bingoRoom(bingoState());
      expect(pacer.next(room, T0 + 7000)).toBeNull();
      expect(pacer.next(room, T0 + 8000)).toEqual({ type: 'NEXT_CALL', payload: { callNumber: 1 } });
      expect(pacer.next(room, T0 + 8500)).toBeNull();
      expect(pacer.next(room, T0 + 10100)).toEqual({ type: 'NEXT_CALL', payload: { callNumber: 1 } });
    });

    it('asks for the next round after a bingo, and never while paused', () => {
      const pacer = new BingoPacer();
      const room = bingoRoom(bingoState({ phase: 'RoundOver', nextRoundAt: iso(T0 + 8000) }));
      expect(pacer.next(room, T0)).toBeNull();
      expect(pacer.next(room, T0 + 8000)).toEqual({ type: 'NEXT_ROUND', payload: { round: 1 } });
      expect(pacer.next({ ...room, isPaused: true } as Room, T0 + 20000)).toBeNull();
      expect(pacer.next(bingoRoom(bingoState({ phase: 'GameOver' })), T0 + 20000)).toBeNull();
    });
  });

  describe('PeekTracker', () => {
    it('starts a call it sees arrive from the start', () => {
      const peek = new PeekTracker();
      peek.elapsed(bingoState({ callNumber: 1 }), T0 + 9000);
      expect(peek.elapsed(bingoState({ callNumber: 2, calledAt: iso(T0) }), T0 + 9000)).toBe(0);
      expect(peek.elapsed(bingoState({ callNumber: 2, calledAt: iso(T0) }), T0 + 10000)).toBe(1000);
    });

    it('joins a call already showing part way through, from the server time', () => {
      expect(new PeekTracker().elapsed(bingoState({ calledAt: iso(T0) }), T0 + 2000)).toBe(2000);
      expect(new PeekTracker().elapsed(bingoState({ calledAt: iso(T0) }), T0 + 60000)).toBe(REVEAL_MS);
      expect(new PeekTracker().elapsed(bingoState({ currentCall: '' }), T0)).toBe(REVEAL_MS);
    });
  });
});
