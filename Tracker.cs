namespace LootLedger
{
    using GameHelper;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.RemoteObjects.States.InGameStateObjects;

    internal sealed class ZoneRun
    {
        public string Hash { get; init; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string AreaId { get; set; } = string.Empty;

        public int Act { get; set; }

        public bool IsMap => this.AreaId.StartsWith("Map", StringComparison.OrdinalIgnoreCase);

        public string Bucket => this.IsMap ? TotalsStore.MapsBucket : this.Act > 0 ? $"Act {this.Act}" : TotalsStore.OtherBucket;

        public Dictionary<uint, TrackedItem> Items { get; } = new();

        public HashSet<uint> Ignored { get; } = new();

        public Counts Committed { get; set; } = new();

        public Counts CountNow(bool isCurrent, Func<TrackedItem, bool>? include = null)
        {
            var c = new Counts();
            foreach (var item in this.Items.Values)
            {
                if (include != null && !include(item))
                {
                    continue;
                }

                var outcome = item.State;
                if (!isCurrent && outcome is Outcome.OnGround or Outcome.OutOfRange or Outcome.Pending)
                {
                    outcome = Outcome.LeftBehind;
                }

                c.Count(item, outcome);
            }

            return c;
        }
    }

    internal sealed class Tracker
    {
        // same range GH uses for "really gone". further out = just out of range
        private const float NetworkRadius = 150f;

        private const float ConfirmMissingRadius = 60f;

        private const float PickupRadius = 25f;

        private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(100);
        private static readonly TimeSpan PendingWindow = TimeSpan.FromSeconds(2.5);
        // inventory can update a bit before the ground item goes away
        private static readonly TimeSpan GainLookBack = TimeSpan.FromSeconds(1.5);

        private readonly GameReader reader = new();
        private readonly Dictionary<string, ZoneRun> runs = new();
        private readonly List<Gain> gains = new();
        private readonly HashSet<uint> seen = new();
        private readonly Func<string, string, Category, bool> shouldTrack;
        private readonly Action<string, string> seenArt;

        private string currentHash = string.Empty;
        private DateTime nextTick;
        private DateTime nextInventoryRead;
        private Dictionary<string, int>? lastInventory;
        private IntPtr lastInventoryAddress;

        public Tracker(TotalsStore totals, Func<string, string, Category, bool> shouldTrack, Action<string, string> seenArt)
        {
            this.Totals = totals;
            this.shouldTrack = shouldTrack;
            this.seenArt = seenArt;
        }

        public event Action<ZoneRun, Counts>? LeftZone;

        public TotalsStore Totals { get; }

        public ZoneRun? Current { get; private set; }

        public bool InventoryReadable { get; private set; } = true;

        public string InventoryError => this.reader.LastError;

        public int GroundItemsSeen { get; private set; }

        public Counts ZoneCounts { get; private set; } = new();

        public Counts SessionCounts { get; private set; } = new();

        public Counts AllTimeCounts { get; private set; } = new();


        public SortedDictionary<string, Counts> AllTimeByBucket { get; private set; } = new();

        public void Update()
        {
            var now = DateTime.UtcNow;
            if (now < this.nextTick)
            {
                return;
            }

            this.nextTick = now + TickInterval;
            if (Core.States.GameCurrentState != GameStateTypes.InGameState)
            {
                return;
            }

            var area = Core.States.InGameStateObject.CurrentAreaInstance;
            var hash = area.AreaHash;
            if (string.IsNullOrEmpty(hash))
            {
                return;
            }

            if (hash != this.currentHash)
            {
                this.LeaveCurrent(now);
                this.currentHash = hash;
            }

            // area details lag behind the hash a bit, so keep checking
            this.SettleZone(hash);

            if (this.Current != null)
            {
                this.PollInventory(now, force: false);
                this.ScanGround(area, now);
                this.ResolvePending(this.Current, area, now, leavingZone: false);
            }

            this.RefreshCounts();
        }

        public void Shutdown()
        {
            if (this.Current != null)
            {
                this.Commit(this.Current, this.Current.CountNow(isCurrent: false, i => i.InTotals));
            }

            this.Totals.Save();
        }

        public void ResetSession()
        {
            foreach (var run in this.runs.Values)
            {
                foreach (var item in run.Items.Values)
                {
                    item.InSession = false;
                }
            }

            this.RefreshCounts();
        }

        public void ResetAllTime()
        {
            foreach (var run in this.runs.Values)
            {
                foreach (var item in run.Items.Values)
                {
                    item.InTotals = false;
                }

                run.Committed = new Counts();
            }

            this.Totals.Clear();
            this.Totals.Save();
            this.RefreshCounts();
        }

        public SortedDictionary<string, Counts> LiveTotals()
        {
            var result = new SortedDictionary<string, Counts>(TotalsStore.BucketOrder);
            foreach (var kv in this.Totals.Buckets)
            {
                result[kv.Key] = kv.Value.Clone();
            }

            if (this.Current != null)
            {
                var delta = this.Current.CountNow(isCurrent: true, i => i.InTotals);
                delta.Add(this.Current.Committed, -1);
                if (!result.TryGetValue(this.Current.Bucket, out var bucket))
                {
                    bucket = new Counts();
                    result[this.Current.Bucket] = bucket;
                }

                bucket.Add(delta);
            }

            return result;
        }

        private static bool TryGridPos(Entity entity, out float x, out float y)
        {
            if (entity.TryGetComponent<Render>(out var render))
            {
                x = render.GridPosition.X;
                y = render.GridPosition.Y;
                return x != 0 || y != 0;
            }

            x = y = 0;
            return false;
        }

        private static float Distance(float x1, float y1, float x2, float y2)
        {
            var dx = x1 - x2;
            var dy = y1 - y2;
            return MathF.Sqrt((dx * dx) + (dy * dy));
        }

        // area id can come back empty, so also look at the loading screen name
        public static bool InTownOrHideout()
        {
            var details = Core.States.InGameStateObject.CurrentWorldInstance.AreaDetails;
            return details.IsTown || details.IsHideout ||
                   Core.States.AreaLoading.CurrentAreaName.Contains("Hideout", StringComparison.OrdinalIgnoreCase);
        }

        public static string AreaDebug()
        {
            var d = Core.States.InGameStateObject.CurrentWorldInstance.AreaDetails;
            return $"Area id \"{d.Id}\", name \"{d.Name}\", act {d.Act}, town {d.IsTown}, hideout {d.IsHideout}, " +
                   $"loading name \"{Core.States.AreaLoading.CurrentAreaName}\"";
        }

        private void SettleZone(string hash)
        {
            var details = Core.States.InGameStateObject.CurrentWorldInstance.AreaDetails;
            if (InTownOrHideout())
            {
                // run made from stale details, drop it
                if (this.Current != null && this.Current.Items.Count == 0)
                {
                    this.runs.Remove(this.Current.Hash);
                }

                if (this.Current?.Items.Count is null or 0)
                {
                    this.Current = null;
                }

                return;
            }

            if (this.Current == null)
            {
                if (!this.runs.TryGetValue(hash, out var run))
                {
                    run = new ZoneRun { Hash = hash };
                    this.runs[hash] = run;
                }
                else
                {
                    // same instance again, left-behind stuff may still be there
                    foreach (var item in run.Items.Values.Where(i => i.State == Outcome.LeftBehind))
                    {
                        item.State = Outcome.OutOfRange;
                    }
                }

                this.Current = run;
                this.lastInventory = null;
            }

            var name = string.IsNullOrEmpty(details.Name) ? Core.States.AreaLoading.CurrentAreaName : details.Name;
            if (!string.IsNullOrEmpty(name))
            {
                this.Current.Name = name;
            }

            if (!string.IsNullOrEmpty(details.Id))
            {
                this.Current.AreaId = details.Id;
                this.Current.Act = details.Act;
            }
        }

        private void LeaveCurrent(DateTime now)
        {
            var run = this.Current;
            this.Current = null;
            if (run == null)
            {
                this.lastInventory = null;
                return;
            }

            // catch pickups right before the portal
            this.PollInventory(now, force: true);
            this.ResolvePending(run, null, now, leavingZone: true);
            foreach (var item in run.Items.Values)
            {
                if (item.State is Outcome.OnGround or Outcome.OutOfRange or Outcome.Pending)
                {
                    item.State = Outcome.LeftBehind;
                }
            }

            this.Commit(run, run.CountNow(isCurrent: false, i => i.InTotals));
            this.Totals.Save();
            this.lastInventory = null;
            this.gains.Clear();
            this.LeftZone?.Invoke(run, run.CountNow(isCurrent: false));
        }

        private void Commit(ZoneRun run, Counts final)
        {
            var delta = final.Clone();
            delta.Add(run.Committed, -1);
            this.Totals.Add(run.Bucket, delta);
            run.Committed = final;
        }

        private void ScanGround(AreaInstance area, DateTime now)
        {
            var run = this.Current!;
            if (!TryGridPos(area.Player, out var px, out var py))
            {
                return;
            }

            this.seen.Clear();
            var groundItems = 0;
            foreach (var entity in area.AwakeEntities.Values)
            {
                if (!entity.IsValid)
                {
                    continue;
                }

                var id = entity.Id;
                if (run.Items.TryGetValue(id, out var known))
                {
                    groundItems++;
                    this.seen.Add(id);
                    if (TryGridPos(entity, out var ix, out var iy))
                    {
                        known.X = ix;
                        known.Y = iy;
                    }

                    if (known.State is Outcome.OutOfRange or Outcome.Pending)
                    {
                        known.State = Outcome.OnGround;
                    }

                    continue;
                }

                if (run.Ignored.Contains(id))
                {
                    continue;
                }

                if (!entity.TryGetComponent<WorldItem>(out var worldItem) || worldItem.ItemEntityAddress == IntPtr.Zero)
                {
                    if (!entity.Path.Contains("WorldItem", StringComparison.Ordinal))
                    {
                        run.Ignored.Add(id);
                    }

                    continue;
                }

                groundItems++;
                var item = GameReader.ReadItem(worldItem.ItemEntityAddress);
                if (item == null || !GameReader.TryDescribe(item, out var facts))
                {
                    continue;
                }

                var category = Categories.Of(facts.Path, facts.Rarity);
                if (Categories.IsGold(facts.Path, facts.Name) || !this.shouldTrack(facts.Path, facts.Name, category))
                {
                    run.Ignored.Add(id);
                    continue;
                }

                this.seenArt(Currencies.Group(facts.Name), facts.ArtPath);
                TryGridPos(entity, out var x, out var y);
                run.Items[id] = new TrackedItem
                {
                    EntityId = id,
                    Path = facts.Path,
                    Name = facts.Name,
                    Category = category,
                    StackCount = facts.Count,
                    State = Outcome.OnGround,
                    X = x,
                    Y = y,
                    SeenAt = now,
                };
                this.seen.Add(id);
            }

            this.GroundItemsSeen = groundItems;
            foreach (var item in run.Items.Values)
            {
                if (this.seen.Contains(item.EntityId))
                {
                    continue;
                }

                var distance = Distance(item.X, item.Y, px, py);
                switch (item.State)
                {
                    case Outcome.OnGround when distance > NetworkRadius:
                        item.State = Outcome.OutOfRange;
                        break;
                    case Outcome.OnGround:
                        item.State = Outcome.Pending;
                        item.GoneAt = now;
                        break;
                    case Outcome.OutOfRange when distance < ConfirmMissingRadius:
                        // gone while we were away, no idea who
                        item.State = Outcome.Taken;
                        item.GoneAt = now;
                        break;
                }
            }
        }

        private void PollInventory(DateTime now, bool force)
        {
            var anyPending = this.Current?.Items.Values.Any(i => i.State == Outcome.Pending) == true;
            if (!force && now < this.nextInventoryRead)
            {
                return;
            }

            this.nextInventoryRead = now + TimeSpan.FromMilliseconds(anyPending ? 100 : 500);
            var totals = this.reader.ReadMainInventoryTotals(out var address);
            if (totals == null)
            {
                this.InventoryReadable = false;
                return;
            }

            this.InventoryReadable = true;
            if (this.lastInventory == null || address != this.lastInventoryAddress)
            {
                // new baseline, not pickups
                this.lastInventory = totals;
                this.lastInventoryAddress = address;
                return;
            }

            foreach (var kv in totals)
            {
                var before = this.lastInventory.GetValueOrDefault(kv.Key);
                if (kv.Value > before)
                {
                    this.gains.Add(new Gain(kv.Key, kv.Value - before, now));
                }
            }

            this.lastInventory = totals;
            this.gains.RemoveAll(g => g.Remaining <= 0 || now - g.Time > TimeSpan.FromSeconds(6));
        }

        private bool TryConsumeGain(TrackedItem item)
        {
            var wanted = item.StackCount;
            var got = 0;
            foreach (var gain in this.gains)
            {
                if (gain.Remaining <= 0 || gain.Path != item.Path || gain.Time < item.GoneAt - GainLookBack)
                {
                    continue;
                }

                var take = Math.Min(wanted - got, gain.Remaining);
                gain.Remaining -= take;
                got += take;
                if (got >= wanted)
                {
                    break;
                }
            }

            return got > 0;
        }

        private void ResolvePending(ZoneRun run, AreaInstance? area, DateTime now, bool leavingZone)
        {
            foreach (var item in run.Items.Values)
            {
                if (item.State != Outcome.Pending)
                {
                    continue;
                }

                if (this.TryConsumeGain(item))
                {
                    item.State = Outcome.PickedUp;
                    continue;
                }

                if (!this.InventoryReadable && area != null)
                {
                    // can't read inventory, so you were standing on it = yours
                    if (TryGridPos(area.Player, out var px, out var py) &&
                        Distance(item.X, item.Y, px, py) < PickupRadius)
                    {
                        item.State = Outcome.PickedUp;
                        continue;
                    }
                }

                if (leavingZone)
                {
                    item.State = Outcome.LeftBehind;
                }
                else if (now - item.GoneAt > PendingWindow)
                {
                    item.State = Outcome.Taken;
                }
            }
        }

        private void RefreshCounts()
        {
            this.ZoneCounts = this.Current?.CountNow(isCurrent: true) ?? new Counts();
            var session = new Counts();
            foreach (var run in this.runs.Values)
            {
                session.Add(run.CountNow(run == this.Current, i => i.InSession));
            }

            this.SessionCounts = session;
            this.AllTimeByBucket = this.LiveTotals();
            var all = new Counts();
            foreach (var c in this.AllTimeByBucket.Values)
            {
                all.Add(c);
            }

            this.AllTimeCounts = all;
        }

        private sealed class Gain
        {
            public Gain(string path, int amount, DateTime time)
            {
                this.Path = path;
                this.Remaining = amount;
                this.Time = time;
            }

            public string Path { get; }

            public int Remaining { get; set; }

            public DateTime Time { get; }
        }
    }
}
