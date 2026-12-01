import { KIDS_TAG, gameTags, hasTag, isKidsGame } from './game-tags';

describe('game tags', () => {
    it('splits and trims the tag string', () => {
        expect(gameTags({ tags: 'Dice, Party ,Luck,' })).toEqual(['Dice', 'Party', 'Luck']);
        expect(gameTags({ tags: '' })).toEqual([]);
        expect(gameTags({ tags: undefined as unknown as string })).toEqual([]);
    });

    it('matches whole tags only', () => {
        expect(hasTag({ tags: 'Teams,Word' }, 'Team', 'Teams')).toBeTrue();
        expect(hasTag({ tags: 'Teams,Word' }, 'Team')).toBeFalse();
    });

    it('spots kids games by the Kids tag', () => {
        expect(KIDS_TAG).toBe('Kids');
        expect(isKidsGame({ tags: 'Drawing,Party,Humor,Kids' })).toBeTrue();
        expect(isKidsGame({ tags: 'Strategy,Classic,Family' })).toBeFalse();
        expect(isKidsGame({ tags: 'Kidsish' })).toBeFalse();
    });
});
