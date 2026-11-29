import { areTilesAdjacent, findWordPath, tileLetters, wordFromPath } from './babble-board';

describe('babble-board', () => {
  // A B C D / E F G H / I J K L / M N O P
  const grid = 'ABCDEFGHIJKLMNOP'.split('');

  it('treats sideways and diagonal neighbours as touching, and nothing across a row edge', () => {
    expect(areTilesAdjacent(0, 1, 4)).toBeTrue();
    expect(areTilesAdjacent(0, 5, 4)).toBeTrue();
    expect(areTilesAdjacent(3, 4, 4)).toBeFalse();
    expect(areTilesAdjacent(0, 2, 4)).toBeFalse();
    expect(areTilesAdjacent(0, 0, 4)).toBeFalse();
  });

  it('reads a Q tile as QU', () => {
    expect(tileLetters('q')).toBe('QU');
    expect(wordFromPath([0, 1], ['Q', 'I', 'T', 'E'])).toBe('QUI');
  });

  it('finds a trace through touching tiles, each used once', () => {
    expect(findWordPath('fab', grid)).toEqual([5, 0, 1]);
    expect(findWordPath('ABA', grid)).toBeNull();
    expect(findWordPath('AD', grid)).toBeNull();
    expect(findWordPath('QUIT', ['Q', 'I', 'T', 'E'])).toEqual([0, 1, 2]);
    expect(findWordPath('QIT', ['Q', 'I', 'T', 'E'])).toBeNull();
  });
});
