/**
 * Games a group can play to the end with no Table (shared screen): every player on their own phone or computer.
 * A game not listed here needs a Table, so a new game opts in once its Hand view
 * shows everything players need and nothing waits on a Table to move on.
 */
const TABLE_OPTIONAL_GAMES: ReadonlySet<string> = new Set([
    'Yacht', 'PictureBingo', 'Babble', 'Scatterbrain', 'OneAndOnly', 'GreatMinds',
    'BreakingNews', 'UniversalTranslator', 'Poppycock', 'Symbology', 'Wisecrack',
    'Pictophone', 'Deepfake', 'HotPotato', 'SushiTrain', 'CloverMinded', 'NomDeCode',
    'FourInARow', 'Farkle', 'AnimalSounds', 'CauldronChaos'
]);

export const isTableOptional = (gameId: string | null | undefined): boolean =>
    !!gameId && TABLE_OPTIONAL_GAMES.has(gameId);
