import { clueLabel, clueProblem, needsSync, rating, shownClues, stem, stillWriting, wordKey } from './one-and-only.models';
import { oaoRoom, oaoState } from './one-and-only.testing';

describe('One & Only models', () => {
  it('labels a drawn clue by its giver, and a typed clue by its word', () => {
    const typed = { playerId: 'p2', text: 'Trunk', duplicate: false, struckBy: '' };
    const drawn = { ...typed, text: '', drawing: 'data:image/png;base64,AAAA' };
    expect(clueLabel(typed, 'Ann')).toBe('Trunk');
    expect(clueLabel(drawn, 'Ann')).toBe('Drawing by Ann');
  });

  it('normalizes words like the server', () => {
    expect(wordKey('  Café-au-Lait! ')).toBe('cafeaulait');
    expect(stem('boxes')).toBe('box');
    expect(stem('berries')).toBe('berry');
    expect(stem('glass')).toBe('glass');
    expect(stem('glasses')).toBe('glass');
    expect(stem('cats')).toBe('cat');
  });

  it('explains clues the server would refuse', () => {
    expect(clueProblem('', 'Football')).toBe('Write a clue first.');
    expect(clueProblem('two words', 'Football')).toBe('Just one word, no spaces.');
    expect(clueProblem('Footballs', 'Football')).toBe("That's the mystery word!");
    expect(clueProblem('ball', 'Football')).toBe('No pieces of the mystery word.');
    expect(clueProblem('Footballer', 'Football')).toBe('No pieces of the mystery word.');
    expect(clueProblem('Soccer', 'Football')).toBeNull();
    expect(clueProblem('a'.repeat(25), 'Football')).toBe('Keep it short: one word.');
  });

  it('shows only clues that were not crossed out', () => {
    const state = oaoState({
      clues: [
        { playerId: 'p2', text: 'Trunk', duplicate: true, struckBy: '' },
        { playerId: 'p3', text: 'Grey', duplicate: false, struckBy: '' },
        { playerId: 'p4', text: 'Gray', duplicate: false, struckBy: 'p2' }
      ]
    });
    expect(shownClues(state).map(c => c.text)).toEqual(['Grey']);
  });

  it('knows who is still writing and when the server needs a nudge', () => {
    const state = oaoState({ clues: [{ playerId: 'p2', text: 'Trunk', duplicate: false, struckBy: '' }] });
    const room = oaoRoom(state);
    expect(stillWriting(room, state)).toEqual(['p3']);
    expect(needsSync(room, state)).toBeFalse();

    (room.players.find(p => p.connectionId === 'p3') as { isConnected?: boolean }).isConnected = false;
    expect(stillWriting(room, state)).toEqual([]);
    expect(needsSync(room, state)).toBeTrue();
  });

  it('rates the final score', () => {
    expect(rating(5, 5)).toContain('Perfect');
    expect(rating(0, 5)).toContain('Play again');
  });
});
