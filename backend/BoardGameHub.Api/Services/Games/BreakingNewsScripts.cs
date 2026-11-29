namespace BoardGameHub.Api.Services.Games;

/// <summary>One blank in a script: what writers are asked for, and the newsroom's spare word if nobody fills it.</summary>
public sealed record NewsBlank(string Prompt, string Fallback);

/// <summary>An original news script. {n} in a line is blank n (a blank may be used twice); {anchor} is the anchor's name.</summary>
public sealed record NewsScript(string Title, string Icon, string[] Lines, NewsBlank[] Blanks);

/// <summary>The scripts writers sabotage. All original, written to be family-friendly.</summary>
public static class BreakingNewsScripts
{
    public static readonly IReadOnlyList<NewsScript> All = new[]
    {
        new NewsScript("Tonight's Weather", "🌦️",
            new[]
            {
                "Good evening, I'm {anchor}, and tonight's forecast is looking {0}.",
                "A huge cloud of {1} is drifting in from {2}, so grab your {3} before you leave the house.",
                "Tomorrow we expect a high of {4} degrees, with a strong chance of {5} by lunchtime.",
                "Back to you in the studio. Stay {0}, everybody!"
            },
            new[]
            {
                new NewsBlank("A describing word", "soggy"),
                new NewsBlank("Something from the kitchen (more than one)", "meatballs"),
                new NewsBlank("A place", "the bowling alley"),
                new NewsBlank("Something you can wear", "rubber boots"),
                new NewsBlank("A big number", "4,000"),
                new NewsBlank("An animal (more than one)", "flying hamsters")
            }),
        new NewsScript("The Sports Desk", "🏟️",
            new[]
            {
                "This is {anchor} with sports, where tonight's big game ended in total {0}.",
                "The {1} beat the {2} by a score of {3} to nothing.",
                "The star player celebrated by {4} all the way to the parking lot.",
                "The coach says the secret is eating {5} before every game."
            },
            new[]
            {
                new NewsBlank("Something messy", "spaghetti"),
                new NewsBlank("An animal (more than one)", "Penguins"),
                new NewsBlank("Something in your fridge (more than one)", "Pickles"),
                new NewsBlank("A number", "47"),
                new NewsBlank("A verb ending in -ing", "moonwalking"),
                new NewsBlank("A food", "cold soup")
            }),
        new NewsScript("Live From the Zoo", "🦁",
            new[]
            {
                "{anchor} here, reporting live from the zoo, where a {0} has escaped from its enclosure.",
                "Witnesses say it was last seen {1} near the {2}.",
                "Zookeepers are trying to lure it back with a giant bowl of {3}.",
                "If you spot it, do NOT {4}. Just slowly back away and shout \"{5}!\""
            },
            new[]
            {
                new NewsBlank("An animal", "llama"),
                new NewsBlank("A verb ending in -ing", "tap dancing"),
                new NewsBlank("A place in town", "ice cream shop"),
                new NewsBlank("A food", "mashed potatoes"),
                new NewsBlank("Something you do every morning", "brush your teeth"),
                new NewsBlank("A silly word or sound", "Bazinga")
            }),
        new NewsScript("Mystery at City Hall", "🏛️",
            new[]
            {
                "Breaking news! I'm {anchor}, and the mayor has just been replaced by a {0}.",
                "The new mayor's first law: everyone must carry a {1} at all times.",
                "Citizens reacted by {2} in the streets and shouting \"{3}!\"",
                "City Hall will now be painted {4} and renamed {5} Palace."
            },
            new[]
            {
                new NewsBlank("An animal or an object", "talking toaster"),
                new NewsBlank("Something small", "rubber duck"),
                new NewsBlank("A verb ending in -ing", "skipping"),
                new NewsBlank("A catchphrase", "Not today"),
                new NewsBlank("A color", "neon green"),
                new NewsBlank("A silly name", "Sir Wigglesworth")
            }),
        new NewsScript("Cooking Corner", "🍳",
            new[]
            {
                "Welcome to Cooking Corner with {anchor}. Tonight we're making {0} pie.",
                "First, take three cups of {1} and stir them with a {2}.",
                "Bake it for {3} minutes, or until it starts {4}.",
                "Serve it to your {5}, and watch their face!"
            },
            new[]
            {
                new NewsBlank("Something you'd never eat", "sock"),
                new NewsBlank("Something squishy", "jelly"),
                new NewsBlank("A tool", "garden hose"),
                new NewsBlank("A number", "900"),
                new NewsBlank("A verb ending in -ing", "singing"),
                new NewsBlank("A family member or a friend", "best friend")
            }),
        new NewsScript("News From Space", "🚀",
            new[]
            {
                "{anchor} here with news from space, where astronauts found a {0} floating near the moon.",
                "Scientists believe it was left behind by aliens who love {1}.",
                "The aliens have sent one message to Earth: \"{2}.\"",
                "Mission control answered by launching a rocket full of {3} and {4}."
            },
            new[]
            {
                new NewsBlank("An object", "giant spoon"),
                new NewsBlank("A hobby", "karaoke"),
                new NewsBlank("A short sentence", "We want more snacks"),
                new NewsBlank("Something you can count (more than one)", "kittens"),
                new NewsBlank("A food", "nachos")
            }),
        new NewsScript("The Traffic Report", "🚗",
            new[]
            {
                "Good morning, it's {anchor} with your traffic. The highway is backed up because of a {0}.",
                "Drivers are passing the time by {1} and eating {2}.",
                "A police officer on a {3} is directing traffic with a {4}.",
                "Expect delays of about {5} hours. Maybe just stay in bed."
            },
            new[]
            {
                new NewsBlank("Something huge", "runaway parade float"),
                new NewsBlank("A verb ending in -ing", "juggling"),
                new NewsBlank("A snack", "popcorn"),
                new NewsBlank("Something you can ride", "unicycle"),
                new NewsBlank("Something long", "baguette"),
                new NewsBlank("A number", "12")
            }),
        new NewsScript("Celebrity Buzz", "🌟",
            new[]
            {
                "This is {anchor} with celebrity news. Superstar {0} was spotted at the {1} today.",
                "Fans went wild when the star started {2} on top of a table.",
                "The new movie, The {3} Who Loved {4}, opens this Friday.",
                "Critics are calling it \"{5}.\""
            },
            new[]
            {
                new NewsBlank("A famous person or character", "Santa Claus"),
                new NewsBlank("A store or a place", "car wash"),
                new NewsBlank("A verb ending in -ing", "breakdancing"),
                new NewsBlank("An animal", "Walrus"),
                new NewsBlank("Something you can count (more than one)", "Pancakes"),
                new NewsBlank("A describing word", "unforgettable")
            }),
        new NewsScript("School News", "🏫",
            new[]
            {
                "{anchor} here with news from the local school, where lunch today was {0} on a stick.",
                "The principal announced that recess will now include {1} lessons.",
                "Students voted to replace the school mascot with a {2} named {3}.",
                "Homework this week: write {4} pages about {5}."
            },
            new[]
            {
                new NewsBlank("A food", "broccoli"),
                new NewsBlank("A sport or a hobby", "yo-yo"),
                new NewsBlank("An animal", "hedgehog"),
                new NewsBlank("A name", "Captain Fluff"),
                new NewsBlank("A number", "300"),
                new NewsBlank("Something you love", "dinosaurs")
            }),
        new NewsScript("Pets Tonight", "🐶",
            new[]
            {
                "Good evening, I'm {anchor}. A local dog has learned to {0}.",
                "Its owner says it all started when the dog ate a {1}.",
                "Now the dog only answers to {2} and will only drink {3}.",
                "Experts warn that cats may start {4} next."
            },
            new[]
            {
                new NewsBlank("Something people do", "play the trumpet"),
                new NewsBlank("An object", "magic bean"),
                new NewsBlank("A fancy name", "Lord Snugglebottom"),
                new NewsBlank("A drink", "lemonade"),
                new NewsBlank("A verb ending in -ing", "doing taxes")
            }),
        new NewsScript("Holiday Special", "🎉",
            new[]
            {
                "{anchor} here with a holiday special. This year, the town decorated a giant {0} instead of a tree.",
                "It's covered in {1} and smells like {2}.",
                "At midnight, everyone will sing \"{3}\" and eat {4}.",
                "Remember, the best gift of all is a {5}."
            },
            new[]
            {
                new NewsBlank("Something big", "pineapple"),
                new NewsBlank("Something you can count (more than one)", "googly eyes"),
                new NewsBlank("Something you can smell", "fresh cookies"),
                new NewsBlank("A song", "Happy Birthday"),
                new NewsBlank("A food", "spicy pickles"),
                new NewsBlank("Anything at all", "hug")
            }),
        new NewsScript("The Business Report", "📈",
            new[]
            {
                "This is {anchor} with business news. Shares of {0} Incorporated went up {1} percent today.",
                "The company's new product is a {2} that can also {3}.",
                "The boss celebrated by buying a {4} made entirely of {5}."
            },
            new[]
            {
                new NewsBlank("A silly word", "Bloop"),
                new NewsBlank("A number", "800"),
                new NewsBlank("An object", "toaster"),
                new NewsBlank("Something people do", "tell jokes"),
                new NewsBlank("Something big", "castle"),
                new NewsBlank("Something you can count (more than one)", "gummy bears")
            })
    };
}
