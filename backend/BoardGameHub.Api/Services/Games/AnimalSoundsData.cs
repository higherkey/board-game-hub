using BoardGameHub.Api.Models;

namespace BoardGameHub.Api.Services.Games;

/// <summary>The animals and twists Animal Sounds draws from.</summary>
public static class AnimalSoundsData
{
    /// <param name="Easy">Known to most little kids; used for Little grids and Little noisemakers.</param>
    /// <param name="Group">Look-alikes share a group, so Big grids put them side by side.</param>
    public sealed record Animal(string Id, string Name, string Emoji, bool Easy, string Group)
    {
        public AnimalCard ToCard() => new() { Id = Id, Name = Name, Emoji = Emoji };
    }

    public static readonly IReadOnlyList<Animal> Animals = new List<Animal>
    {
        new("cow", "Cow", "🐮", true, "hooves"),
        new("horse", "Horse", "🐴", true, "hooves"),
        new("zebra", "Zebra", "🦓", false, "hooves"),
        new("ox", "Ox", "🐂", false, "hooves"),
        new("sheep", "Sheep", "🐑", true, "woolly"),
        new("goat", "Goat", "🐐", false, "woolly"),
        new("pig", "Pig", "🐷", true, "pigs"),
        new("boar", "Wild boar", "🐗", false, "pigs"),
        new("dog", "Dog", "🐶", true, "canines"),
        new("wolf", "Wolf", "🐺", false, "canines"),
        new("fox", "Fox", "🦊", false, "canines"),
        new("cat", "Cat", "🐱", true, "cats"),
        new("lion", "Lion", "🦁", true, "cats"),
        new("tiger", "Tiger", "🐯", false, "cats"),
        new("leopard", "Leopard", "🐆", false, "cats"),
        new("chicken", "Chicken", "🐔", true, "barnyard-birds"),
        new("rooster", "Rooster", "🐓", false, "barnyard-birds"),
        new("turkey", "Turkey", "🦃", false, "barnyard-birds"),
        new("chick", "Chick", "🐤", false, "barnyard-birds"),
        new("owl", "Owl", "🦉", true, "birds"),
        new("dove", "Dove", "🕊️", false, "birds"),
        new("eagle", "Eagle", "🦅", false, "birds"),
        new("parrot", "Parrot", "🦜", false, "birds"),
        new("duck", "Duck", "🦆", true, "pond"),
        new("frog", "Frog", "🐸", true, "pond"),
        new("penguin", "Penguin", "🐧", false, "pond"),
        new("bee", "Bee", "🐝", true, "buzzers"),
        new("mosquito", "Mosquito", "🦟", false, "buzzers"),
        new("cricket", "Cricket", "🦗", false, "buzzers"),
        new("whale", "Whale", "🐳", false, "sea"),
        new("dolphin", "Dolphin", "🐬", false, "sea"),
        new("seal", "Seal", "🦭", false, "sea"),
        new("monkey", "Monkey", "🐵", true, "apes"),
        new("gorilla", "Gorilla", "🦍", false, "apes"),
        new("elephant", "Elephant", "🐘", true, "big-beasts"),
        new("bear", "Bear", "🐻", false, "big-beasts"),
        new("camel", "Camel", "🐫", false, "big-beasts"),
        new("mouse", "Mouse", "🐭", true, "small"),
        new("snake", "Snake", "🐍", true, "small"),
    };

    public static readonly IReadOnlyList<AnimalTwist> Twists = new List<AnimalTwist>
    {
        new() { Id = "whisper", Text = "Whisper it", Emoji = "🤫" },
        new() { Id = "slow", Text = "Do it in super slow motion", Emoji = "🐌" },
        new() { Id = "baby", Text = "Do it as a tiny baby animal", Emoji = "🍼" },
        new() { Id = "giant", Text = "Do it as a giant", Emoji = "🦖" },
        new() { Id = "silent", Text = "No sounds! Act it out", Emoji = "🙊" },
        new() { Id = "sleepy", Text = "Do it very, very sleepy", Emoji = "😴" },
        new() { Id = "robot", Text = "Do it like a robot", Emoji = "🤖" },
        new() { Id = "hop", Text = "Do it while hopping", Emoji = "🦘" },
    };

    public static Animal? Find(string? id) => Animals.FirstOrDefault(a => a.Id == id);
}
