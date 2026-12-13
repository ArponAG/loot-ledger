namespace LootLedger
{
    using Newtonsoft.Json;

    internal sealed class TotalsStore
    {
        public const string MapsBucket = "Maps";
        public const string OtherBucket = "Other";

        public static readonly IComparer<string> BucketOrder = Comparer<string>.Create((a, b) => Rank(a).CompareTo(Rank(b)) is var r && r != 0 ? r : string.CompareOrdinal(a, b));

        private string filePath = string.Empty;

        public int Version { get; set; } = 1;

        public DateTime Since { get; set; } = DateTime.Now;

        public Dictionary<string, Counts> Buckets { get; set; } = new();

        [JsonIgnore]
        public string LastError { get; private set; } = string.Empty;

        public static TotalsStore Load(string path)
        {
            TotalsStore? store = null;
            var error = string.Empty;
            try
            {
                if (File.Exists(path))
                {
                    store = JsonConvert.DeserializeObject<TotalsStore>(File.ReadAllText(path));
                }
            }
            catch (Exception ex)
            {
                // keep the bad file around
                error = "Couldn't read totals.json, started new totals: " + ex.GetBaseException().Message;
                try
                {
                    File.Copy(path, path + ".broken", overwrite: true);
                }
                catch
                {
                }
            }

            store ??= new TotalsStore();
            store.filePath = path;
            store.LastError = error;
            return store;
        }

        public void Add(string bucket, Counts delta)
        {
            if (!this.Buckets.TryGetValue(bucket, out var counts))
            {
                counts = new Counts();
                this.Buckets[bucket] = counts;
            }

            counts.Add(delta);
            counts.OnGround = 0;
            foreach (var sub in counts.ByCategory.Values.Concat(counts.ByItem.Values))
            {
                sub.OnGround = 0;
            }
        }

        public void Clear()
        {
            this.Buckets.Clear();
            this.Since = DateTime.Now;
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(this.filePath))
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(this.filePath)!);
                var temp = this.filePath + ".tmp";
                File.WriteAllText(temp, JsonConvert.SerializeObject(this, Formatting.Indented));
                File.Move(temp, this.filePath, overwrite: true);
                this.LastError = string.Empty;
            }
            catch (Exception ex)
            {
                this.LastError = "Couldn't save totals: " + ex.GetBaseException().Message;
            }
        }

        private static int Rank(string bucket)
        {
            if (bucket.StartsWith("Act ", StringComparison.Ordinal) && int.TryParse(bucket.AsSpan(4), out var act))
            {
                return act;
            }

            return bucket == MapsBucket ? 1000 : 2000;
        }
    }
}
