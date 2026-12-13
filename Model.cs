namespace LootLedger
{
    using GameHelper.RemoteEnums;

    internal enum Outcome
    {
        OnGround,

        OutOfRange,

        Pending,

        PickedUp,

        LeftBehind,

        Taken,
    }

    internal enum Category
    {
        Currency,
        Unique,
        Gem,
        Map,
        RareGear,
        OtherGear,
        Other,
    }

    internal sealed class TrackedItem
    {
        public uint EntityId { get; init; }

        public string Path { get; init; } = string.Empty;

        public string Name { get; init; } = string.Empty;

        public Category Category { get; init; }

        public int StackCount { get; init; } = 1;

        public Outcome State { get; set; }

        public float X { get; set; }

        public float Y { get; set; }

        public DateTime SeenAt { get; init; }

        public DateTime GoneAt { get; set; }

        public bool InSession { get; set; } = true;

        public bool InTotals { get; set; } = true;
    }

    public sealed class Counts
    {
        public int Dropped { get; set; }

        public int PickedUp { get; set; }

        public int LeftBehind { get; set; }

        public int Taken { get; set; }

        [Newtonsoft.Json.JsonIgnore]
        public int OnGround { get; set; }

        public Dictionary<string, Counts> ByCategory { get; set; } = new();

        public Dictionary<string, Counts> ByItem { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public void Add(Counts other, int sign = 1)
        {
            this.AddTop(other, sign);
            Merge(this.ByCategory, other.ByCategory, sign);
            Merge(this.ByItem, other.ByItem, sign);
        }

        public Counts Clone()
        {
            var c = new Counts();
            c.Add(this);
            return c;
        }

        public Counts For(string itemName) =>
            this.ByItem.TryGetValue(itemName, out var c) ? c : new Counts();

        internal void Count(TrackedItem item, Outcome outcome)
        {
            this.CountTop(outcome);
            Sub(this.ByCategory, Categories.Label(item.Category)).CountTop(outcome);
            Sub(this.ByItem, Currencies.WatchKey(item.Name)).CountTop(outcome);
        }

        private static Counts Sub(Dictionary<string, Counts> dict, string key)
        {
            if (!dict.TryGetValue(key, out var c))
            {
                c = new Counts();
                dict[key] = c;
            }

            return c;
        }

        private static void Merge(Dictionary<string, Counts> into, Dictionary<string, Counts> from, int sign)
        {
            foreach (var kv in from)
            {
                Sub(into, kv.Key).AddTop(kv.Value, sign);
            }
        }

        private void CountTop(Outcome outcome)
        {
            this.Dropped++;
            switch (outcome)
            {
                case Outcome.PickedUp: this.PickedUp++; break;
                case Outcome.LeftBehind: this.LeftBehind++; break;
                case Outcome.Taken: this.Taken++; break;
                default: this.OnGround++; break;
            }
        }

        private void AddTop(Counts other, int sign)
        {
            this.Dropped += sign * other.Dropped;
            this.PickedUp += sign * other.PickedUp;
            this.LeftBehind += sign * other.LeftBehind;
            this.Taken += sign * other.Taken;
            this.OnGround += sign * other.OnGround;
        }
    }

    internal static class Categories
    {
        private const string Prefix = "Metadata/Items/";

        private static readonly HashSet<string> GearFolders = new(StringComparer.OrdinalIgnoreCase)
        {
            "Armours", "Weapons", "Rings", "Amulets", "Belts", "Flasks", "Jewels", "Quivers",
        };

        public static readonly Category[] All = Enum.GetValues<Category>();

        public static Category Of(string path, Rarity rarity)
        {
            var folder = Folder(path);
            if (rarity == Rarity.Unique)
            {
                return Category.Unique;
            }

            if (folder.Equals("Currency", StringComparison.OrdinalIgnoreCase))
            {
                return Category.Currency;
            }

            if (folder.Equals("Gems", StringComparison.OrdinalIgnoreCase))
            {
                return Category.Gem;
            }

            if (folder.Equals("Waystones", StringComparison.OrdinalIgnoreCase) ||
                folder.Equals("Maps", StringComparison.OrdinalIgnoreCase))
            {
                return Category.Map;
            }

            if (GearFolders.Contains(folder))
            {
                return rarity == Rarity.Rare ? Category.RareGear : Category.OtherGear;
            }

            return Category.Other;
        }

        // gold skips the inventory, can't confirm pickups
        public static bool IsGold(string path, string name) =>
            name.Equals("Gold", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("/Gold", StringComparison.OrdinalIgnoreCase);

        public static string Label(Category c) => c switch
        {
            Category.Currency => "Currency",
            Category.Unique => "Uniques",
            Category.Gem => "Gems",
            Category.Map => "Maps",
            Category.RareGear => "Rare gear",
            Category.OtherGear => "Other gear",
            _ => "Other items",
        };

        private static string Folder(string path)
        {
            if (!path.StartsWith(Prefix, StringComparison.Ordinal))
            {
                return string.Empty;
            }

            var rest = path.AsSpan(Prefix.Length);
            var slash = rest.IndexOf('/');
            return (slash > 0 ? rest[..slash] : rest).ToString();
        }
    }

    internal static class Currencies
    {
        // base names as the game shows them
        public static readonly string[] Known =
        {
            "Divine Orb", "Exalted Orb", "Greater Exalted Orb", "Perfect Exalted Orb",
            "Chaos Orb", "Greater Chaos Orb", "Perfect Chaos Orb",
            "Orb of Alchemy", "Regal Orb", "Greater Regal Orb", "Perfect Regal Orb",
            "Orb of Augmentation", "Greater Orb of Augmentation", "Perfect Orb of Augmentation",
            "Orb of Transmutation", "Greater Orb of Transmutation", "Perfect Orb of Transmutation",
            "Orb of Annulment", "Orb of Chance", "Vaal Orb", "Mirror of Kalandra", "Fracturing Orb",
            "Artificer's Orb", "Lesser Jeweller's Orb", "Greater Jeweller's Orb", "Perfect Jeweller's Orb",
            "Gemcutter's Prism", "Glassblower's Bauble", "Armourer's Scrap", "Blacksmith's Whetstone",
            "Arcanist's Etcher", "Scroll of Wisdom", "Hinekora's Lock",
            "Transmutation Shard", "Regal Shard", "Chance Shard", "Artificer's Shard",
        };

        public static readonly string[] UncutGems = { "Uncut Skill Gem", "Uncut Support Gem", "Uncut Spirit Gem" };

        // whole families counted as one row, all tiers included
        public static readonly (string Label, Func<string, bool> Match)[] Groups =
        {
            ("Runes", n => n.EndsWith(" Rune", StringComparison.Ordinal) || n.Contains(" Rune of ", StringComparison.Ordinal)),
            ("Soul cores", n => n.Contains("Soul Core", StringComparison.Ordinal)),
            ("Idols", n => n.StartsWith("Idol of ", StringComparison.Ordinal)),
            ("Essences", n => n.Contains("Essence of ", StringComparison.Ordinal)),
            ("Omens", n => n.StartsWith("Omen of ", StringComparison.Ordinal)),
            ("Catalysts", n => n.EndsWith(" Catalyst", StringComparison.Ordinal)),
            ("Liquid emotions", n => n.Contains("Liquid ", StringComparison.Ordinal)),
            ("Splinters", n => n.Contains("Splinter", StringComparison.Ordinal)),
            ("Waystones", n => n.StartsWith("Waystone", StringComparison.Ordinal)),
            ("Tablets", n => n.EndsWith(" Tablet", StringComparison.Ordinal)),
        };

        public static IEnumerable<string> GroupLabels => Groups.Select(g => g.Label);

        public static IEnumerable<string> All => Known.Concat(UncutGems).Concat(GroupLabels);

        public static string WatchKey(string name)
        {
            foreach (var (label, match) in Groups)
            {
                if (match(name))
                {
                    return label;
                }
            }

            return Group(name);
        }

        // "Uncut Skill Gem (Level 18)" -> "Uncut Skill Gem", so all levels count as one
        public static string Group(string name)
        {
            var i = name.IndexOf(" (Level ", StringComparison.Ordinal);
            return i > 0 ? name[..i] : name;
        }
    }

    internal static class ShortNames
    {
        private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Divine Orb"] = "Div",
            ["Exalted Orb"] = "Ex",
            ["Greater Exalted Orb"] = "G. Ex",
            ["Perfect Exalted Orb"] = "P. Ex",
            ["Chaos Orb"] = "Chaos",
            ["Greater Chaos Orb"] = "G. Chaos",
            ["Perfect Chaos Orb"] = "P. Chaos",
            ["Orb of Alchemy"] = "Alch",
            ["Regal Orb"] = "Regal",
            ["Greater Regal Orb"] = "G. Regal",
            ["Perfect Regal Orb"] = "P. Regal",
            ["Orb of Augmentation"] = "Aug",
            ["Greater Orb of Augmentation"] = "G. Aug",
            ["Perfect Orb of Augmentation"] = "P. Aug",
            ["Orb of Transmutation"] = "Transmute",
            ["Greater Orb of Transmutation"] = "G. Transmute",
            ["Perfect Orb of Transmutation"] = "P. Transmute",
            ["Hinekora's Lock"] = "Hinekora",
            ["Transmutation Shard"] = "Transmute shard",
            ["Artificer's Shard"] = "Artificer shard",
            ["Uncut Skill Gem"] = "Uncut skill",
            ["Uncut Support Gem"] = "Uncut support",
            ["Uncut Spirit Gem"] = "Uncut spirit",
            ["Orb of Annulment"] = "Annul",
            ["Orb of Chance"] = "Chance",
            ["Vaal Orb"] = "Vaal",
            ["Mirror of Kalandra"] = "Mirror",
            ["Fracturing Orb"] = "Fracture",
            ["Gemcutter's Prism"] = "GCP",
            ["Glassblower's Bauble"] = "Bauble",
            ["Artificer's Orb"] = "Artificer",
            ["Armourer's Scrap"] = "Scrap",
            ["Blacksmith's Whetstone"] = "Whetstone",
            ["Arcanist's Etcher"] = "Etcher",
            ["Scroll of Wisdom"] = "Wisdom",
            ["Lesser Jeweller's Orb"] = "L. Jeweller",
            ["Greater Jeweller's Orb"] = "G. Jeweller",
            ["Perfect Jeweller's Orb"] = "P. Jeweller",
        };

        public static string Of(string name)
        {
            var group = Currencies.Group(name);
            var level = name.Length > group.Length ? " " + name[(group.Length + 8)..].TrimEnd(')') : string.Empty;
            return (Map.TryGetValue(group, out var s) ? s : group) + level;
        }
    }
}
