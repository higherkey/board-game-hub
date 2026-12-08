namespace BoardGameHub.Api.Models;

/// <summary>
/// One &amp; Only: a team game of one-word clues. Each card, one player guesses a mystery word,
/// everyone else writes one clue, and clues that match each other are crossed out before the guesser sees them.
/// One platform round is the whole game: the host's Rounds setting is how many cards are in the stack.
/// Nothing here is nullable on purpose: merge patches cannot clear a value to null.
/// </summary>
public class OneAndOnlyState
{
    public const int OptionCount = 5;

    public string Phase { get; set; } = OneAndOnlyPhase.Picking;

    /// <summary>Hand players in seating order. The guesser moves one seat along with every card.</summary>
    public List<string> PlayerOrder { get; set; } = new();
    public Dictionary<string, string> Names { get; set; } = new();

    /// <summary>1-based number of the card in play.</summary>
    public int CardNumber { get; set; } = 1;
    public int TotalCards { get; set; } = 10;
    /// <summary>True when clue givers draw their clues instead of typing one word. Set from the room's setting when the game starts.</summary>
    public bool DrawClues { get; set; }
    /// <summary>Cards used so far, including one burnt by a wrong guess. The game ends when this reaches TotalCards.</summary>
    public int CardsUsed { get; set; }
    /// <summary>Goes up with every card. Clients name it with NEXT_WORD and SKIP_WORD, so a double tap never skips two cards.</summary>
    public int Turn { get; set; }

    /// <summary>The card's five words. The guesser picks one by number without seeing them.</summary>
    public List<string> Options { get; set; } = new();
    /// <summary>The number (1 to 5) the guesser picked, or 0 while they are picking.</summary>
    public int PickedNumber { get; set; }

    /// <summary>The mystery word, empty until the guesser picks. Screens must never show it to the guesser.</summary>
    public string Word { get; set; } = string.Empty;
    public string GuesserId { get; set; } = string.Empty;

    /// <summary>One clue per clue giver, in the order they came in.</summary>
    public List<OneAndOnlyClue> Clues { get; set; } = new();

    /// <summary>
    /// Hosts who approve crossing out clues this card: connected host Hands other than the guesser.
    /// When empty, clue givers cross clues out directly.
    /// </summary>
    public List<string> Approvers { get; set; } = new();

    public string Guess { get; set; } = string.Empty;
    /// <summary>"Correct", "Wrong" or "Passed" once the card is revealed, otherwise empty.</summary>
    public string Result { get; set; } = string.Empty;
    /// <summary>True when a wrong guess also cost the next card in the stack.</summary>
    public bool BurnedCard { get; set; }

    public int Correct { get; set; }
    public int Missed { get; set; }
    public int Passed { get; set; }

    /// <summary>Every finished card, oldest first, for the end-of-game recap.</summary>
    public List<OneAndOnlyCardResult> History { get; set; } = new();
}

public class OneAndOnlyClue
{
    public string PlayerId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    /// <summary>A PNG data URL when the clue is a drawing, otherwise empty.</summary>
    public string Drawing { get; set; } = string.Empty;
    /// <summary>Crossed out automatically because another clue is the same word.</summary>
    public bool Duplicate { get; set; }
    /// <summary>Who crossed it out by hand during the check, or empty.</summary>
    public string StruckBy { get; set; } = string.Empty;
    /// <summary>A clue giver who asked a host to cross it out, waiting for approval, or empty.</summary>
    public string ProposedBy { get; set; } = string.Empty;
}

public class OneAndOnlyCardResult
{
    public string Word { get; set; } = string.Empty;
    public string GuesserId { get; set; } = string.Empty;
    public string Guess { get; set; } = string.Empty;
    public string Result { get; set; } = string.Empty;
    public int CluesShown { get; set; }
}

public static class OneAndOnlyPhase
{
    /// <summary>The guesser picks a number from 1 to 5 without seeing the card's words.</summary>
    public const string Picking = "Picking";
    /// <summary>Clue givers write one clue each. The guesser waits.</summary>
    public const string Writing = "Writing";
    /// <summary>Clue givers look over the clues and cross out any that are too alike. Hidden from the guesser.</summary>
    public const string Checking = "Checking";
    /// <summary>The guesser sees the clues that are left and makes one guess or passes.</summary>
    public const string Guessing = "Guessing";
    /// <summary>The word and every clue are shown to everyone.</summary>
    public const string Reveal = "Reveal";
    public const string GameOver = "GameOver";
}

public static class OneAndOnlyResult
{
    public const string Correct = "Correct";
    public const string Wrong = "Wrong";
    public const string Passed = "Passed";
}
