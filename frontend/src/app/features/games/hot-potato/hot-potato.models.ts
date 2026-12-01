export type HotPotatoPhase = 'Ready' | 'Passing' | 'Popped' | 'GameOver';

/** Mirrors HotPotatoState on the server. The fuse itself stays on the server, so nobody can read it. */
export interface HotPotatoState {
  phase: HotPotatoPhase;
  playerOrder: string[];
  names: Record<string, string | null>;
  /** Merge patches can leave removed keys as null; treat null as zero. */
  stars: Record<string, number | null>;
  splats: Record<string, number | null>;
  holderId: string;
  previousHolderId: string;
  /** Goes up on every toss; a screen plays the catch only when it changes. */
  tossId: number;
  potatoNumber: number;
  totalPotatoes: number;
  /** 0 cool to 3 about to pop. */
  heat: number;
  nextPotatoAt?: string | null;
  poppedOnId: string;
  winnerIds: string[];
}

/** Seat colours: bright, easy to tell apart, and named so little players can say "I'm orange!". */
export const SEAT_COLOURS = [
  { name: 'orange', fill: 'oklch(72% 0.18 50)' },
  { name: 'blue', fill: 'oklch(62% 0.17 250)' },
  { name: 'green', fill: 'oklch(68% 0.17 145)' },
  { name: 'purple', fill: 'oklch(58% 0.19 305)' },
  { name: 'pink', fill: 'oklch(70% 0.17 355)' },
  { name: 'teal', fill: 'oklch(66% 0.12 195)' },
  { name: 'yellow', fill: 'oklch(85% 0.16 95)' },
  { name: 'red', fill: 'oklch(60% 0.2 27)' }
] as const;

export interface Seat {
  id: string;
  name: string;
  initial: string;
  colour: string;
  colourName: string;
  stars: number;
  splats: number;
  /** Position on the Table's circle, in percent of the stage. */
  x: number;
  y: number;
}

/** Players around a circle, first player at the top, going clockwise. */
export function seatsFor(state: HotPotatoState): Seat[] {
  const count = state.playerOrder.length;
  return state.playerOrder.map((id, i) => {
    const name = state.names[id] ?? 'Player';
    const angle = -Math.PI / 2 + (2 * Math.PI * i) / Math.max(count, 1);
    const colour = SEAT_COLOURS[i % SEAT_COLOURS.length];
    return {
      id,
      name,
      initial: (Array.from(name.trim())[0] ?? '?').toUpperCase(),
      colour: colour.fill,
      colourName: colour.name,
      stars: state.stars[id] ?? 0,
      splats: state.splats[id] ?? 0,
      x: 50 + 40 * Math.cos(angle),
      y: 50 + 38 * Math.sin(angle)
    };
  });
}
