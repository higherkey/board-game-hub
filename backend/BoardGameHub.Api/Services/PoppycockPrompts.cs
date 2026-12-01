namespace BoardGameHub.Api.Services;

/// <summary>
/// The Poppycock deck. Every real answer should be true and fine to read out at a family table,
/// so keep new cards to facts you can check and leave out anything grim.
/// </summary>
public static class PoppycockPrompts
{
    public const string WordsQuestion = "What does it mean?";
    public const string MoviesQuestion = "What is the film about?";
    public const string LawsQuestion = "What is the odd rule here?";
    public const string InitialsQuestion = "What do the letters stand for?";
    public const string PeopleQuestion = "Who were they?";

    public static readonly IReadOnlyList<PoppycockPrompt> All = Build();

    private static List<PoppycockPrompt> Build()
    {
        var deck = new List<PoppycockPrompt>();
        void Add(PoppycockCategory kind, string question, params (string Word, string Answer)[] cards) =>
            deck.AddRange(cards.Select(c => new PoppycockPrompt(c.Word, c.Answer, question) { Kind = kind }));

        Add(PoppycockCategory.Words, WordsQuestion,
            ("Wamble", "To walk unsteadily; to wobble or stagger."),
            ("Groke", "To stare at someone who is eating, hoping they will share."),
            ("Biblioklept", "A person who steals books."),
            ("Acnestis", "The part of your back you can't reach to scratch."),
            ("Gongoozler", "Someone who idly watches the boats on a canal."),
            ("Jentacular", "Having to do with breakfast."),
            ("Meldrop", "A drop of mucus hanging from the end of the nose."),
            ("Snollygoster", "A clever person who has no principles."),
            ("Borborygmus", "The rumbling noise your stomach makes."),
            ("Petrichor", "The earthy smell when rain falls on dry ground."),
            ("Widdershins", "Anticlockwise; the opposite way to the sun's path."),
            ("Collywobbles", "A queasy, nervous feeling in your stomach."),
            ("Cattywampus", "Crooked or askew; not lined up properly."),
            ("Flibbertigibbet", "A silly, flighty person who chatters a lot."),
            ("Ultracrepidarian", "Someone who gives opinions on things they know nothing about."),
            ("Bumfuzzle", "To confuse or fluster someone."),
            ("Absquatulate", "To leave suddenly; to run off."),
            ("Taradiddle", "A small, silly lie."),
            ("Pandiculation", "Stretching and yawning at the same time."));

        Add(PoppycockCategory.Movies, MoviesQuestion,
            ("Santa Claus Conquers the Martians", "Martians kidnap Santa Claus because their children have no fun."),
            ("Plan 9 from Outer Space", "Aliens raise the dead to stop humans building a doomsday weapon."),
            ("Birdemic: Shock and Terror", "Killer eagles and vultures attack a small town in California."),
            ("The Roller Blade Seven", "A sword fighter on roller skates searches a wasteland for his kidnapped sister."),
            ("Night of the Lepus", "Giant mutant rabbits terrorise a ranching town in Arizona."),
            ("Attack of the Killer Tomatoes!", "Tomatoes rise up and start attacking people."),
            ("Troll 2", "A family on a house swap is hunted by goblins who want to turn them into plants and eat them."),
            ("Sharknado", "A storm scoops sharks out of the sea and flings them onto Los Angeles."),
            ("Mac and Me", "A young alien lost on Earth makes friends with a boy who uses a wheelchair."),
            ("Howard the Duck", "A talking duck from another planet is zapped to Cleveland, Ohio."));

        Add(PoppycockCategory.Laws, LawsQuestion,
            ("Switzerland", "You can't keep just one guinea pig, because social pets must have company."),
            ("Singapore", "Shops can't sell chewing gum, apart from gum for dental or medical use."),
            ("Venice, Italy", "You can be fined for feeding the pigeons in St Mark's Square."),
            ("Rome, Italy", "You can be fined for sitting on the Spanish Steps."),
            ("Iceland", "A new first name has to be approved by an official naming committee."),
            ("Barbados", "Anyone who isn't in the armed forces may not wear camouflage clothes."),
            ("Japan", "Adults aged 40 to 74 have their waists measured at yearly health checks."),
            ("Canada", "Radio stations must play a minimum share of Canadian music."),
            ("France", "Big supermarkets can't throw away food that is still good to eat; they must give it away."),
            ("Germany", "Running out of fuel on the Autobahn can get you fined."),
            ("England and Wales", "It's an offence to handle salmon in suspicious circumstances."));

        Add(PoppycockCategory.Initials, InitialsQuestion,
            ("NASA", "National Aeronautics and Space Administration"),
            ("SCUBA", "Self-Contained Underwater Breathing Apparatus"),
            ("LASER", "Light Amplification by Stimulated Emission of Radiation"),
            ("GIF", "Graphics Interchange Format"),
            ("CAPTCHA", "Completely Automated Public Turing test to tell Computers and Humans Apart"),
            ("RADAR", "Radio Detection And Ranging"),
            ("SONAR", "Sound Navigation And Ranging"),
            ("TASER", "Thomas A. Swift's Electric Rifle"),
            ("ZIP code", "Zone Improvement Plan"),
            ("IKEA", "Ingvar Kamprad, Elmtaryd, Agunnaryd: the founder, his family farm and his village"),
            ("QR code", "Quick Response"),
            ("AWOL", "Absent Without Official Leave"),
            ("SPF", "Sun Protection Factor"));

        Add(PoppycockCategory.People, PeopleQuestion,
            ("Tarrare", "An 18th-century French showman who could eat astonishing amounts of food."),
            ("Joshua Abraham Norton", "A San Francisco man who declared himself Emperor of the United States in 1859."),
            ("Victor Lustig", "A con artist who 'sold' the Eiffel Tower to a scrap metal dealer."),
            ("Roy Sullivan", "A US park ranger who was struck by lightning seven times and survived every one."),
            ("Violet Jessop", "A ship stewardess who survived the sinking of both the Titanic and its sister ship Britannic."),
            ("Timothy Dexter", "A merchant who wrote a book with no punctuation, then added a page of punctuation for readers to sprinkle in."),
            ("Charles Osborne", "An American farmer who had the hiccups for 68 years."),
            ("Wojtek", "A brown bear who travelled with Polish soldiers in World War II and carried ammunition."),
            ("Hachikō", "A dog in Tokyo who waited at the station for his owner every day for years after the owner died."),
            ("Annie Edson Taylor", "The first person to go over Niagara Falls in a barrel, at the age of 63."),
            ("Mary Anning", "An English fossil hunter whose finds on the beaches of Lyme Regis changed what scientists knew about prehistoric life."));

        return deck;
    }
}
