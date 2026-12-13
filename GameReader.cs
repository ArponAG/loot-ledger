namespace LootLedger
{
    using System.Collections;
    using System.Reflection;
    using GameHelper;
    using GameHelper.RemoteEnums;
    using GameHelper.RemoteObjects.Components;
    using GameHelper.RemoteObjects.States.InGameStateObjects;
    using GameOffsets.Natives;
    using GameOffsets.Objects.States.InGameState;

    // inventory + Item ctor are internal in GH, so reflection (LootValue does the same). read only
    internal sealed class GameReader
    {
        private static readonly BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private PropertyInfo? handleProp;
        private MethodInfo? readInventory;
        private MethodInfo? readInventoryItem;
        private MethodInfo? readPtrVector;
        private PropertyInfo? playerInventoriesProp;
        private bool setupFailed;

        public string LastError { get; private set; } = string.Empty;

        public static Item? ReadItem(IntPtr itemAddress)
        {
            if (itemAddress == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                return Activator.CreateInstance(typeof(Item), AnyInstance, null, new object[] { itemAddress }, null) as Item;
            }
            catch
            {
                return null;
            }
        }

        public static bool TryDescribe(Item item, out ItemFacts facts)
        {
            facts = default;
            if (string.IsNullOrEmpty(item.Path))
            {
                return false;
            }

            var name = item.TryGetComponent<Base>(out var b) && !string.IsNullOrWhiteSpace(b.BaseItemName)
                ? b.BaseItemName.Trim()
                : ShortName(item.Path);
            var rarity = item.TryGetComponent<Mods>(out var mods) ? mods.Rarity : Rarity.Normal;
            var count = item.TryGetComponent<GameHelper.RemoteObjects.Components.Stack>(out var stack) && stack.Count > 0 ? stack.Count : 1;
            var art = item.TryGetComponent<RenderItem>(out var render) ? render.ResourcePath : string.Empty;
            facts = new ItemFacts(item.Path, name, rarity, count, art);
            return true;
        }

        public Dictionary<string, int>? ReadMainInventoryTotals(out IntPtr inventoryAddress)
        {
            inventoryAddress = IntPtr.Zero;
            if (!this.EnsureSetup())
            {
                return null;
            }

            try
            {
                var serverData = Core.States.InGameStateObject.CurrentAreaInstance.ServerDataObject;
                if (this.playerInventoriesProp!.GetValue(serverData) is not IDictionary inventories ||
                    !inventories.Contains(InventoryName.MainInventory1) ||
                    inventories[InventoryName.MainInventory1] is not IntPtr invAddr ||
                    invAddr == IntPtr.Zero)
                {
                    return null;
                }

                // GH swaps the handle when the game restarts
                var handle = this.handleProp!.GetValue(Core.Process);
                if (handle == null)
                {
                    return null;
                }

                inventoryAddress = invAddr;
                var inv = (InventoryStruct)this.readInventory!.Invoke(handle, new object[] { invAddr })!;
                var slots = (IntPtr[])this.readPtrVector!.Invoke(handle, new object[] { inv.ItemList })!;
                var totals = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var slot in slots.Distinct())
                {
                    if (slot == IntPtr.Zero)
                    {
                        continue;
                    }

                    var invItem = (InventoryItemStruct)this.readInventoryItem!.Invoke(handle, new object[] { slot })!;
                    var item = ReadItem(invItem.Item);
                    if (item == null || !TryDescribe(item, out var facts))
                    {
                        continue;
                    }

                    totals[facts.Path] = totals.GetValueOrDefault(facts.Path) + facts.Count;
                }

                return totals;
            }
            catch (Exception ex)
            {
                this.LastError = ex.GetBaseException().Message;
                return null;
            }
        }

        private static string ShortName(string path)
        {
            var slash = path.LastIndexOf('/');
            return slash >= 0 && slash < path.Length - 1 ? path[(slash + 1)..] : path;
        }

        private bool EnsureSetup()
        {
            if (this.handleProp != null)
            {
                return true;
            }

            if (this.setupFailed)
            {
                return false;
            }

            try
            {
                var prop = typeof(GameProcess).GetProperty("Handle", AnyInstance)
                    ?? throw new MissingMemberException("GameProcess.Handle");
                var handleObj = prop.GetValue(Core.Process);
                if (handleObj == null)
                {
                    return false;
                }

                var methods = handleObj.GetType().GetMethods(AnyInstance);
                var readMem = methods.First(m => m.Name == "ReadMemory" && m.IsGenericMethod && m.GetParameters().Length == 1);
                var readVec = methods.First(m => m.Name == "ReadStdVector" && m.IsGenericMethod &&
                                                 m.GetParameters().Length == 1 &&
                                                 m.GetParameters()[0].ParameterType == typeof(StdVector));
                this.readInventory = readMem.MakeGenericMethod(typeof(InventoryStruct));
                this.readInventoryItem = readMem.MakeGenericMethod(typeof(InventoryItemStruct));
                this.readPtrVector = readVec.MakeGenericMethod(typeof(IntPtr));
                this.playerInventoriesProp = typeof(ServerData).GetProperty("PlayerInventories", AnyInstance)
                    ?? throw new MissingMemberException("ServerData.PlayerInventories");
                this.handleProp = prop;
                return true;
            }
            catch (Exception ex)
            {
                this.setupFailed = true;
                this.LastError = "Can't read the inventory with this GameHelper2 version: " + ex.GetBaseException().Message;
                return false;
            }
        }
    }

    internal readonly record struct ItemFacts(string Path, string Name, Rarity Rarity, int Count, string ArtPath);
}
