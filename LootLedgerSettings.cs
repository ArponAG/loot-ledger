namespace LootLedger
{
    using System.Numerics;
    using GameHelper.Plugin;

    public enum PanelMode
    {
        MapsOnly,
        AllZones,
        Never,
    }

    public sealed class LootLedgerSettings : IPSettings
    {
        public bool TrackEverything = false;
        public bool TrackCurrency = true;
        public bool TrackUniques = true;
        public bool TrackGems = true;
        public bool TrackMaps = true;
        public bool TrackRareGear = false;
        public bool TrackOtherGear = false;
        public bool TrackOtherItems = true;

        // bumped when defaults change, see OnEnable
        public int Version = 0;

        // always counted and shown in the panel. full base name as shown in game
        public List<string> WatchedItems = Currencies.All.ToList();
        public bool HideEmptyWatched = true;

        public PanelMode Panel = PanelMode.AllZones;
        public bool HideInTownAndHideout = true;
        public bool HideWhenGameNotFocused = true;
        public bool ShowCategories = false;
        public bool ShowByAct = false;
        public bool IconsOnly = true;
        public bool ShowRecentItems = true;
        public int RecentItemCount = 3;
        public bool LockPanel = false;
        public Vector2 PanelPos = new(10, 260);
        public bool OpenSummary = true;
        public bool OpenWatched = true;
        public bool OpenByAct = true;
        public bool OpenTypes = true;
        public bool OpenRecent = false;

        public bool ShowMapSummary = true;
        public bool WarnLeftBehind = true;
        public bool WarnLeftBehindInCampaign = false;
        public int PopupSeconds = 8;
    }
}
