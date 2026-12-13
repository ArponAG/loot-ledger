namespace LootLedger
{
    using System.Numerics;
    using GameHelper;
    using GameHelper.Plugin;
    using GameHelper.RemoteEnums;
    using ImGuiNET;
    using Newtonsoft.Json;

    public sealed class LootLedgerCore : PCore<LootLedgerSettings>
    {
        private const float LabelWidth = 80f;
        private const float NumberWidth = 46f;

        private static readonly Vector4 Bg = new(0.055f, 0.05f, 0.045f, 0.9f);
        private static readonly Vector4 Edge = new(0.45f, 0.36f, 0.22f, 0.22f);
        private static readonly Vector4 Hover = new(0.85f, 0.70f, 0.42f, 0.12f);
        private static readonly Vector4 Line = new(0.45f, 0.36f, 0.22f, 0.15f);
        private static readonly Vector4 Ink = new(0.86f, 0.83f, 0.78f, 1f);
        private static readonly Vector4 Dim = new(0.55f, 0.52f, 0.47f, 1f);
        private static readonly Vector4 Zero = new(0.36f, 0.34f, 0.31f, 1f);
        private static readonly Vector4 Gold = new(0.85f, 0.70f, 0.42f, 1f);
        private static readonly Vector4 Currency = new(0.80f, 0.75f, 0.60f, 1f);
        private static readonly Vector4 Good = new(0.55f, 0.80f, 0.48f, 1f);
        private static readonly Vector4 Warn = new(0.93f, 0.68f, 0.32f, 1f);
        private static readonly Vector4 Bad = new(0.88f, 0.44f, 0.38f, 1f);

        private Tracker? tracker;
        private Icons? icons;
        private string newWatched = string.Empty;
        private string popupSummary = string.Empty;
        private string popupWarning = string.Empty;
        private DateTime popupUntil;
        private bool confirmResetAll;

        private string SettingsPath => Path.Join(this.DllDirectory, "config", "settings.txt");

        private string TotalsPath => Path.Join(this.DllDirectory, "config", "totals.json");

        public override string GetDescription() =>
            "Counts loot that drops near you: what you picked up, left behind, or someone else took. Read-only.";

        public override void OnEnable(bool isGameOpened)
        {
            if (File.Exists(this.SettingsPath))
            {
                try
                {
                    // else the default list gets added on top of the saved one
                    var json = new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace };
                    this.Settings = JsonConvert.DeserializeObject<LootLedgerSettings>(File.ReadAllText(this.SettingsPath), json) ?? new();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Loot Ledger] Couldn't read settings, using defaults: {ex.Message}");
                    this.Settings = new();
                }
            }

            // older settings get the newer defaults
            if (this.Settings.Version < 6)
            {
                var add = this.Settings.Version < 2 ? Currencies.All
                    : this.Settings.Version < 3 ? Currencies.UncutGems.Concat(Currencies.GroupLabels)
                    : this.Settings.Version < 4 ? Currencies.GroupLabels
                    : Enumerable.Empty<string>();
                foreach (var name in add.Where(n => !this.Settings.WatchedItems.Contains(n, StringComparer.OrdinalIgnoreCase)))
                {
                    this.Settings.WatchedItems.Add(name);
                }

                if (this.Settings.Version < 5)
                {
                    this.Settings.OpenRecent = false;
                }

                this.Settings.LockPanel = false;
                this.Settings.Version = 6;
            }

            this.icons = new Icons(this.DllDirectory);
            this.tracker = new Tracker(TotalsStore.Load(this.TotalsPath), this.ShouldTrack, this.icons.Learn);
            this.tracker.LeftZone += this.OnLeftZone;
        }

        public override void OnDisable()
        {
            if (this.tracker != null)
            {
                this.tracker.LeftZone -= this.OnLeftZone;
                this.tracker.Shutdown();
                this.tracker = null;
            }

            this.icons?.Save();
            this.icons?.Unload();
            this.icons = null;
        }

        public override void SaveSettings()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(this.SettingsPath)!);
            File.WriteAllText(this.SettingsPath, JsonConvert.SerializeObject(this.Settings, Formatting.Indented));
        }

        public override void DrawUI()
        {
            if (this.tracker == null)
            {
                return;
            }

            this.tracker.Update();
            this.DrawPopup();
            if (this.ShouldShowPanel())
            {
                this.DrawPanel(this.tracker);
            }
        }

        public override void DrawSettings()
        {
            if (this.tracker != null)
            {
                if (!this.tracker.InventoryReadable && this.tracker.InventoryError.Length > 0)
                {
                    ImGui.TextColored(Warn, this.tracker.InventoryError);
                }

                if (this.tracker.Totals.LastError.Length > 0)
                {
                    ImGui.TextColored(Warn, this.tracker.Totals.LastError);
                }

                var run = this.tracker.Current;
                ImGui.TextDisabled(run == null
                    ? "Not counting right now (town, hideout or loading)."
                    : $"Counting in {run.Name}: {run.Items.Count} items so far, {this.tracker.GroundItemsSeen} in range right now.");

                // only worth showing when a real zone isn't being counted
                if (this.tracker.Current == null && !Tracker.InTownOrHideout() &&
                    Core.States.GameCurrentState == GameStateTypes.InGameState)
                {
                    ImGui.TextColored(Warn, "This zone isn't being counted. " + Tracker.AreaDebug());
                }
            }

            if (ImGui.CollapsingHeader("Watched items", ImGuiTreeNodeFlags.DefaultOpen))
            {
                if ((this.icons?.Available ?? 0) == 0)
                {
                    ImGui.TextColored(Warn, "No icons yet. Run tools\\export_icons.py once.");
                }

                ImGui.Checkbox("Hide items that haven't dropped this session", ref this.Settings.HideEmptyWatched);
                var currencies = Currencies.Known
                    .Concat((this.icons?.CurrencyNames ?? Enumerable.Empty<string>())
                        .Where(n => Currencies.WatchKey(n) == n && !Currencies.GroupLabels.Contains(n) && !Currencies.UncutGems.Contains(n)))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var groups = Currencies.GroupLabels.ToList();
                this.WatchGrid("Currency", currencies);
                this.WatchGrid("Uncut gems", Currencies.UncutGems);
                this.WatchGrid("Groups, all tiers in one row", groups);

                var choices = currencies.Concat(Currencies.UncutGems).Concat(groups).ToList();
                var others = this.Settings.WatchedItems.Where(n => !choices.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
                ImGui.Spacing();
                ImGui.TextDisabled("Other items");
                foreach (var name in others)
                {
                    if (ImGui.SmallButton($"x##{name}"))
                    {
                        this.Settings.WatchedItems.Remove(name);
                    }

                    ImGui.SameLine();
                    ImGui.Text(name);
                }

                ImGui.SetNextItemWidth(240);
                var enter = ImGui.InputTextWithHint("##newWatched", "Full item name, like Breach Splinter", ref this.newWatched, 100, ImGuiInputTextFlags.EnterReturnsTrue);
                ImGui.SameLine();
                if ((ImGui.Button("Add") || enter) && this.newWatched.Trim().Length > 0)
                {
                    var name = this.newWatched.Trim();
                    if (!this.Settings.WatchedItems.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        this.Settings.WatchedItems.Add(name);
                    }

                    this.newWatched = string.Empty;
                }
            }

            if (ImGui.CollapsingHeader("Panel"))
            {
                var mode = (int)this.Settings.Panel;
                ImGui.SetNextItemWidth(160);
                if (ImGui.Combo("Show in", ref mode, "Maps only\0Every zone\0Never\0"))
                {
                    this.Settings.Panel = (PanelMode)mode;
                }

                ImGui.Checkbox("Hide in town and hideout", ref this.Settings.HideInTownAndHideout);
                ImGui.Checkbox("Hide when the game isn't focused", ref this.Settings.HideWhenGameNotFocused);
                ImGui.Checkbox("Icons only, no names", ref this.Settings.IconsOnly);
                ImGui.Checkbox("Newest drops", ref this.Settings.ShowRecentItems);
                if (this.Settings.ShowRecentItems)
                {
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(90);
                    ImGui.SliderInt("##recent", ref this.Settings.RecentItemCount, 1, 10);
                }

                ImGui.Checkbox("Total per act", ref this.Settings.ShowByAct);
                ImGui.Checkbox("Counts per item type", ref this.Settings.ShowCategories);
                ImGui.Checkbox("Lock in place (unlock to drag it)", ref this.Settings.LockPanel);
            }

            if (ImGui.CollapsingHeader("Leaving a map"))
            {
                ImGui.Checkbox("Show a summary", ref this.Settings.ShowMapSummary);
                ImGui.Checkbox("Warn about items left behind", ref this.Settings.WarnLeftBehind);
                if (this.Settings.WarnLeftBehind)
                {
                    ImGui.Indent();
                    ImGui.Checkbox("Also in campaign zones", ref this.Settings.WarnLeftBehindInCampaign);
                    ImGui.Unindent();
                }

                ImGui.SetNextItemWidth(160);
                ImGui.SliderInt("Seconds on screen", ref this.Settings.PopupSeconds, 3, 30);
            }

            if (ImGui.CollapsingHeader("Also count"))
            {
                ImGui.TextDisabled("Watched items always count. Gold isn't counted yet.");
                ImGui.Checkbox("Everything", ref this.Settings.TrackEverything);
                ImGui.BeginDisabled(this.Settings.TrackEverything);
                ImGui.Checkbox("Other currency", ref this.Settings.TrackCurrency);
                ImGui.SameLine(200);
                ImGui.Checkbox("Uniques", ref this.Settings.TrackUniques);
                ImGui.Checkbox("Gems", ref this.Settings.TrackGems);
                ImGui.SameLine(200);
                ImGui.Checkbox("Waystones", ref this.Settings.TrackMaps);
                ImGui.Checkbox("Rare gear", ref this.Settings.TrackRareGear);
                ImGui.SameLine(200);
                ImGui.Checkbox("Normal and magic gear", ref this.Settings.TrackOtherGear);
                ImGui.Checkbox("Other items (tablets, fragments...)", ref this.Settings.TrackOtherItems);
                ImGui.EndDisabled();
            }

            if (ImGui.CollapsingHeader("Reset"))
            {
                if (ImGui.Button("Reset session"))
                {
                    this.tracker?.ResetSession();
                }

                ImGui.SameLine();
                if (!this.confirmResetAll)
                {
                    if (ImGui.Button("Reset all-time totals"))
                    {
                        this.confirmResetAll = true;
                    }
                }
                else
                {
                    if (ImGui.Button("Yes, delete all-time totals"))
                    {
                        this.tracker?.ResetAllTime();
                        this.confirmResetAll = false;
                    }

                    ImGui.SameLine();
                    if (ImGui.Button("Cancel"))
                    {
                        this.confirmResetAll = false;
                    }
                }
            }
        }

        private void WatchGrid(string title, IReadOnlyCollection<string> names)
        {
            ImGui.Spacing();
            ImGui.TextDisabled(title);
            ImGui.SameLine();
            if (ImGui.SmallButton($"All##{title}"))
            {
                this.Settings.WatchedItems = this.Settings.WatchedItems.Union(names, StringComparer.OrdinalIgnoreCase).ToList();
            }

            ImGui.SameLine();
            if (ImGui.SmallButton($"None##{title}"))
            {
                this.Settings.WatchedItems.RemoveAll(n => names.Contains(n, StringComparer.OrdinalIgnoreCase));
            }

            if (!ImGui.BeginTable($"##grid{title}", 3, ImGuiTableFlags.SizingStretchSame))
            {
                return;
            }

            var size = ImGui.GetFrameHeight();
            foreach (var name in names)
            {
                ImGui.TableNextColumn();
                var on = this.Settings.WatchedItems.Contains(name, StringComparer.OrdinalIgnoreCase);
                if (ImGui.Checkbox($"##w{name}", ref on))
                {
                    if (on)
                    {
                        this.Settings.WatchedItems.Add(name);
                    }
                    else
                    {
                        this.Settings.WatchedItems.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
                    }
                }

                // same spot for every icon so the names line up
                ImGui.SameLine();
                var icon = this.icons?.Get(name) ?? IntPtr.Zero;
                if (icon != IntPtr.Zero)
                {
                    ImGui.Image(icon, new Vector2(size, size));
                }
                else
                {
                    ImGui.Dummy(new Vector2(size, size));
                }

                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.Text(name);
            }

            ImGui.EndTable();
        }

        private static void PushPanelStyle()
        {
            ImGui.PushStyleColor(ImGuiCol.WindowBg, Bg);
            ImGui.PushStyleColor(ImGuiCol.Border, Edge);
            ImGui.PushStyleColor(ImGuiCol.Text, Ink);
            ImGui.PushStyleColor(ImGuiCol.Separator, Line);
            ImGui.PushStyleColor(ImGuiCol.TableBorderLight, Line);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 5f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(8, 6));
            ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(3, 1));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 2));
        }

        private static void PopPanelStyle()
        {
            ImGui.PopStyleVar(5);
            ImGui.PopStyleColor(5);
        }

        private static void Right(string text, Vector4 color)
        {
            var gap = ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X;
            if (gap > 0)
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + gap);
            }

            ImGui.TextColored(color, text);
        }

        private static void Number(int value, Vector4 color) =>
            Right(value.ToString(), value == 0 ? Zero : color);

        // own header row, the built-in one has a blue bar and hover highlight
        private static void Header(string first, params string[] rest)
        {
            ImGui.TableSetupColumn(first, ImGuiTableColumnFlags.WidthFixed, LabelWidth);
            foreach (var name in rest)
            {
                ImGui.TableSetupColumn(name, ImGuiTableColumnFlags.WidthFixed, NumberWidth);
            }

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(Dim, first);
            foreach (var name in rest)
            {
                ImGui.TableNextColumn();
                Right(name, Dim);
            }
        }

        private void OutcomeTable(string id, string first, IEnumerable<(string Name, Counts Counts)> rows, Vector4 nameColor, bool items = false)
        {
            if (!ImGui.BeginTable(id, 4, ImGuiTableFlags.SizingFixedFit))
            {
                return;
            }

            Header(first, "Mine", "Left", "Taken");
            foreach (var (name, c) in rows)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (items)
                {
                    this.ItemLabel(name, nameColor, string.Empty);
                }
                else
                {
                    ImGui.TextColored(nameColor, name);
                }

                ImGui.TableNextColumn();
                Number(c.PickedUp, Good);
                ImGui.TableNextColumn();
                Number(c.LeftBehind, Warn);
                ImGui.TableNextColumn();
                Number(c.Taken, Bad);
            }

            ImGui.EndTable();
        }

        // collapsible, state kept in settings. drawn by hand for a small arrow and tight rows
        private static bool Section(string title, string id, ref bool open)
        {
            var h = ImGui.GetTextLineHeight();
            var pos = ImGui.GetCursorScreenPos();
            var width = Math.Max(ImGui.GetContentRegionAvail().X, LabelWidth + (3 * NumberWidth));
            ImGui.Dummy(new Vector2(0, 3));
            pos.Y += 3;
            ImGui.SetCursorScreenPos(pos);
            if (ImGui.InvisibleButton($"##{id}", new Vector2(width, h)))
            {
                open = !open;
            }

            var draw = ImGui.GetWindowDrawList();
            if (ImGui.IsItemHovered())
            {
                draw.AddRectFilled(pos, pos + new Vector2(width, h), ImGui.GetColorU32(Hover), 3f);
            }

            var s = h * 0.22f;
            var c = new Vector2(pos.X + s + 1, pos.Y + (h / 2f));
            var arrow = ImGui.GetColorU32(Dim);
            if (open)
            {
                draw.AddTriangleFilled(c + new Vector2(-s, -s * 0.6f), c + new Vector2(s, -s * 0.6f), c + new Vector2(0, s * 0.8f), arrow);
            }
            else
            {
                draw.AddTriangleFilled(c + new Vector2(-s * 0.6f, -s), c + new Vector2(-s * 0.6f, s), c + new Vector2(s * 0.8f, 0), arrow);
            }

            draw.AddText(new Vector2(pos.X + (s * 2) + 6, pos.Y), ImGui.GetColorU32(Gold), title);
            return open;
        }

        private void ItemLabel(string name, Vector4 color, string suffix)
        {
            var icon = this.icons?.Get(Currencies.Group(name)) ?? IntPtr.Zero;
            if (icon == IntPtr.Zero)
            {
                // no own icon yet, use the group's (a rune gets the runes icon)
                icon = this.icons?.Get(Currencies.WatchKey(name)) ?? IntPtr.Zero;
            }

            if (icon == IntPtr.Zero)
            {
                ImGui.TextColored(color, suffix.Length > 0 ? $"{ShortNames.Of(name)} {suffix}" : ShortNames.Of(name));
                return;
            }

            var size = ImGui.GetTextLineHeight();
            ImGui.Image(icon, new Vector2(size, size));
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(name);
            }

            var text = this.Settings.IconsOnly ? suffix : (suffix.Length > 0 ? $"{ShortNames.Of(name)} {suffix}" : ShortNames.Of(name));
            if (text.Length > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(color, text);
            }
        }

        private static string Describe(TrackedItem item) => item.State switch
        {
            Outcome.PickedUp => "mine",
            Outcome.LeftBehind => "left",
            Outcome.Taken => "taken",
            Outcome.OutOfRange => "away",
            Outcome.Pending => "...",
            _ => "on ground",
        };

        private static Vector4 ColorOf(Outcome o) => o switch
        {
            Outcome.PickedUp => Good,
            Outcome.LeftBehind => Warn,
            Outcome.Taken => Bad,
            _ => Dim,
        };

        private bool IsWatched(string name) =>
            this.Settings.WatchedItems.Contains(Currencies.WatchKey(name), StringComparer.OrdinalIgnoreCase);

        private bool ShouldTrack(string path, string name, Category category)
        {
            if (this.Settings.TrackEverything || this.IsWatched(name))
            {
                return true;
            }

            return category switch
            {
                Category.Currency => this.Settings.TrackCurrency,
                Category.Unique => this.Settings.TrackUniques,
                Category.Gem => this.Settings.TrackGems,
                Category.Map => this.Settings.TrackMaps,
                Category.RareGear => this.Settings.TrackRareGear,
                Category.OtherGear => this.Settings.TrackOtherGear,
                _ => this.Settings.TrackOtherItems,
            };
        }

        private bool ShouldShowPanel()
        {
            if (this.Settings.Panel == PanelMode.Never ||
                Core.States.GameCurrentState != GameStateTypes.InGameState ||
                (this.Settings.HideWhenGameNotFocused && !Core.Process.Foreground))
            {
                return false;
            }

            if (this.Settings.HideInTownAndHideout && Tracker.InTownOrHideout())
            {
                return false;
            }

            return this.Settings.Panel != PanelMode.MapsOnly || this.tracker?.Current?.IsMap == true;
        }

        private void OnLeftZone(ZoneRun run, Counts counts)
        {
            this.icons?.Save();
            this.popupSummary = string.Empty;
            this.popupWarning = string.Empty;
            if (run.IsMap && this.Settings.ShowMapSummary && counts.Dropped > 0)
            {
                this.popupSummary = $"{run.Name}: {counts.Dropped} dropped, {counts.PickedUp} picked up, " +
                                    $"{counts.LeftBehind} left behind, {counts.Taken} taken by others.";
            }

            if (this.Settings.WarnLeftBehind && counts.LeftBehind > 0 &&
                (run.IsMap || this.Settings.WarnLeftBehindInCampaign))
            {
                var names = run.Items.Values
                    .Where(i => i.State == Outcome.LeftBehind)
                    .GroupBy(i => i.Name)
                    .OrderByDescending(g => this.IsWatched(g.Key))
                    .ThenByDescending(g => g.Count())
                    .Select(g => g.Count() > 1 ? $"{ShortNames.Of(g.Key)} x{g.Count()}" : ShortNames.Of(g.Key))
                    .ToList();
                var shown = string.Join(", ", names.Take(5));
                var more = names.Count > 5 ? $" and {names.Count - 5} more" : string.Empty;
                var noun = counts.LeftBehind == 1 ? "item" : "items";
                this.popupWarning = $"You left {counts.LeftBehind} {noun} behind in {run.Name}: {shown}{more}.";
            }

            if (this.popupSummary.Length > 0 || this.popupWarning.Length > 0)
            {
                this.popupUntil = DateTime.UtcNow.AddSeconds(Math.Max(1, this.Settings.PopupSeconds));
            }
        }

        private void DrawPopup()
        {
            if (DateTime.UtcNow > this.popupUntil || (this.Settings.HideWhenGameNotFocused && !Core.Process.Foreground))
            {
                return;
            }

            var io = ImGui.GetIO();
            ImGui.SetNextWindowPos(new Vector2(io.DisplaySize.X / 2f, io.DisplaySize.Y * 0.12f), ImGuiCond.Always, new Vector2(0.5f, 0f));
            ImGui.SetNextWindowSizeConstraints(new Vector2(200, 0), new Vector2(560, 400));
            var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings |
                        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoInputs;
            PushPanelStyle();
            if (ImGui.Begin("###LootLedgerPopup", flags))
            {
                ImGui.TextColored(Gold, "LOOT LEDGER");
                ImGui.PushTextWrapPos(540);
                if (this.popupSummary.Length > 0)
                {
                    ImGui.Text(this.popupSummary);
                }

                if (this.popupWarning.Length > 0)
                {
                    ImGui.TextColored(Warn, this.popupWarning);
                }

                ImGui.PopTextWrapPos();
            }

            ImGui.End();
            PopPanelStyle();
        }

        private void DrawPanel(Tracker t)
        {
            var locked = this.Settings.LockPanel;
            ImGui.SetNextWindowPos(this.Settings.PanelPos, locked ? ImGuiCond.Always : ImGuiCond.Appearing);
            var flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings |
                        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollbar;
            if (locked)
            {
                flags |= ImGuiWindowFlags.NoMove;
            }

            PushPanelStyle();
            if (ImGui.Begin("###LootLedgerPanel", flags))
            {
                var run = t.Current;
                ImGui.SetWindowFontScale(0.78f);
                ImGui.TextColored(Dim, "LOOT LEDGER");
                ImGui.SetWindowFontScale(1f);
                if (!t.InventoryReadable)
                {
                    ImGui.TextColored(Warn, "Can't read inventory, counts may be off");
                }

                var zoneTitle = run == null ? "Town or hideout" : run.Name.Length > 0 ? run.Name : "This zone";
                if (Section(zoneTitle, "summary", ref this.Settings.OpenSummary))
                {
                    this.DrawSummary(t);
                }

                if (this.Settings.WatchedItems.Count > 0 && Section("Watched", "watched", ref this.Settings.OpenWatched))
                {
                    var session = t.SessionCounts;
                    var rows = this.Settings.WatchedItems
                        .Select(n => (n, session.For(n)))
                        .Where(r => !this.Settings.HideEmptyWatched || r.Item2.Dropped > 0)
                        .ToList();
                    if (rows.Count == 0)
                    {
                        ImGui.TextColored(Zero, "Nothing yet this session");
                    }
                    else
                    {
                        OutcomeTable("##watched", "session", rows, Currency, items: true);
                    }
                }

                if (this.Settings.ShowByAct && t.AllTimeByBucket.Count > 0 &&
                    Section("Total by act", "byact", ref this.Settings.OpenByAct))
                {
                    OutcomeTable("##byact", string.Empty, t.AllTimeByBucket.Select(kv => (kv.Key, kv.Value)), Ink);
                }

                if (this.Settings.ShowCategories && t.SessionCounts.ByCategory.Count > 0 &&
                    Section("By type", "types", ref this.Settings.OpenTypes))
                {
                    var rows = Categories.All
                        .Select(Categories.Label)
                        .Where(t.SessionCounts.ByCategory.ContainsKey)
                        .Select(label => (label, t.SessionCounts.ByCategory[label]));
                    OutcomeTable("##types", "session", rows, Ink);
                }

                this.DrawRecent(run);

                if (!locked)
                {
                    this.Settings.PanelPos = ImGui.GetWindowPos();
                }
            }

            ImGui.End();
            PopPanelStyle();
        }

        private void DrawSummary(Tracker t)
        {
            if (!ImGui.BeginTable("##summary", 4, ImGuiTableFlags.SizingFixedFit))
            {
                return;
            }

            Header(string.Empty, "Zone", "Session", "Total");
            var zone = t.ZoneCounts;
            var session = t.SessionCounts;
            var all = t.AllTimeCounts;
            Row("Dropped", Ink, zone.Dropped, session.Dropped, all.Dropped);
            Row("Mine", Good, zone.PickedUp, session.PickedUp, all.PickedUp);
            Row("Left", Warn, null, session.LeftBehind, all.LeftBehind);
            Row("Taken", Bad, zone.Taken, session.Taken, all.Taken);
            if (zone.OnGround > 0)
            {
                Row("On ground", Ink, zone.OnGround, null, null);
            }

            ImGui.EndTable();

            static void Row(string label, Vector4 color, int? zone, int? session, int? all)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.Text(label);
                foreach (var value in new[] { zone, session, all })
                {
                    ImGui.TableNextColumn();
                    if (value is int v)
                    {
                        Number(v, color);
                    }
                }
            }
        }

        private void DrawRecent(ZoneRun? run)
        {
            if (!this.Settings.ShowRecentItems || run == null || run.Items.Count == 0)
            {
                return;
            }

            if (!Section("Newest", "recent", ref this.Settings.OpenRecent))
            {
                return;
            }

            if (ImGui.BeginTable("##recent", 2, ImGuiTableFlags.SizingFixedFit))
            {
                ImGui.TableSetupColumn("name", ImGuiTableColumnFlags.WidthFixed, LabelWidth + NumberWidth);
                ImGui.TableSetupColumn("state", ImGuiTableColumnFlags.WidthFixed, NumberWidth * 2);
                foreach (var item in run.Items.Values.OrderByDescending(i => i.SeenAt).Take(Math.Max(1, this.Settings.RecentItemCount)))
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    this.ItemLabel(item.Name, item.Category == Category.Currency ? Currency : Ink, item.StackCount > 1 ? $"x{item.StackCount}" : string.Empty);
                    ImGui.TableNextColumn();
                    Right(Describe(item), ColorOf(item.State));
                }

                ImGui.EndTable();
            }
        }
    }
}
