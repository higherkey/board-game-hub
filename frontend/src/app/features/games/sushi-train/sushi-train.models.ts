export type SushiType =
  | 'NigiriEgg' | 'NigiriSalmon' | 'NigiriSquid' | 'Wasabi'
  | 'Maki1' | 'Maki2' | 'Maki3' | 'Tempura' | 'Sashimi' | 'Dumpling' | 'Pudding' | 'Chopsticks';

export interface SushiCard {
  id: string;
  type: SushiType;
  value?: number;
  /** Played on the latest turn. */
  isNew?: boolean;
}

export interface SushiScoreLine {
  label: string;
  points: number;
}

/** Mirrors SushiPlayerState on the server. */
export interface SushiPlayerState {
  playerId: string;
  playerName: string;
  hand: SushiCard[];
  tableau: SushiCard[];
  puddings: SushiCard[];
  selectedCardId?: string | null;
  selectedCardId2?: string | null;
  isUsingChopsticks: boolean;
  hasSelected: boolean;
  roundScore: number;
  totalScore: number;
  lastRoundLines?: SushiScoreLine[] | null;
  puddingScore?: number;
}

/** Mirrors SushiTrainState on the server. Merge patches can leave removed keys as null, so maps allow null. */
export interface SushiTrainState {
  round: number;
  playerStates: Record<string, SushiPlayerState | null>;
  playerOrder?: string[] | null;
  handSize?: number;
  isRoundOver: boolean;
  isGameOver: boolean;
  winnerIds?: string[] | null;
}

export const TOTAL_ROUNDS = 3;

export interface DishInfo {
  emoji: string;
  name: string;
  /** How it scores, in a few words for the card. */
  hint: string;
  /** Card colour family, used by the stylesheet. */
  tone: 'nigiri' | 'wasabi' | 'maki' | 'tempura' | 'sashimi' | 'dumpling' | 'pudding' | 'chopsticks';
  /** Maki icons on the card. */
  rolls?: number;
}

export const DISHES: Record<SushiType, DishInfo> = {
  NigiriEgg: { emoji: '🍳', name: 'Egg Nigiri', hint: '1 point', tone: 'nigiri' },
  NigiriSalmon: { emoji: '🍣', name: 'Salmon Nigiri', hint: '2 points', tone: 'nigiri' },
  NigiriSquid: { emoji: '🦑', name: 'Squid Nigiri', hint: '3 points', tone: 'nigiri' },
  Wasabi: { emoji: '🟢', name: 'Wasabi', hint: 'Next nigiri x3', tone: 'wasabi' },
  Maki1: { emoji: '🍙', name: 'Maki Roll', hint: 'Most rolls: 6', tone: 'maki', rolls: 1 },
  Maki2: { emoji: '🍙', name: 'Maki Rolls', hint: 'Most rolls: 6', tone: 'maki', rolls: 2 },
  Maki3: { emoji: '🍙', name: 'Maki Rolls', hint: 'Most rolls: 6', tone: 'maki', rolls: 3 },
  Tempura: { emoji: '🍤', name: 'Tempura', hint: '2 = 5 points', tone: 'tempura' },
  Sashimi: { emoji: '🐟', name: 'Sashimi', hint: '3 = 10 points', tone: 'sashimi' },
  Dumpling: { emoji: '🥟', name: 'Dumpling', hint: '1 3 6 10 15', tone: 'dumpling' },
  Pudding: { emoji: '🍮', name: 'Pudding', hint: 'Most at the end: 6', tone: 'pudding' },
  Chopsticks: { emoji: '🥢', name: 'Chopsticks', hint: 'Take 2 later', tone: 'chopsticks' }
};

export const dish = (type: SushiType | string): DishInfo =>
  DISHES[type as SushiType] ?? { emoji: '❓', name: String(type), hint: '', tone: 'nigiri' };

/** Players in seat order, skipping any the server has dropped. */
export function seats(state: SushiTrainState): SushiPlayerState[] {
  const all = Object.values(state.playerStates ?? {}).filter((p): p is SushiPlayerState => !!p);
  const order = state.playerOrder ?? [];
  const seated = order.map(id => state.playerStates[id]).filter((p): p is SushiPlayerState => !!p);
  return [...seated, ...all.filter(p => !order.includes(p.playerId))];
}

/** Cards picked this round, out of the hand size (the first turn is plate 1). */
export function plateNumber(state: SushiTrainState): number {
  const anyone = seats(state)[0];
  if (!anyone || !state.handSize) return 0;
  return Math.min(state.handSize, state.handSize - anyone.hand.length + 1);
}

/** A plate grouped by dish, in the order dishes were first played, with Wasabi-boosted nigiri marked. */
export interface PlateGroup {
  type: SushiType;
  count: number;
  isNew: boolean;
  /** Maki icons in the group. */
  rolls: number;
}

export function groupPlate(cards: SushiCard[]): PlateGroup[] {
  const groups: PlateGroup[] = [];
  for (const card of cards ?? []) {
    const key: SushiType = card.type.startsWith('Maki') ? 'Maki1' : card.type;
    let group = groups.find(g => g.type === key);
    if (!group) {
      group = { type: key, count: 0, isNew: false, rolls: 0 };
      groups.push(group);
    }
    group.count++;
    group.isNew ||= !!card.isNew;
    group.rolls += dish(card.type).rolls ?? 0;
  }
  return groups;
}

/** Wasabi waiting for a nigiri on this plate. */
export function openWasabi(cards: SushiCard[]): number {
  let open = 0;
  for (const card of cards ?? []) {
    if (card.type === 'Wasabi') open++;
    else if (card.type.startsWith('Nigiri') && open > 0) open--;
  }
  return open;
}
