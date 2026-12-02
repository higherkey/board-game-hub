/**
 * Short guides for the playable games, written from the backend game services
 * (FarkleService, YachtGameService, PictureBingoGameService, BabbleService/BabbleGameService,
 * CloverMindedGameService, FourInARowGameService, AnimalSoundsGameService, CauldronChaosGameService,
 * GreatMindsGameService, HotPotatoGameService, BreakingNewsGameService, PictophoneService,
 * OneAndOnlyService). Keep them in step when rules change.
 */
export interface GameGuide {
    stepsTitle: string;
    steps: { title: string; body: string }[];
    scoring?: { title: string; rows: [string, string][]; note?: string };
    notes?: { title: string; body: string }[];
}

export const GAME_GUIDES: Record<string, GameGuide> = {
    Farkle: {
        stepsTitle: 'How a turn works',
        steps: [
            { title: 'Roll', body: 'Roll all six dice from your phone. Everyone watches them land on the table.' },
            { title: 'Keep scoring dice', body: 'Pick up at least one scoring die: a 1, a 5, or a set. Roll the rest. Use all six and you roll them all again.' },
            { title: 'Bank or push', body: 'Bank your points, or keep rolling. Roll no scoring dice and you farkle: the turn scores nothing.' }
        ],
        scoring: {
            title: 'Scoring',
            rows: [
                ['Single 1', '100'], ['Single 5', '50'], ['Three 1s', '300'],
                ['Three of a kind, 2 to 6', 'Face × 100'], ['Four of a kind', '1,000'],
                ['Five of a kind', '2,000'], ['Six of a kind', '3,000'],
                ['Straight, 1 to 6', '1,500'], ['Three pairs', '1,500'],
                ['Four of a kind and a pair', '1,500'], ['Two triplets', '2,500']
            ],
            note: 'Your first bank needs 500 points or more. Reach 10,000 and everyone else gets one last turn.'
        },
        notes: [{ title: 'Fair dice', body: 'The server rolls every die, so the result is the same on every screen and nobody can tamper with it.' }]
    },
    Yacht: {
        stepsTitle: 'How a turn works',
        steps: [
            { title: 'Roll', body: 'Roll five dice, up to three times a turn.' },
            { title: 'Hold', body: 'Tap dice on your phone to keep them between rolls.' },
            { title: 'Score', body: 'Choose one empty box on your scorecard. Each box is used once, and a roll that does not fit scores 0 there.' }
        ],
        scoring: {
            title: 'Scorecard',
            rows: [
                ['Ones to Sixes', 'Sum of that number'], ['Three of a kind', 'Sum of all dice'],
                ['Four of a kind', 'Sum of all dice'], ['Full house', '25'], ['Small straight', '30'],
                ['Large straight', '40'], ['Yacht, five of a kind', '50'], ['Chance', 'Sum of all dice']
            ],
            note: 'Score 63 or more in Ones to Sixes for a 35-point bonus. Every Yacht after your first adds 100.'
        }
    },
    Pictophone: {
        stepsTitle: 'How a game works',
        steps: [
            { title: 'Write a prompt', body: 'Everyone writes something fun to draw on their phone. That starts their book.' },
            { title: 'Draw, then guess', body: 'Books go round the table. Draw the sentence you get, or write what you think the drawing shows. With an even number of players you draw your own prompt first, so every book ends on a guess.' },
            { title: 'Show the books', body: 'The host shows each book page by page on the TV. See how far "a cat in a hat" drifted.' }
        ],
        scoring: { title: 'Scoring', rows: [['Star on one of your pages', '1']], note: 'Star the pages you love. You cannot star your own. Most stars wins.' },
        notes: [
            { title: 'The timer', body: 'Each page has a timer. When it runs out, whatever you have so far is handed in, so nobody holds up the table.' }
        ]
    },
    PictureBingo: {
        stepsTitle: 'How a round works',
        steps: [
            { title: 'Watch the TV', body: 'The TV calls animals and foods one at a time. Each picture starts blurry and comes into focus.' },
            { title: 'Tap your card', body: 'Have it? Tap it on your phone. Tap while it is still blurry for a star. Tap one that has not been called and your card rests for two seconds.' },
            { title: 'Make the shape', body: 'Round 1 wants a line, round 2 the four corners, round 3 a big X. The first to finish gets bingo, and anyone who finishes on the same picture shares it.' }
        ],
        scoring: { title: 'Scoring', rows: [['Bingo', '5'], ['Star', '1']], note: 'Most points after three rounds wins.' },
        notes: [
            { title: 'Golden pictures', body: 'Now and then a picture is golden. Everyone who has it can also mark any one square they like.' },
            { title: 'Buddies', body: 'A little one can share a phone with a grown-up. Add a buddy on the phone and the card shows bigger pictures with both names.' }
        ]
    },
    Babble: {
        stepsTitle: 'How a round works',
        steps: [
            { title: 'Look', body: 'The table shows a grid of letters and starts the timer for everyone at once.' },
            { title: 'Find words', body: 'Type words on your phone by linking letters that touch, diagonals included. Use each letter once per word, three letters or more.' },
            { title: 'Compare', body: 'When time runs out, words found by more than one player score nothing. Find the ones nobody else did.' }
        ],
        scoring: {
            title: 'Scoring',
            rows: [['3 or 4 letters', '1'], ['5 letters', '2'], ['6 letters', '3'], ['7 letters', '5'], ['8 letters or more', '11']]
        }
    },
    CloverMinded: {
        stepsTitle: 'How a round works',
        steps: [
            { title: 'Write clues', body: 'Everyone gets a clover of four word cards. Write one clue for each pair of words that touch.' },
            { title: 'Solve together', body: 'One clover at a time, the group places and turns the four cards until every clue fits. Its writer watches and stays quiet.' },
            { title: 'Score as a team', body: 'Everyone shares one score, so help each other get every clover right.' }
        ],
        scoring: {
            title: 'Scoring',
            rows: [['All four right, first try', '6'], ['All four right, second try', '4'], ['Second try, some right', '1 per card']],
            note: 'After a wrong first try, the wrong cards come off and the group gets one more go.'
        }
    },
    GreatMinds: {
        stepsTitle: 'How a level works',
        steps: [
            { title: 'Focus', body: 'Everyone gets cards from 1 to 100: one each on level 1, two on level 2, up to 12. Tap Ready when you are focused.' },
            { title: 'Play in silence', body: 'No turns and no talking. When you think your lowest card is next, lift it up on your phone and let go.' },
            { title: 'Miss', body: 'Play while someone holds a lower card and the team loses a life. Every lower card is thrown away, then everyone refocuses.' }
        ],
        scoring: {
            title: 'Lives and Syncs',
            rows: [['Start', 'One life per player, one Sync'], ['Clear level 3, 6 or 9', '+1 life, +1 Sync'], ['Lose every life', 'Game over']],
            note: 'Ask for a Sync when the team is stuck. If everyone agrees, each player lays their lowest card face up. Clear all 12 levels to win together.'
        }
    },
    OneAndOnly: {
        stepsTitle: 'How a card works',
        steps: [
            { title: 'Pick', body: 'One player guesses. Their card has five secret words, and they pick one by number without looking.' },
            { title: 'Draw', body: 'Everyone else sees the picked word on their phone and draws one clue. With Draw clues off, they write one word instead. The TV never shows the word.' },
            { title: 'Check', body: 'Typed clues that match cancel out, plurals included. Drawings are crossed out by hand when they\'re too alike. Clue givers can ask to cross out others; the host approves, then shows the guesser.' },
            { title: 'Guess', body: 'The guesser sees the clues that are left and makes one guess, or passes.' }
        ],
        scoring: {
            title: 'The stack',
            rows: [['Right guess', '+1 for the team'], ['Pass', 'Lose this card'], ['Wrong guess', 'Lose this card and the next']],
            note: 'Everyone wins or loses together. The host\'s Rounds setting is how many cards are in the stack.'
        },
        notes: [{ title: 'Fair clues', body: 'A drawing has no letters or numbers. A typed clue can\'t be the mystery word or a piece of it, and your phone tells you before you send it.' }]
    },
    HotPotato: {
        stepsTitle: 'How a potato works',
        steps: [
            { title: 'Catch', body: 'The potato lands on someone\'s phone. Their whole screen turns into a big potato.' },
            { title: 'Toss', body: 'Tap anywhere to toss it. It flies to a surprise player, and the table shows it flying.' },
            { title: 'Pop', body: 'It pops at a secret time. Faster wobbles and ticks mean it\'s close. Whoever holds it gets splatted.' }
        ],
        scoring: {
            title: 'Stars',
            rows: [['Not holding it at the pop', '1 star'], ['Holding it at the pop', 'Splat, no star']],
            note: 'Nobody is ever out, so little ones play to the end. The host\'s Rounds setting is how many potatoes you play.'
        }
    },
    BreakingNews: {
        stepsTitle: 'How a story works',
        steps: [
            { title: 'Set up', body: 'One player is the news anchor. Everyone else secretly fills in the blanks of the anchor\'s script.' },
            { title: 'Go live', body: 'The teleprompter scrolls by itself while the anchor reads out loud. Writers keep swapping words in the lines the anchor hasn\'t reached yet.' },
            { title: 'Break the news', body: 'Laugh at the good lines. Two laughs on your words earn you one Breaking News interrupt to cut in with.' },
            { title: 'Vote', body: 'Everyone votes for the writer who made it funniest, and writers say whether the anchor kept a straight face. Then the next player anchors.' }
        ],
        scoring: {
            title: 'Points',
            rows: [['Each vote for a writer', '100'], ['Each laugh at a line with your words', '10'], ['Each writer who says the anchor kept a straight face', '50 to the anchor']],
            note: 'Blanks nobody filled get a spare word, which scores for nobody. The host\'s Rounds setting is how many stories you play, and the timer is how long writers get.'
        }
    },
    FourInARow: {
        stepsTitle: 'How a game works',
        steps: [
            { title: 'Drop', body: 'Take turns dropping a disc into one of seven columns from your phone.' },
            { title: 'Connect', body: 'Get four of your discs in a line, across, down or diagonally, and you win.' },
            { title: 'Draw', body: 'If all 42 spaces fill with no line of four, the game is a draw.' }
        ]
    },
    AnimalSounds: {
        stepsTitle: 'How a turn works',
        steps: [
            { title: 'Make the noise', body: 'The noisemaker sees a secret animal on their phone and makes its noise out loud. Sometimes there is a twist, like whispering or acting it out with no sound.' },
            { title: 'Tap the picture', body: 'Everyone else taps the matching animal. Little shows 4 big, easy pictures; Big shows 9 with tricky look-alikes.' },
            { title: 'Fill the barn', body: 'Every right tap puts an animal in the shared barn. Fill it together and everyone wins.' }
        ],
        scoring: {
            title: 'Scoring',
            rows: [['Right tap', '1'], ['Noisemaker, per right tap', '1'], ['Noisemaker with a twist, per right tap', '2']]
        }
    },
    CauldronChaos: {
        stepsTitle: 'How a game works',
        steps: [
            { title: 'Pick', body: 'Each player taps I read or Pictures. Picture players get big picture buttons and picture orders with extra time.' },
            { title: 'Shout', body: 'Your phone shows an order for a control on someone else\u2019s panel. Call it out so they do it before the timer runs out.' },
            { title: 'Brew', body: 'Finished orders fill the cauldron and move you up a level. Missed orders shake the stability meter.' }
        ],
        notes: [{ title: 'Who can lose', body: 'With everyone reading, the cauldron boils over when stability runs out. Mixed and picture games end with a celebration after three levels.' }]
    }
};

/** For games without their own guide yet: how any game night on Board Game Hub goes. */
export const GENERIC_GUIDE: GameGuide = {
    stepsTitle: 'How a game night works',
    steps: [
        { title: 'Host', body: 'Open the game on a TV, laptop or tablet. That screen becomes the table and shows a room code.' },
        { title: 'Join', body: 'Everyone scans the QR code or types the code on their phone. No app and no account needed.' },
        { title: 'Play', body: 'Your phone is your hand. The table shows the board, the scores and whose turn it is.' }
    ]
};
