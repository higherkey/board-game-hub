import { Room } from '../../../services/signalr.service';
import { PoppycockState } from './poppycock.models';

/** Test fixtures: Dasher p1 (the host), writers p2 and p3, and an optional Table. */
export function poppyState(overrides: Partial<PoppycockState> = {}): PoppycockState {
  return {
    phase: 'Faking',
    currentPrompt: { word: 'Groke', realDefinition: 'To stare at someone who is eating, hoping they will share.', category: 'What does it mean?', kind: 'Words' },
    dasherId: 'p1',
    category: 'Words',
    playerSubmissions: {},
    votes: {},
    correctSubmissions: [],
    options: [],
    voterIds: [],
    dasherBonus: false,
    scored: false,
    usedWords: ['Groke'],
    ...overrides
  };
}

export function votingState(overrides: Partial<PoppycockState> = {}): PoppycockState {
  return poppyState({
    phase: 'Voting',
    playerSubmissions: { p2: 'A small Scottish boat', p3: 'To laugh with a full mouth' },
    options: [
      { id: 'p3', text: 'To laugh with a full mouth', authorIds: ['p3'] },
      { id: 'REAL', text: 'To stare at someone who is eating, hoping they will share.', authorIds: [] },
      { id: 'p2', text: 'A small Scottish boat', authorIds: ['p2'] }
    ],
    voterIds: ['p2', 'p3'],
    ...overrides
  });
}

export function poppyRoom(state: PoppycockState, screen = true, roundScores: Record<string, number> = {}): Room {
  return {
    code: 'TEST', state: state.phase === 'Result' ? 'Finished' : 'Playing', gameType: 'Poppycock', isPaused: false,
    resultPhase: state.phase === 'Result' ? 'RoundResults' : null,
    players: [
      ...(screen ? [{ connectionId: 'tv', name: 'TV', score: 0, isHost: false, isReady: true, isScreen: true }] : []),
      { connectionId: 'p1', name: 'Isaac', score: 3, isHost: true, isReady: true, isScreen: false },
      { connectionId: 'p2', name: 'Grandma', score: 5, isHost: false, isReady: true, isScreen: false },
      { connectionId: 'p3', name: 'Mia', score: 1, isHost: false, isReady: true, isScreen: false }
    ],
    gameData: state, roundNumber: 1, roundScores, settings: { timerDurationSeconds: 0, totalRounds: 3 }
  } as unknown as Room;
}
