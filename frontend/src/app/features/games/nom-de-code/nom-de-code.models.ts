export type NomDeCodeTeam = 'Red' | 'Blue';
export type NomDeCodeCardType = NomDeCodeTeam | 'Neutral' | 'Assassin';
export type NomDeCodePhase = 'Setup' | 'ClueGiving' | 'Guessing' | 'GameOver';

export interface NomDeCodeCard {
  id: number;
  word: string;
  type: NomDeCodeCardType | null;
  isRevealed: boolean;
  /** The team that guessed it; null for cards shown only because the game ended. */
  revealedBy?: NomDeCodeTeam | null;
}

export interface NomDeCodeClue {
  word: string;
  number: number;
  team: NomDeCodeTeam;
  giverId: string;
}

export interface NomDeCodeTurn {
  team: NomDeCodeTeam;
  clue: string;
  number: number;
  guesses: { word: string; type: NomDeCodeCardType }[];
}

/** Mirrors NomDeCodeState on the server. Merge patches can leave removed keys as null, so maps allow null. */
export interface NomDeCodeState {
  phase: NomDeCodePhase;
  playerOrder: string[];
  names: Record<string, string | null>;
  teams: Record<string, NomDeCodeTeam | null>;
  redSpymasterId: string;
  blueSpymasterId: string;
  startingTeam: NomDeCodeTeam;
  currentTeam: NomDeCodeTeam;
  grid: NomDeCodeCard[];
  currentClue?: NomDeCodeClue | null;
  guessesLeft: number;
  guessesMade: number;
  pointers: Record<string, number | null>;
  redTotal: number;
  blueTotal: number;
  redFound: number;
  blueFound: number;
  lastRevealedId?: number | null;
  revealCount: number;
  log: NomDeCodeTurn[];
  winner?: NomDeCodeTeam | null;
  winReason?: 'AllFound' | 'Assassin' | null;
}

export interface TeamMember {
  id: string;
  name: string;
  initial: string;
  isSpymaster: boolean;
}

export const MAX_CLUE_NUMBER = 9;
export const MAX_CLUE_LENGTH = 24;

export function other(team: NomDeCodeTeam): NomDeCodeTeam {
  return team === 'Red' ? 'Blue' : 'Red';
}

export function spymasterOf(state: NomDeCodeState, team: NomDeCodeTeam): string {
  return team === 'Red' ? state.redSpymasterId : state.blueSpymasterId;
}

export function membersOf(state: NomDeCodeState, team: NomDeCodeTeam): TeamMember[] {
  const spymaster = spymasterOf(state, team);
  return state.playerOrder
    .filter(id => state.teams[id] === team)
    .map(id => {
      const name = state.names[id] ?? 'Player';
      return { id, name, initial: (Array.from(name.trim())[0] ?? '?').toUpperCase(), isSpymaster: id === spymaster };
    })
    // Spymaster first, so each team list reads "who holds the key, then the agents".
    .sort((a, b) => Number(b.isSpymaster) - Number(a.isSpymaster));
}

/** Same rules as the server: one word that isn't, and isn't part of, a word still on the board. */
export function clueProblem(state: NomDeCodeState, clue: string): string | null {
  const trimmed = clue.trim();
  if (!trimmed) return 'Type a clue';
  if (trimmed.length > MAX_CLUE_LENGTH) return 'That clue is too long';
  if (!/^[\p{L}\p{N}]+(?:['’-][\p{L}\p{N}]+)*$/u.test(trimmed)) return 'One word only';
  const normal = normalize(trimmed);
  const clash = state.grid.find(c => !c.isRevealed && (normalize(c.word).includes(normal) || normal.includes(normalize(c.word))));
  return clash ? `"${clash.word}" is on the board` : null;
}

/** Why the host can't start yet, or null when both teams are ready. Mirrors the server. */
export function setupProblem(state: NomDeCodeState): string | null {
  for (const team of ['Red', 'Blue'] as NomDeCodeTeam[]) {
    const members = membersOf(state, team);
    if (members.length < 2) return `${team} needs at least 2 players`;
    if (!members.some(m => m.isSpymaster)) return `${team} needs a spymaster`;
  }
  return null;
}

function normalize(word: string): string {
  return word.toLowerCase().replace(/[^\p{L}\p{N}]/gu, '');
}
