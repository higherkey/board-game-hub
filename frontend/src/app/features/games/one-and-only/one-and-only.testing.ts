import { Room } from '../../../services/signalr.service';
import { OneAndOnlyState } from './one-and-only.models';

/** Test fixtures for One & Only specs: three Hands (p1 guesses) and an optional TV. */
export function oaoState(overrides: Partial<OneAndOnlyState> = {}): OneAndOnlyState {
  return {
    phase: 'Writing', playerOrder: ['p1', 'p2', 'p3'], names: { p1: 'Isaac', p2: 'Grandma', p3: 'Mia' },
    cardNumber: 1, totalCards: 5, cardsUsed: 0, turn: 1,
    options: ['Piano', 'Moon', 'Elephant', 'Kettle', 'Volcano'], pickedNumber: 3, approvers: [],
    word: 'Elephant', guesserId: 'p1', clues: [], guess: '', result: '', burnedCard: false,
    correct: 0, missed: 0, passed: 0, history: [],
    ...overrides
  };
}

export function oaoRoom(state: OneAndOnlyState, screen = true): Room {
  return {
    code: 'TEST', state: 'Playing', gameType: 'OneAndOnly', isPaused: false,
    players: [
      ...(screen ? [{ connectionId: 'tv', name: 'TV', score: 0, isHost: true, isReady: true, isScreen: true }] : []),
      { connectionId: 'p1', name: 'Isaac', score: 0, isHost: false, isReady: true, isScreen: false },
      { connectionId: 'p2', name: 'Grandma', score: 0, isHost: false, isReady: true, isScreen: false },
      { connectionId: 'p3', name: 'Mia', score: 0, isHost: false, isReady: true, isScreen: false }
    ],
    gameData: state, roundNumber: 1, settings: { timerDurationSeconds: 0 }
  } as unknown as Room;
}
