import { allWritten, canRun, revealRows, scoreEntries, statusLine, voters, writers } from './poppycock.models';
import { poppyRoom, poppyState, votingState } from './poppycock.testing';

describe('Poppycock models', () => {
  it('seats every Hand but the Dasher and the Table as writers', () => {
    const state = poppyState({ playerSubmissions: { p2: 'A boat' } });
    const room = poppyRoom(state);
    expect(writers(room, state).map(s => [s.id, s.done])).toEqual([['p2', true], ['p3', false]]);
    expect(allWritten(room, state)).toBeFalse();
    expect(statusLine(room, state)).toBe('Writing fakes: 1 of 2 in');
  });

  it('says the Dasher opens the vote once every fake is in', () => {
    const state = poppyState({ playerSubmissions: { p2: 'A boat', p3: 'A hat' } });
    const room = poppyRoom(state);
    expect(allWritten(room, state)).toBeTrue();
    expect(statusLine(room, state)).toBe('All in. Isaac opens the vote');
  });

  it('lists the choices in the server order with authors and who fell for each', () => {
    const state = votingState({ votes: { p2: 'p3', p3: 'REAL' }, phase: 'Result' });
    const rows = revealRows(poppyRoom(state), state);
    expect(rows.map(r => r.letter)).toEqual(['A', 'B', 'C']);
    expect(rows[0]).toEqual(jasmine.objectContaining({ isReal: false, authors: ['Mia'], voters: ['Grandma'] }));
    expect(rows[1]).toEqual(jasmine.objectContaining({ isReal: true, voters: ['Mia'] }));
  });

  it('tracks voters and lets the Dasher or host run the round', () => {
    const state = votingState({ votes: { p2: 'REAL' } });
    const room = poppyRoom(state);
    expect(voters(room, state).map(s => s.done)).toEqual([true, false]);
    expect(statusLine(room, state)).toBe('Voting: 1 of 2');
    expect(canRun(room, state, 'p1')).toBeTrue();
    expect(canRun(room, state, 'p2')).toBeFalse();
    expect(canRun(room, { ...state, dasherId: 'p3' }, 'p3')).toBeTrue();
  });

  it('ranks Hands by score for the scoreboard and leaves the Table off', () => {
    const entries = scoreEntries(poppyRoom(poppyState()), 'p3');
    expect(entries.map(e => e.name)).toEqual(['Grandma', 'Isaac', 'Mia']);
    expect(entries.find(e => e.id === 'p1')!.active).toBeTrue();
    expect(entries.find(e => e.id === 'p3')!.isMe).toBeTrue();
  });
});
