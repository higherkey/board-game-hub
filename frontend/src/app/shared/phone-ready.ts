/**
 * Games a group can play to the end with only phones, no Table (shared screen).
 * A game not listed here needs a Table, so a new game opts in once its Hand view
 * shows everything players need and nothing waits on a Table to move on.
 */
const PHONE_READY_GAMES: ReadonlySet<string> = new Set([
    'Yacht', 'PictureBingo', 'Babble', 'Scatterbrain', 'OneAndOnly', 'GreatMinds',
    'BreakingNews', 'UniversalTranslator', 'Poppycock', 'Symbology', 'Wisecrack',
    'Pictophone', 'Deepfake', 'HotPotato', 'SushiTrain', 'CloverMinded', 'NomDeCode',
    'FourInARow', 'Farkle', 'AnimalSounds', 'CauldronChaos'
]);

export const isPhoneReady = (gameId: string | null | undefined): boolean =>
    !!gameId && PHONE_READY_GAMES.has(gameId);
