import { GAME_STATUS, GAME_STATUS_ORDER, canHost, isPlayable, statusInfo, statusRank } from './game-status';

describe('game status', () => {
    it('gives every status a plain label, in shelf order', () => {
        expect(GAME_STATUS_ORDER.map(s => GAME_STATUS[s].label)).toEqual(['Live', 'Beta', 'Under construction', 'Coming soon']);
        expect(GAME_STATUS_ORDER.map(s => statusRank({ status: s }))).toEqual([0, 1, 2, 3]);
    });

    it('lets Live and Beta games be hosted, Under construction tried early, and Coming soon wait', () => {
        expect(GAME_STATUS_ORDER.map(s => isPlayable({ status: s }))).toEqual([true, true, false, false]);
        expect(GAME_STATUS_ORDER.map(s => canHost({ status: s }))).toEqual([true, true, true, false]);
    });

    it('treats an unknown status as Coming soon', () => {
        expect(statusInfo('Retired').label).toBe('Coming soon');
    });
});
