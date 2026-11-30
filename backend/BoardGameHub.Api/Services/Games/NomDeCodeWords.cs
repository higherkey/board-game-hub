namespace BoardGameHub.Api.Services.Games;

/// <summary>
/// The words Nom de Code deals onto its grid. Our own list: everyday, family-friendly single words,
/// many with two meanings (Bat, Bank, Spring), because double meanings are what make a clue clever.
/// </summary>
public static class NomDeCodeWords
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        // Animals
        "Bat", "Bear", "Beaver", "Bee", "Camel", "Cat", "Cobra", "Crab", "Crane", "Crow",
        "Deer", "Dog", "Dolphin", "Dragon", "Duck", "Eagle", "Elephant", "Falcon", "Fish", "Fox",
        "Frog", "Goat", "Goose", "Gorilla", "Horse", "Jaguar", "Kangaroo", "Koala", "Lion", "Llama",
        "Mole", "Monkey", "Moose", "Mouse", "Octopus", "Owl", "Panda", "Parrot", "Penguin", "Pig",
        "Rabbit", "Seal", "Shark", "Sheep", "Snake", "Spider", "Squid", "Swan", "Tiger", "Turkey",
        "Turtle", "Whale", "Wolf", "Worm", "Zebra",
        // Food and drink
        "Apple", "Bacon", "Banana", "Bean", "Berry", "Bread", "Butter", "Cake", "Candy", "Carrot",
        "Cheese", "Cherry", "Chip", "Chocolate", "Cookie", "Corn", "Cream", "Egg", "Grape", "Honey",
        "Jam", "Lemon", "Lime", "Mango", "Melon", "Milk", "Mint", "Nut", "Olive", "Onion",
        "Orange", "Pancake", "Pasta", "Peach", "Pepper", "Pickle", "Pie", "Pizza", "Plum", "Popcorn",
        "Potato", "Pretzel", "Pumpkin", "Salad", "Salt", "Sandwich", "Soup", "Sugar", "Taco", "Tea",
        "Toast", "Tomato", "Waffle",
        // Around the house
        "Bath", "Bed", "Bell", "Blanket", "Book", "Bottle", "Bowl", "Box", "Broom", "Brush",
        "Bucket", "Candle", "Carpet", "Chair", "Clock", "Comb", "Couch", "Cup", "Curtain", "Desk",
        "Door", "Drawer", "Fan", "Fork", "Glass", "Hammer", "Key", "Ladder", "Lamp", "Lock",
        "Mirror", "Mug", "Nail", "Needle", "Oven", "Pan", "Pen", "Pencil", "Pillow", "Plate",
        "Pot", "Rope", "Rug", "Scissors", "Screw", "Shelf", "Soap", "Sock", "Sofa", "Spoon",
        "Stamp", "Table", "Tape", "Towel", "Window",
        // Clothes and things you wear
        "Belt", "Boot", "Button", "Cap", "Coat", "Crown", "Dress", "Glove", "Hat", "Helmet",
        "Jacket", "Mask", "Ring", "Scarf", "Shirt", "Shoe", "Skirt", "Slipper", "Sweater", "Tie",
        "Uniform", "Watch", "Zipper",
        // Places
        "Airport", "Bakery", "Bank", "Barn", "Beach", "Bridge", "Castle", "Cave", "Church", "Circus",
        "Desert", "Farm", "Forest", "Garden", "Harbor", "Hospital", "Hotel", "Island", "Jungle", "Kitchen",
        "Library", "Market", "Moon", "Mountain", "Museum", "Ocean", "Office", "Palace", "Park", "Pyramid",
        "River", "School", "Space", "Stadium", "Station", "Theater", "Tower", "Volcano", "Zoo",
        // Nature and weather
        "Cloud", "Comet", "Fire", "Flower", "Fog", "Grass", "Hail", "Ice", "Lake", "Leaf",
        "Lightning", "Mud", "Planet", "Rain", "Rainbow", "Rock", "Root", "Sand", "Shadow", "Snow",
        "Spring", "Star", "Storm", "Stone", "Sun", "Thunder", "Tree", "Wave", "Wind", "Winter",
        // Getting around
        "Anchor", "Bike", "Boat", "Bus", "Car", "Engine", "Jet", "Kite", "Parachute", "Plane",
        "Rocket", "Sail", "Ship", "Skate", "Sled", "Submarine", "Tire", "Tractor", "Train", "Truck",
        "Wheel",
        // People and jobs
        "Actor", "Angel", "Artist", "Baby", "Baker", "Captain", "Chef", "Clown", "Coach", "Cowboy",
        "Dentist", "Detective", "Doctor", "Farmer", "Ghost", "Giant", "Judge", "King", "Knight", "Nurse",
        "Pilot", "Pirate", "Police", "Prince", "Princess", "Queen", "Robot", "Sailor", "Scientist", "Spy",
        "Teacher", "Witch", "Wizard",
        // Games, sport and music
        "Ball", "Band", "Bat", "Card", "Chess", "Dart", "Dice", "Drum", "Flute", "Game",
        "Goal", "Golf", "Guitar", "Horn", "Jump", "Kick", "Match", "Net", "Piano", "Puzzle",
        "Race", "Score", "Song", "Swing", "Team", "Tennis", "Trumpet", "Violin", "Whistle", "Yoyo",
        // Body
        "Arm", "Back", "Bone", "Brain", "Ear", "Eye", "Face", "Finger", "Foot", "Hair",
        "Hand", "Head", "Heart", "Knee", "Leg", "Lip", "Mouth", "Neck", "Nose", "Tooth",
        // Shapes, colours and stuff
        "Arrow", "Badge", "Battery", "Board", "Bomb", "Bubble", "Cell", "Chain", "Circle", "Code",
        "Coin", "Copper", "Cross", "Diamond", "Flag", "Gold", "Gum", "Iron", "Jewel", "Laser",
        "Letter", "Light", "Line", "Magnet", "Map", "Medal", "Model", "Note", "Paint", "Paper",
        "Pin", "Pipe", "Plastic", "Point", "Pole", "Present", "Ruler", "Shell", "Signal", "Silver",
        "Square", "Steam", "Stick", "String", "Switch", "Ticket", "Trap", "Triangle", "Wall", "Wire",
        // Ideas and actions
        "Alarm", "Birthday", "Break", "Change", "Charge", "Check", "Club", "Cold", "Cover", "Dance",
        "Dream", "Draft", "Fair", "Fall", "Fly", "Ghost", "Hole", "Joke", "Kid", "Magic",
        "Mine", "Night", "Opera", "Party", "Pitch", "Plot", "Press", "Pupil", "Record", "Rest",
        "Round", "Row", "Saturn", "Scale", "Spell", "Spot", "Stage", "Story", "Strike", "Time",
        "Track", "Trip", "Trunk", "Turn", "Wish"
    }.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
}
