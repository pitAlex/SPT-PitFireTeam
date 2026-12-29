using Il2CppInterop.Runtime;
using Arena.UI;
using Comfort.Common;
using EFT;
using EFT.Builds;
using EFT.Communications;
using EFT.HealthSystem;
using EFT.InputSystem;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using EFT.UI.Screens;
using EFT.UI.Settings;
using pitTeam.Modules;
using pitTeam.Utils;
using HarmonyLib;
using SPTushonka.Common.Http;
using SPTushonka.Common.Utils;
using SPTushonka.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using dropDownItem = EFT.Customization.CustomizationSuite;
using OtherProfileResult = EFT.OtherPlayerProfileDescriptor;
using ResultProfile = EFT.OtherPlayerProfile;

namespace pitTeam.Patches
{
    internal class FriendlyTeammateBodyResponse<T>
    {
        public int err { get; set; }
        public string errmsg { get; set; }
        public T data { get; set; }
    }

    internal class FriendlyTeammateLoadoutOption
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    internal class FriendlyTeammateTacticOption
    {
        public string Id { get; set; }
        public string Name { get; set; }
    }

    internal class FriendlyTeammateProfileOptions
    {
        public bool ProficiencyOnly { get; set; }
        public bool LockCombatSettings { get; set; }
        public bool HideSkills { get; set; }
        public bool HideRaidStats { get; set; }
        public List<string> VisibleSkills { get; set; }
        public List<FriendlyTeammateInsuredItem> InsuredItems { get; set; }
        public List<FriendlyTeammateInsuredItem> PlayerInsuredItems { get; set; }
        public string CurrentLoadoutId { get; set; }
        public string CurrentTactic { get; set; }
        public float Aggression { get; set; } = 50f;
        public float SelfDetermination { get; set; } = 50f;
        public FollowerProficiencyModifierValues Proficiency { get; set; } = new FollowerProficiencyModifierValues();
        public List<FriendlyTeammateLoadoutOption> Loadouts { get; set; }
        public List<FriendlyTeammateTacticOption> Tactics { get; set; }
        public List<string> OwnedBodyCustomizationIds { get; set; }
        public List<string> OwnedFeetCustomizationIds { get; set; }
        public FriendlyTeammateProfileRecoveryNotice RecoveryNotice { get; set; }
    }

    internal class FriendlyTeammateProfileRecoveryNotice
    {
        public bool Recovered { get; set; }
        public int RemovedItemCount { get; set; }
        public string Message { get; set; }
    }

    internal class FriendlyTeammateSuitRequest
    {
        public string aid { get; set; }
        public string[] suit { get; set; }
    }

    internal class FriendlyTeammateRenameRequest
    {
        public string aid { get; set; }
        public string nickname { get; set; }
    }

    internal class FriendlyTeammateAggressionRequest
    {
        public string aid { get; set; }
        public float aggression { get; set; }
    }

    internal class FriendlyTeammateProficiencyRequest
    {
        public string aid { get; set; }
        public FollowerProficiencyModifierValues proficiency { get; set; }
        public float? selfDetermination { get; set; }
    }

    internal class FriendlyTeammateTacticRequest
    {
        public string aid { get; set; }
        public string tactic { get; set; }
    }

    internal sealed class ProfileOverlayHeaderDragHandle : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        public ProfileOverlayHeaderDragHandle(System.IntPtr pointer) : base(pointer) { }

        public RectTransform Target;

        private bool _dragging;

        public void OnBeginDrag(PointerEventData eventData)
        {
            _dragging = Target != null;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_dragging || Target == null)
            {
                return;
            }

            Vector2 delta = eventData.delta;
            Target.offsetMin += delta;
            Target.offsetMax += delta;
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _dragging = false;
        }
    }

    internal sealed class ProfileTooltipHoverController : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public ProfileTooltipHoverController(System.IntPtr pointer) : base(pointer) { }

        private string tooltipText;
        private Vector2 tooltipOffset = new Vector2(5f, 7f);

        public void Configure(string text, Vector2? offset = null)
        {
            tooltipText = text ?? string.Empty;
            tooltipOffset = offset ?? new Vector2(5f, 7f);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (string.IsNullOrWhiteSpace(tooltipText))
            {
                return;
            }

            ItemUiContext instance = ItemUiContext.Instance;
            instance?.Tooltip?.Show(tooltipText, tooltipOffset, 0f, null);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            ItemUiContext instance = ItemUiContext.Instance;
            instance?.Tooltip?.Close();
        }

        private void OnDisable()
        {
            ItemUiContext instance = ItemUiContext.Instance;
            instance?.Tooltip?.Close();
        }
    }

    internal partial class OtherPlayerProfileScreenPatch : ModulePatch
    {
        private const string OptionsRoute = "/singleplayer/pitfireteam/teammate/profile/options";
        private const string SuitRoute = "/singleplayer/pitfireteam/teammate/profile/suit";
        private const string RenameRoute = "/singleplayer/pitfireteam/teammate/profile/rename";
        private const string DefaultEquipmentRoute = "/singleplayer/pitfireteam/teammate/profile/default-equipment";
        private const string RepairEquipmentRoute = "/singleplayer/pitfireteam/teammate/profile/repair-equipment";
        private const string AggressionRoute = "/singleplayer/pitfireteam/teammate/profile/aggression";
        private const string TacticRoute = "/singleplayer/pitfireteam/teammate/profile/tactic";
        private const string DefaultLoadoutId = "000000000000000000000000";
        private const string DefaultLoadoutName = "Default";

        private static readonly PropertyInfo PlayerModelWindowField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "_playerModelWithStatsWindow");
        private static readonly PropertyInfo ClothingPanelField = AccessTools.Property(typeof(InventoryPlayerModelWithStatsWindow), "_clothingPanel");
        private static readonly PropertyInfo NicknameLabelField = AccessTools.Property(typeof(InventoryPlayerModelWithStatsWindow), "_nicknameLabel");
        private static readonly PropertyInfo ShortStatsPanelField = AccessTools.Property(typeof(InventoryPlayerModelWithStatsWindow), "_shortStatsPanel");
        private static readonly PropertyInfo NicknameFieldInputField = AccessTools.Property(typeof(NicknameField), "_inputField");
        private static readonly PropertyInfo NicknameFieldStatusLabelField = AccessTools.Property(typeof(NicknameField), "_statusLabel");
        private static readonly PropertyInfo NicknameFieldUsedSymbolsField = AccessTools.Property(typeof(NicknameField), "_usedSymbolsCount");
        private static readonly PropertyInfo BackButtonField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "_backButton");
        private static readonly PropertyInfo SettingsScreenGameTabField = AccessTools.Property(typeof(SettingsScreen), "_gameSettingsScreen");
        private static readonly PropertyInfo ReportPanelField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "_reportPanel");
        private static readonly PropertyInfo OverallStatsPanelField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "_overallStatsPanel");
        private static readonly PropertyInfo AchievementsProgressBlockField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "_achievementsProgressBlock");
        private static readonly PropertyInfo AchievementsBlockPlaceholderField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "_achievementsBlockPlaceholder");
        private static readonly PropertyInfo WeaponsBlockPlaceholderField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "_weaponsBlockPlaceholder");
        private static readonly PropertyInfo NonWeaponItemsBlockPlaceholderField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "_nonWeaponItemsBlockPlaceholder");
        private static readonly PropertyInfo WeaponsGridLayoutGroupField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "_weaponsGridLayoutGroup");
        private static readonly PropertyInfo NonWeaponItemsGridLayoutGroupField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "_nonWeaponItemsGridLayoutGroup");
        private static readonly PropertyInfo SkillsScreenListTabField = AccessTools.Property(typeof(SkillsScreen), "_listTab");
        private static readonly PropertyInfo SkillsScreenThumbsTabField = AccessTools.Property(typeof(SkillsScreen), "_thumbsTab");
        private static readonly PropertyInfo SkillsScreenTabsControllerField = AccessTools.Property(typeof(SkillsScreen), "_skillViewTabGroup");
        private static readonly PropertyInfo SkillsAndMasteringSkillsScreenField = AccessTools.Property(typeof(SkillsAndMasteringScreen), "_skillsScreen");
        private static readonly PropertyInfo InventorySkillsAndMasteringScreenField = AccessTools.Property(typeof(InventoryScreen), "_skillsAndMasteringScreen");
        private static readonly PropertyInfo SkillManagerSkillsField = AccessTools.Property(typeof(SkillManager), nameof(SkillManager.Skills));
        private static readonly PropertyInfo SkillManagerDisplayListField = AccessTools.Property(typeof(SkillManager), nameof(SkillManager.DisplayList));
        private static readonly PropertyInfo UiField = AccessTools.Property(typeof(OtherPlayerProfileScreen), "UI");
        private static readonly PropertyInfo TransferItemsScreenStashPanelField = AccessTools.Property(typeof(TransferItemsScreen), "_stashPanel");
        private static readonly PropertyInfo InventoryScreenItemsPanelField = AccessTools.Property(typeof(InventoryScreen), "_itemsPanel");
        private static readonly PropertyInfo ItemsPanelComplexStashPanelField = AccessTools.Property(typeof(ItemsPanel), "_complexStashPanel");
        private static readonly PropertyInfo ComplexStashPanelLootPanelField = AccessTools.Property(typeof(ComplexStashPanel), "_lootPanel");
        private static readonly PropertyInfo ComplexStashPanelEquipmentPanelSourceField = AccessTools.Property(typeof(ComplexStashPanel), "_equipmentPanelSource");
        private static readonly PropertyInfo ComplexStashPanelComplexPanelField = AccessTools.Property(typeof(ComplexStashPanel), "_complexPanel");
        private static readonly PropertyInfo ComplexStashPanelContainerNamePanelField = AccessTools.Property(typeof(ComplexStashPanel), "_containerNamePanel");
        private static readonly PropertyInfo ContainersPanelSlotViewsContainerField = AccessTools.Property(typeof(ContainersPanel), "_slotViewsContainer");
        private static readonly PropertyInfo ContainersPanelDogtagSlotViewField = AccessTools.Property(typeof(ContainersPanel), "_dogtagSlotView");
        private static readonly string PluginDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;
        private static readonly Vector2 SkillsScreenOffset = new Vector2(-38f, -100f);
        private static readonly Vector2 FactionBadgeFollowerOffset = new Vector2(0f, -60f);
        private static readonly EquipmentSlot[] LoadoutEditorContainerSlots =
        {
            EquipmentSlot.TacticalVest,
            EquipmentSlot.Pockets,
            EquipmentSlot.Backpack
        };
        private static readonly EquipmentSlot[] LoadoutEditorEquipmentSlots =
        {
            EquipmentSlot.Scabbard,
            EquipmentSlot.Holster,
            EquipmentSlot.FirstPrimaryWeapon,
            EquipmentSlot.SecondPrimaryWeapon,
            EquipmentSlot.Eyewear,
            EquipmentSlot.FaceCover,
            EquipmentSlot.Headwear,
            EquipmentSlot.Earpiece,
            EquipmentSlot.ArmorVest,
            EquipmentSlot.ArmBand,
            EquipmentSlot.Dogtag
        };
        private static readonly HashSet<ESkillId> HiddenFollowerSkills = new HashSet<ESkillId>
        {
            ESkillId.Charisma,
            ESkillId.Attention,
            ESkillId.Intellect,
            ESkillId.Search,
            ESkillId.WeaponTreatment,
            ESkillId.Crafting,
            ESkillId.HideoutManagement
        };

        public static ResultProfile ViewedProfile { get; set; }
        public static OtherPlayerProfileScreen ActiveProfileScreen { get; set; }
        public static InventoryController ActiveProfileInventoryController { get; set; }
        public static EFT.InventoryLogic.OfflineInventoryController ActiveProfileBackendInventoryController { get; set; }
        public static EFT.IEftSession ActiveProfileSession { get; set; }
        public static InventoryPlayerModelWithStatsWindow ActiveProfilePlayerModelWindow { get; set; }
        public static Transform LoadoutSelector { get; set; }
        public static DefaultUIButton EditLoadoutButton { get; set; }
        public static Transform EditLoadoutButtonRoot { get; set; }
        public static GameObject LoadoutEditorOverlayRoot { get; set; }
        public static GameObject ProfileRecoveryOverlayRoot { get; set; }
        public static SimpleStashPanel LoadoutEditorStashPanel { get; set; }
        public static ComplexStashPanel LoadoutEditorEquipmentPanel { get; set; }
        public static Profile LoadoutEditorProfile { get; set; }
        public static InventoryController LoadoutEditorInventoryController { get; set; }
        public static EFT.InventoryLogic.ItemContext LoadoutEditorEquipmentContext { get; set; }
        public static JsonType.FlatItem[] LoadoutEditorInitialEquipmentItems { get; set; }
        public static JsonType.FlatItem[] LoadoutEditorInitialStashItems { get; set; }
        private static Dictionary<string, EItemPinLockState> LoadoutEditorOriginalPinLockStates { get; } =
            new Dictionary<string, EItemPinLockState>(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, Item> LoadoutEditorEquipmentItemsById { get; } =
            new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, Item> LoadoutEditorStashItemsById { get; } =
            new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        public static string ActiveTeammateLoadoutId { get; set; }
        public static string ActiveTeammateLoadoutName { get; set; }
        public static SkillsScreen SkillsPanel { get; set; }
        public static RectTransform SkillsPanelHost { get; set; }
        public static CustomTextMeshProUGUI OriginalNicknameLabel { get; set; }
        public static DefaultUIButton NicknameRenameButton { get; set; }
        public static Transform NicknameRenameButtonRoot { get; set; }
        public static GameObject RenameOverlayRoot { get; set; }
        public static NicknameField RenameOverlayField { get; set; }
        public static Vector2? OriginalNicknameAnchoredPosition { get; set; }
        public static RectTransform FactionBadgeIconsContainer { get; set; }
        public static Vector2? OriginalFactionBadgeAnchoredPosition { get; set; }
        public static GameObject OriginalHideoutButtonPanel { get; set; }
        public static bool? OriginalHideoutButtonPanelActive { get; set; }
        private static Dictionary<GameObject, bool> HiddenRightSideRoots { get; } = new Dictionary<GameObject, bool>();
        private static Dictionary<RectTransform, Vector2> ProfileScaleOriginalPositions { get; } = new Dictionary<RectTransform, Vector2>();
        private static Coroutine PendingAggressionPersistCoroutine { get; set; }
        private static int PendingAggressionPersistRevision { get; set; }
        internal static Action PendingBackOverrideAction { get; set; }
        internal static Action ActiveBackOverrideAction { get; set; }
        private static string PendingRecruitProfileAccountId { get; set; }
        private const float DisabledTaskBarOpacityMultiplier = 0.45f;
        private static CanvasGroup LockedProfileTaskBar { get; set; }
        private static float ProfileTaskBarOriginalAlpha { get; set; }
        private static bool ProfileTaskBarWasInteractable { get; set; }
        private static bool ProfileTaskBarBlockedRaycasts { get; set; }

        internal static bool IsLoadoutEditorEquipmentContext(EFT.InventoryLogic.ItemContext context)
        {
            if (context == null || LoadoutEditorEquipmentContext == null)
            {
                return false;
            }

            EFT.InventoryLogic.ItemContext current = context;
            while (current != null)
            {
                if (current == LoadoutEditorEquipmentContext)
                {
                    return true;
                }

                current = current.Source;
            }

            return false;
        }

        internal static bool IsLoadoutEditorEquipmentItem(Item item)
        {
            if (item == null || LoadoutEditorProfile?.Inventory?.Equipment == null || LoadoutEditorOverlayRoot == null)
            {
                return false;
            }

            if (IsItemInLoadoutEditorRoot(item, LoadoutEditorProfile.Inventory.Equipment))
            {
                return true;
            }

            RebuildLoadoutEditorItemIndexes();
            return TryGetIndexedLoadoutEditorItem(
                item.Id,
                LoadoutEditorEquipmentItemsById,
                LoadoutEditorProfile.Inventory.Equipment,
                out Item indexedItem)
                && ReferenceEquals(indexedItem, item);
        }

        internal static bool TryGetLoadoutEditorEquipmentItem(string itemId, out Item item)
        {
            item = null;
            if (string.IsNullOrWhiteSpace(itemId) || LoadoutEditorProfile?.Inventory?.Equipment == null || LoadoutEditorOverlayRoot == null)
            {
                return false;
            }

            if (TryGetIndexedLoadoutEditorItem(
                itemId,
                LoadoutEditorEquipmentItemsById,
                LoadoutEditorProfile.Inventory.Equipment,
                out item))
            {
                return true;
            }

            RebuildLoadoutEditorItemIndexes();
            return TryGetIndexedLoadoutEditorItem(
                itemId,
                LoadoutEditorEquipmentItemsById,
                LoadoutEditorProfile.Inventory.Equipment,
                out item);
        }

        internal static bool TryGetLoadoutEditorItem(string itemId, out Item item)
        {
            item = null;
            if (string.IsNullOrWhiteSpace(itemId) || LoadoutEditorProfile?.Inventory == null || LoadoutEditorOverlayRoot == null)
            {
                return false;
            }

            if (TryGetLoadoutEditorEquipmentItem(itemId, out item))
            {
                return true;
            }

            if (TryGetIndexedLoadoutEditorItem(
                itemId,
                LoadoutEditorStashItemsById,
                LoadoutEditorProfile.Inventory.Stash,
                out item))
            {
                return true;
            }

            RebuildLoadoutEditorItemIndexes();
            if (TryGetIndexedLoadoutEditorItem(
                    itemId,
                    LoadoutEditorEquipmentItemsById,
                    LoadoutEditorProfile.Inventory.Equipment,
                    out item))
            {
                return true;
            }

            return TryGetIndexedLoadoutEditorItem(
                itemId,
                LoadoutEditorStashItemsById,
                LoadoutEditorProfile.Inventory.Stash,
                out item);
        }

        internal static bool IsLoadoutEditorStashItem(Item item)
        {
            if (IsItemInLoadoutEditorRoot(item, LoadoutEditorProfile?.Inventory?.Stash))
            {
                return true;
            }

            RebuildLoadoutEditorItemIndexes();
            return TryGetIndexedLoadoutEditorItem(
                item?.Id,
                LoadoutEditorStashItemsById,
                LoadoutEditorProfile?.Inventory?.Stash,
                out Item indexedItem)
                && ReferenceEquals(indexedItem, item);
        }

        internal static bool IsLoadoutEditorItem(Item item)
        {
            if (IsItemInLoadoutEditorRoot(item, LoadoutEditorProfile?.Inventory?.Stash)
                || IsItemInLoadoutEditorRoot(item, LoadoutEditorProfile?.Inventory?.Equipment))
            {
                return true;
            }

            string itemId = item?.Id;
            return !string.IsNullOrWhiteSpace(itemId)
                && (LoadoutEditorStashItemsById.ContainsKey(itemId)
                    || LoadoutEditorEquipmentItemsById.ContainsKey(itemId));
        }

        internal static void RebuildLoadoutEditorItemIndexes()
        {
            LoadoutEditorEquipmentItemsById.Clear();
            LoadoutEditorStashItemsById.Clear();

            IndexLoadoutEditorItems(LoadoutEditorProfile?.Inventory?.Equipment, LoadoutEditorEquipmentItemsById);
            IndexLoadoutEditorItems(LoadoutEditorProfile?.Inventory?.Stash, LoadoutEditorStashItemsById);
        }

        internal static void ClearLoadoutEditorItemIndexes()
        {
            LoadoutEditorEquipmentItemsById.Clear();
            LoadoutEditorStashItemsById.Clear();
        }

        internal static bool IsLoadoutEditorPinLockInteraction(EItemInfoButton button)
        {
            return button == EItemInfoButton.SetPin
                || button == EItemInfoButton.SetLock
                || button == EItemInfoButton.SetUnPin
                || button == EItemInfoButton.SetUnLock;
        }

        internal static void CaptureLoadoutEditorOriginalPinLocks(Item root)
        {
            LoadoutEditorOriginalPinLockStates.Clear();
            foreach (Item item in EnumerateItemTree(root))
            {
                LoadoutEditorOriginalPinLockStates[item.Id.ToString()] = item.PinLockState;
            }
        }

        internal static void ApplyLoadoutEditorOriginalPinLocks(Item root)
        {
            if (LoadoutEditorOriginalPinLockStates.Count == 0)
            {
                return;
            }

            foreach (Item item in EnumerateItemTree(root))
            {
                if (LoadoutEditorOriginalPinLockStates.TryGetValue(item.Id.ToString(), out EItemPinLockState state))
                {
                    item.PinLockState = state;
                }
            }
        }

        internal static void ClearLoadoutEditorOriginalPinLocks()
        {
            LoadoutEditorOriginalPinLockStates.Clear();
        }

        internal static bool ShouldBlockLoadoutEditorContainerOpen(Item item)
        {
            return item is CompoundItem
                && TryFindLoadoutEditorLockedItemInPath(item, out _);
        }

        internal static bool TryFindLoadoutEditorLockedItemInPath(Item item, out Item lockedItem)
        {
            lockedItem = null;
            if (item == null || LoadoutEditorOverlayRoot == null || !IsLoadoutEditorItem(item))
            {
                return false;
            }

            if (IsLoadoutEditorLockedItem(item))
            {
                lockedItem = item;
                return true;
            }

            foreach (Item parent in item.GetAllParentItems())
            {
                if (parent == null)
                {
                    continue;
                }

                if (IsLoadoutEditorLockedItem(parent))
                {
                    lockedItem = parent;
                    return true;
                }
            }

            return false;
        }

        internal static bool TryFindLoadoutEditorLockedItemInAddress(ItemAddress address, out Item lockedItem)
        {
            lockedItem = null;
            if (address == null || LoadoutEditorOverlayRoot == null)
            {
                return false;
            }

            foreach (Item parent in address.GetAllParentItems())
            {
                if (parent == null || !IsLoadoutEditorItem(parent))
                {
                    continue;
                }

                if (IsLoadoutEditorLockedItem(parent))
                {
                    lockedItem = parent;
                    return true;
                }
            }

            return false;
        }

        private static bool IsLoadoutEditorLockedItem(Item item)
        {
            if (item == null)
            {
                return false;
            }

            return item.PinLockState == EItemPinLockState.Locked
                || (LoadoutEditorOriginalPinLockStates.TryGetValue(item.Id.ToString(), out EItemPinLockState originalState)
                    && originalState == EItemPinLockState.Locked);
        }

        private static bool IsItemInLoadoutEditorRoot(Item item, Item root)
        {
            if (item == null || root == null || LoadoutEditorOverlayRoot == null)
            {
                return false;
            }

            if (ReferenceEquals(item, root) || string.Equals(item.Id, root.Id, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            foreach (Item parent in item.GetAllParentItems(false))
            {
                if (parent == null)
                {
                    continue;
                }

                if (ReferenceEquals(parent, root) || string.Equals(parent.Id, root.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetIndexedLoadoutEditorItem(
            string itemId,
            Dictionary<string, Item> itemsById,
            Item root,
            out Item item)
        {
            item = null;
            if (string.IsNullOrWhiteSpace(itemId) || itemsById == null || root == null || LoadoutEditorOverlayRoot == null)
            {
                return false;
            }

            if (!itemsById.TryGetValue(itemId, out Item candidate) || candidate == null)
            {
                return false;
            }

            if (!IsItemInLoadoutEditorRoot(candidate, root))
            {
                return false;
            }

            item = candidate;
            return true;
        }

        private static void IndexLoadoutEditorItems(Item root, Dictionary<string, Item> destination)
        {
            if (root == null || destination == null)
            {
                return;
            }

            foreach (Item item in EnumerateLoadoutEditorItemTree(root))
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Id))
                {
                    continue;
                }

                destination[item.Id] = item;
            }
        }

        private static IEnumerable<Item> EnumerateItemTree(Item root)
        {
            return EnumerateLoadoutEditorItemTree(root);
        }

        private static IEnumerable<Item> EnumerateLoadoutEditorItemTree(Item root)
        {
            if (root == null)
            {
                yield break;
            }

            HashSet<string> seenIds = new HashSet<string>(StringComparer.Ordinal);
            Stack<Item> pendingItems = new Stack<Item>();
            pendingItems.Push(root);

            while (pendingItems.Count > 0)
            {
                Item current = pendingItems.Pop();
                if (current == null || !seenIds.Add(current.Id))
                {
                    continue;
                }

                yield return current;

                if (current is EFT.InventoryLogic.ContainerCollection collection)
                {
                    foreach (Item item in collection.GetAllItemsFromCollection())
                    {
                        if (item != null)
                        {
                            pendingItems.Push(item);
                        }
                    }
                }

                foreach (RepairableComponent repairable in current.GetItemComponentsInChildren<RepairableComponent>(true))
                {
                    if (repairable?.Item != null)
                    {
                        pendingItems.Push(repairable.Item);
                    }
                }

                if (!current.TryGetItemComponent<ArmorHolderComponent>(out ArmorHolderComponent armorHolder)
                    || armorHolder?.ArmorSlots == null)
                {
                    continue;
                }

                foreach (ArmorSlot armorSlot in armorHolder.ArmorSlots)
                {
                    if (armorSlot?.ContainedItem != null)
                    {
                        pendingItems.Push(armorSlot.ContainedItem);
                    }
                }
            }
        }

        private static void MarkSquadRosterDirty(string accountId = null)
        {
            if (!string.IsNullOrWhiteSpace(accountId))
            {
                Components.SquadControlMenuUi.RequestRosterTileRefreshOnNextInject(accountId);
                return;
            }

            Components.SquadControlMenuUi.RequestRosterRefreshOnNextInject();
        }

        internal static bool HandleProfileEscape(OtherPlayerProfileScreen screen)
        {
            if (screen != ActiveProfileScreen) return false;
            if (LoadoutRequestPending || InsurancePurchaseBusy || HealthPaymentBusy || LoadoutEditorBusy) return true;
            if (ProfileRecoveryOverlayRoot != null) CloseProfileRecoveryOverlay();
            else if (RenameOverlayRoot != null) CloseRenameOverlay();
            else if (ProficiencyOverlayRoot != null) CloseProficiencyOverlay();
            else if (LoadoutEditorOverlayRoot != null) CloseLoadoutEditorOverlay();
            else return false;
            return true;
        }

        internal static void PrepareReturnOverride(Action callback)
        {
            PendingBackOverrideAction = callback;
        }

        internal static void ClearPendingReturnOverride()
        {
            PendingBackOverrideAction = null;
        }

        internal static void PreparePendingRecruitProfileView(string accountId)
        {
            PendingRecruitProfileAccountId = string.IsNullOrWhiteSpace(accountId) ? null : accountId;
        }

        internal static void ClearPendingRecruitProfileView(string accountId = null)
        {
            if (string.IsNullOrWhiteSpace(accountId)
                || string.Equals(PendingRecruitProfileAccountId, accountId, StringComparison.Ordinal))
            {
                PendingRecruitProfileAccountId = null;
            }
        }

        private static bool ConsumePendingRecruitProfileView(string accountId)
        {
            if (string.IsNullOrWhiteSpace(accountId)
                || !string.Equals(PendingRecruitProfileAccountId, accountId, StringComparison.Ordinal))
            {
                return false;
            }

            PendingRecruitProfileAccountId = null;
            return true;
        }

        internal static void RestoreMenuTaskBarForReturnOverride()
        {
            CanvasGroup taskBar = LockedProfileTaskBar;
            LockedProfileTaskBar = null;
            if (taskBar == null) return;

            taskBar.alpha = ProfileTaskBarOriginalAlpha;
            taskBar.interactable = ProfileTaskBarWasInteractable;
            taskBar.blocksRaycasts = ProfileTaskBarBlockedRaycasts;
        }

        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(OtherPlayerProfileScreen),
                "Show",
                new Type[] { typeof(ResultProfile), typeof(InventoryController), typeof(EItemViewType), typeof(EFT.IEftSession), typeof(bool) });
        }

        [PatchPostfix]
        private static void PatchPostfix(OtherPlayerProfileScreen __instance, ResultProfile profile, InventoryController inventoryController, EItemViewType viewType, EFT.IEftSession session)
        {
            bool returningToSquad = PendingBackOverrideAction != null;
            if (returningToSquad) pitFireTeam.Log.LogInfo("[UI] Profile screen shown with a return action.");
            ConfigureBackOverride(__instance);
            TeammateEquipmentBuildsScreenFlow.FinishReturnIfMatches(__instance, profile?.AccountId);
            if (returningToSquad) pitFireTeam.Log.LogInfo("[UI] Profile return navigation prepared.");
            ApplyProfileScaleCompensation(__instance);

            InventoryPlayerModelWithStatsWindow playerModelWindow =
                PlayerModelWindowField?.GetValue(__instance) as InventoryPlayerModelWithStatsWindow;
            if (playerModelWindow == null)
            {
                return;
            }

            RestoreProfileRightSideContent(__instance);
            ClearProfileDropdowns();
            ResetTeammateProfileUi(playerModelWindow);

            if (session?.Profile != null
                && session.Profile.AccountId == profile.AccountId)
            {
                RestoreStockHideoutButtonPanel();
                return;
            }

            RestoreStockHideoutButtonPanel();

            if (TeammateHiringPreview.TryShow(__instance, profile, inventoryController, session))
            {
                HideStockHideoutButtonPanel(__instance._hideoutButton);
                return;
            }

            if (ConsumePendingRecruitProfileView(profile.AccountId))
            {
                HideStockHideoutButtonPanel(__instance._hideoutButton);
                HideProfileActions(__instance);
                ClearProfileRightSideContent(__instance);
                DisplaySkillsPanel(__instance, profile, session);
                return;
            }

            FriendlyTeammateProfileOptions options = TryLoadProfileOptions(profile.AccountId);
            if (options == null)
            {
                return;
            }
            // Shared teammate presentation must run before the Proficiency-only layout returns.
            HideStockHideoutButtonPanel(__instance._hideoutButton);
            if (options.HideRaidStats)
                HideProfileElement((ShortStatsPanelField?.GetValue(playerModelWindow) as Component)?.gameObject);

            if (options.Loadouts == null || options.Loadouts.Count == 0)
            {
                pitFireTeam.Log.LogWarning($"[UI] Teammate profile patch aborted: no loadout options returned for '{profile.AccountId}'.");
                return;
            }

            if (!TryGetClothingPanel(__instance, playerModelWindow, out RectTransform clothingPanel, out InventoryClothingSelectionPanel clothingSelectionPanel, out _))
            {
                pitFireTeam.Log.LogWarning("[UI] Teammate profile patch aborted: clothing panel not found on profile screen.");
                return;
            }

            Modules.Logger.LogInfo($"[UI] Applying teammate profile customization UI for '{profile.AccountId}'.");
            ViewedProfile = profile;
            ActiveProfileScreen = __instance;
            ActiveProfileInventoryController = inventoryController;
            RememberActiveBackendInventoryController(session, inventoryController);
            ActiveProfileSession = session;
            ActiveProfilePlayerModelWindow = playerModelWindow;
            if (options.ProficiencyOnly)
            {
                HideProfileActions(__instance);
                ClearProfileRightSideContent(__instance);
                if (options.HideSkills) ClearSkillsPanel();
                clothingPanel.gameObject.SetActive(false);
                RectTransform footer = CreateProfileControlsFooter(__instance, playerModelWindow, 1);
                if (footer != null)
                {
                    LoadoutSelector = footer;
                    RectTransform proficiencyRow = CreateProfileControlRow(footer, "pitFireTeam_ProficiencyButtonRow", 0);
                    CreateProficiencyButton(__instance, proficiencyRow.Find("Upper") as RectTransform, profile, options);
                }
                if (!options.HideSkills) DisplaySkillsPanel(__instance, profile, session, options.VisibleSkills);
                DisplayHealthPreview(__instance, profile, session);
                return;
            }
            playerModelWindow.OnCustomizationChanged -= PlayerModelWithStatsWindow_OnCustomizationChanged;
            playerModelWindow.OnCustomizationChanged += PlayerModelWithStatsWindow_OnCustomizationChanged;

            HideProfileActions(__instance);
            ClearProfileRightSideContent(__instance);
            ConfigureNicknameRenameUi(playerModelWindow);
            MoveFactionBadgeForFollowerProfile(__instance, playerModelWindow);

            clothingPanel.gameObject.SetActive(true);
            DisplayClothingOptions(profile.PlayerVisualRepresentation, playerModelWindow, inventoryController, clothingSelectionPanel,
                options, session.Profile.Info.GameVersion);

            ActiveTeammateLoadoutId = DefaultLoadoutId;
            ActiveTeammateLoadoutName = DefaultLoadoutName;
            try
            {
                RectTransform footer = CreateProfileControlsFooter(__instance, playerModelWindow, 3);
                if (footer != null)
                {
                    LoadoutSelector = footer;
                    RectTransform controlsRow = CreateProfileControlRow(footer, "pitFireTeam_LoadoutSelector", 0);
                    CreateProficiencyButton(__instance, controlsRow.Find("Upper") as RectTransform, profile, options);
                    DisplayTacticOptions(controlsRow, profile, inventoryController, playerModelWindow, options);
                    CreateEditLoadoutButton(__instance, footer, profile);
                    CreateEditNameButton(__instance, footer, profile);
                }
                PositionProfileClothing(playerModelWindow, clothingSelectionPanel);
                if (!DisplaySkillsPanel(__instance, profile, session)) RestoreProfileRightSideContent(__instance);
                DisplayHealthPreview(__instance, profile, session);
                ShowProfileRecoveryOverlay(__instance, options.RecoveryNotice);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("[UI] Failed to apply teammate profile elements.");
                Modules.Logger.LogError(ex);
            }
        }

        private static bool IsMarksmanTactic(string tactic)
        {
            return string.Equals(tactic, "marksman", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(tactic, "SAINShooter", StringComparison.OrdinalIgnoreCase);
        }

        private static void SetProficiencyAggressionForTactic(string tactic)
        {
            ActiveProfileTactic = tactic;
            ActiveProfileAggression = IsMarksmanTactic(tactic) ? 30f : 50f;
            if (ProficiencyAggressionSlider != null)
            {
                ProficiencyAggressionSlider.UpdateValue(ActiveProfileAggression, false, 0f, 100f);
            }
        }

        private static void CreateAggressionRowContent(RectTransform rowRoot, ResultProfile profile, float aggressionValue, bool interactable)
        {
            if (rowRoot == null || profile == null)
            {
                return;
            }

            CanvasGroup rowCanvasGroup = rowRoot.GetComponent<CanvasGroup>() ?? rowRoot.gameObject.AddComponent<CanvasGroup>();
            rowCanvasGroup.alpha = 1f;

            CustomTextMeshProUGUI label = CreateAggressionLabel(
                "pitFireTeam_AggressionLabel",
                rowRoot,
                GetSocialUiText("ProfileAggression"),
                new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f),
                new Vector2(0f, 0.5f),
                new Vector2(44f, 0f),
                new Vector2(190f, 28f),
                18f,
                TextAlignmentOptions.MidlineLeft);

            NumberSlider slider = CreateProficiencySlider(rowRoot);
            if (slider == null)
            {
                return;
            }

            ProficiencyAggressionSlider = slider;

            slider.Show(0f, 100f, "0");
            slider.UpdateValue(Mathf.Round(aggressionValue), false, 0f, 100f);

            Slider stockSlider = slider._slider;
            TMP_InputField valueInput = slider._valueInput;
            ConfigureSliderValueInputChrome(valueInput);
            AddProficiencyPercentLabel(valueInput);
            if (stockSlider != null)
            {
                stockSlider.interactable = interactable;
            }

            slider.enabled = interactable;

            if (valueInput != null)
            {
                valueInput.readOnly = !interactable;
                valueInput.interactable = interactable;
            }
            if (!interactable)
            {
                Color disabledColor = new Color(0.62f, 0.62f, 0.62f, 1f);
                if (label != null)
                {
                    label.color = disabledColor;
                }
            }

            slider.Bind(value =>
            {
                int roundedValue = Mathf.RoundToInt(value);
                ActiveProfileAggression = roundedValue;
                if (interactable)
                {
                    ScheduleAggressionPersist(profile.AccountId, roundedValue);
                }
            });
        }

        private static CustomTextMeshProUGUI CreateAggressionLabel(
            string name,
            RectTransform parent,
            string text,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 pivot,
            Vector2 anchoredPosition,
            Vector2 size,
            float fontSize,
            TextAlignmentOptions alignment)
        {
            GameObject labelObject = new GameObject(name, Il2CppType.Of<RectTransform>(), Il2CppType.Of<CustomTextMeshProUGUI>());
            labelObject.transform.SetParent(parent, false);

            RectTransform rect = labelObject.GetComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.pivot = pivot;
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;
            rect.localScale = Vector3.one;

            CustomTextMeshProUGUI label = labelObject.GetComponent<CustomTextMeshProUGUI>();
            label.text = text;
            label.fontSize = fontSize;
            label.alignment = alignment;
            label.color = new Color(0.87f, 0.87f, 0.84f, 1f);
            label.raycastTarget = false;
            return label;
        }

        private static SettingsScreen ResolveSettingsScreenTemplate()
        {
            return Resources.FindObjectsOfTypeAll<SettingsScreen>()
                .FirstOrDefault(screen =>
                    screen != null &&
                    SettingsScreenGameTabField?.GetValue(screen) is GameSettingsTab);
        }

        private static GameSettingsTab ResolveGameSettingsTabTemplate()
        {
            SettingsScreen settingsScreen = ResolveSettingsScreenTemplate();
            // Reading an instance property with a null target throws TargetException, and
            // EFT 5.0 creates the settings screen lazily.
            if (settingsScreen == null) return null;

            return SettingsScreenGameTabField?.GetValue(settingsScreen) as GameSettingsTab;
        }

        private static void ConfigureSliderValueInputChrome(TMP_InputField valueInput)
        {
            if (valueInput == null)
            {
                return;
            }

            Image background = valueInput.GetComponent<Image>();
            if (background != null)
            {
                background.color = Color.clear;
                background.raycastTarget = true;
                valueInput.targetGraphic = background;
            }

            ColorBlock colors = valueInput.colors;
            colors.normalColor = Color.clear;
            colors.highlightedColor = Color.clear;
            colors.pressedColor = Color.clear;
            colors.selectedColor = Color.clear;
            colors.disabledColor = Color.clear;
            valueInput.colors = colors;
        }

        private static void AddProficiencyPercentLabel(TMP_InputField input)
        {
            if (input?.transform is not RectTransform parent || parent.Find("pitFireTeam_Percent") != null) return;
            var label = CreateAggressionLabel("pitFireTeam_Percent", parent, "%",
                new Vector2(1f, .5f), new Vector2(1f, .5f), new Vector2(0f, .5f),
                new Vector2(4f, 0f), new Vector2(22f, 28f), 18f, TextAlignmentOptions.MidlineLeft);
            label.raycastTarget = false;
        }

        private static void ScheduleAggressionPersist(string accountId, int aggression)
        {
            StopPendingAggressionPersist();

            if (string.IsNullOrWhiteSpace(accountId) || pitFireTeam.Instance == null)
            {
                return;
            }

            int revision = ++PendingAggressionPersistRevision;
            PendingAggressionPersistCoroutine = pitFireTeam.Instance.StartCoroutine(
                PersistAggressionDelayed(accountId, aggression, revision));
        }

        internal static void StopPendingAggressionPersist()
        {
            if (PendingAggressionPersistCoroutine != null && pitFireTeam.Instance != null)
            {
                pitFireTeam.Instance.StopCoroutine(PendingAggressionPersistCoroutine);
            }

            PendingAggressionPersistCoroutine = null;
        }

        private static System.Collections.IEnumerator PersistAggressionDelayed(string accountId, int aggression, int revision)
        {
            yield return new WaitForSecondsRealtime(0.35f);

            if (revision != PendingAggressionPersistRevision)
            {
                yield break;
            }

            PendingAggressionPersistCoroutine = null;

            try
            {
                string responseJson = RequestHandler.PostJson(AggressionRoute, SerializeBody(new FriendlyTeammateAggressionRequest
                {
                    aid = accountId,
                    aggression = aggression
                }));
                EnsureBodySuccess(responseJson);
                MarkSquadRosterDirty(accountId);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("[UI] Failed to persist teammate aggression change.");
                Modules.Logger.LogError(ex);
            }
        }

        private static bool IsDefaultTacticSelection(string tactic)
        {
            return string.IsNullOrWhiteSpace(tactic)
                || string.Equals(tactic, "default", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tactic, "rifleman", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tactic, "balanced", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetTacticDisplayName(string tactic)
        {
            if (string.IsNullOrWhiteSpace(tactic))
            {
                return GetSocialUiText("ProfileTactic");
            }

            if (IsDefaultTacticSelection(tactic))
            {
                return GetSocialUiText("ProfileTactic");
            }

            if (string.Equals(tactic, "SAINShooter", StringComparison.OrdinalIgnoreCase))
                return GetSocialUiText("ProfileTacticSAINShooter");

            if (string.Equals(tactic, "SainMan", StringComparison.OrdinalIgnoreCase))
            {
                return GetSocialUiText("ProfileTacticSainMan");
            }

            if (string.Equals(tactic, "marksman", StringComparison.OrdinalIgnoreCase))
            {
                return GetSocialUiText("ProfileTacticMarksman");
            }

            if (string.Equals(tactic, "protector", StringComparison.OrdinalIgnoreCase))
            {
                return GetSocialUiText("ProfileTacticProtector");
            }

            return tactic;
        }

        private static void CreateEditLoadoutButton(OtherPlayerProfileScreen screen, RectTransform footer, ResultProfile profile)
        {
            if (EditLoadoutButtonRoot != null) GameObject.Destroy(EditLoadoutButtonRoot.gameObject);

            RectTransform row = CreateProfileControlRow(footer, "pitFireTeam_EquipmentButtons", 1);
            EditLoadoutButtonRoot = row;
            CreateProfileRowButton(screen, row.Find("Upper") as RectTransform,
                "pitFireTeam_LoadoutDropdownEditButton", GetSocialUiText("EditLoadout"), () =>
                {
                    ActiveTeammateLoadoutId = DefaultLoadoutId;
                    ActiveTeammateLoadoutName = DefaultLoadoutName;
                    ShowLoadoutEditorOverlay(screen, profile);
                });
            EditLoadoutButton = CreateProfileRowButton(screen, row.Find("Lower") as RectTransform,
                "pitFireTeam_EditLoadoutButton", GetSocialUiText("BuyGearLoadout"), () =>
                    TeammateEquipmentBuildsScreenFlow.Open(profile, session: ActiveProfileSession, inventoryController: ActiveProfileInventoryController));
        }

        internal static OfflineHealthController CreateProfileHealthController(Profile snapshot)
        {
            var inventory = new InventoryController(snapshot, false);
            return new OfflineHealthController(snapshot.Health, inventory, snapshot.Skills, false);
        }

        private static void ApplyProfileScaleCompensation(OtherPlayerProfileScreen screen)
        {
            if (screen == null)
            {
                return;
            }

            float compensation = ResolveUiScaleCompensation(screen);
            DefaultUIButton backButton = BackButtonField?.GetValue(screen) as DefaultUIButton;
            ApplyProfileScaleCompensation(backButton?.transform as RectTransform, compensation);
            ApplyProfileScaleCompensation(screen.transform.Find("Background") as RectTransform, compensation);
        }

        private static void ApplyProfileScaleCompensation(RectTransform rect, float compensation)
        {
            if (rect == null)
            {
                return;
            }

            if (!ProfileScaleOriginalPositions.TryGetValue(rect, out Vector2 originalPosition))
            {
                originalPosition = rect.anchoredPosition;
                ProfileScaleOriginalPositions[rect] = originalPosition;
            }

            rect.anchoredPosition = new Vector2(originalPosition.x, originalPosition.y * compensation);
        }

        private static float ResolveUiScaleCompensation(Component reference)
        {
            Canvas canvas = reference != null ? reference.GetComponentInParent<Canvas>() : null;
            CanvasScaler scaler = canvas != null ? canvas.GetComponent<CanvasScaler>() : null;
            if (scaler == null || scaler.scaleFactor <= 0.001f || EFT.UI.UICanvasScalerController._scaleFactor <= 0.001f)
            {
                return 1f;
            }

            return Mathf.Clamp(EFT.UI.UICanvasScalerController._scaleFactor / scaler.scaleFactor, 0.5f, 2f);
        }

        private static void ConfigureBackOverride(OtherPlayerProfileScreen screen)
        {
            if (screen == null)
            {
                PendingBackOverrideAction = null;
                ActiveBackOverrideAction = null;
                return;
            }

            Action callback = PendingBackOverrideAction;
            PendingBackOverrideAction = null;
            ActiveBackOverrideAction = callback;

            if (callback == null)
            {
                return;
            }

            DisableMenuTaskBarForReturnOverride();
        }

        internal static void DisableMenuTaskBarForReturnOverride()
        {
            if (LockedProfileTaskBar != null || !MonoBehaviourSingleton<PreloaderUI>.Instantiated) return;

            MenuTaskBar taskBar = MonoBehaviourSingleton<PreloaderUI>.Instance?.MenuTaskBar;
            if (taskBar == null || !taskBar.gameObject.activeSelf) return;

            CanvasGroup canvasGroup = taskBar.CanvasGroup;
            if (canvasGroup == null) return;

            ProfileTaskBarOriginalAlpha = canvasGroup.alpha;
            ProfileTaskBarWasInteractable = canvasGroup.interactable;
            ProfileTaskBarBlockedRaycasts = canvasGroup.blocksRaycasts;
            LockedProfileTaskBar = canvasGroup;
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
            canvasGroup.alpha = ProfileTaskBarOriginalAlpha * DisabledTaskBarOpacityMultiplier;
        }

        private static bool TryGetClothingPanel(
            OtherPlayerProfileScreen screen,
            InventoryPlayerModelWithStatsWindow playerModelWindow,
            out RectTransform clothingPanel,
            out InventoryClothingSelectionPanel clothingSelectionPanel,
            out Transform parent)
        {
            clothingPanel = null;
            clothingSelectionPanel = null;
            parent = null;

            clothingSelectionPanel = ClothingPanelField?.GetValue(playerModelWindow) as InventoryClothingSelectionPanel;
            if (clothingSelectionPanel == null)
            {
                Transform playerModelTransform = playerModelWindow.transform;
                Transform hierarchyPanel = playerModelTransform.Find("ClothingPanel")
                    ?? playerModelTransform.Find("PlayerModelWithStats/ClothingPanel")
                    ?? screen?.transform.Find("PlayerModelWithStats/ClothingPanel")
                    ?? screen?.transform.Find("ClothingPanel");

                if (hierarchyPanel == null)
                {
                    hierarchyPanel = FindChildRecursive(playerModelTransform, "ClothingPanel")
                        ?? FindChildRecursive(screen?.transform, "ClothingPanel");
                }

                clothingSelectionPanel = hierarchyPanel?.GetComponent<InventoryClothingSelectionPanel>();
            }

            clothingPanel = clothingSelectionPanel?.transform as RectTransform;
            parent = clothingPanel?.parent;
            return clothingPanel != null && clothingSelectionPanel != null && parent != null;
        }

        internal static void ClearActiveTeammateProfile()
        {
            System.Threading.Interlocked.Increment(ref ProfilePreviewGeneration);
            ViewedProfile = null;
            ActiveProfileScreen = null;
            ActiveProfileInventoryController = null;
            ActiveProfileSession = null;
            ActiveProfilePlayerModelWindow = null;
            ActiveTeammateLoadoutId = null;
            ActiveTeammateLoadoutName = null;
        }

        private static void ResetTeammateProfileUi(InventoryPlayerModelWithStatsWindow playerModelWindow)
        {
            RestoreProfileModelLayout();
            CloseHealthPreview();
            CloseLoadoutEditorInsurance();
            CloseProfileRecoveryOverlay();
            ResetProficiencyUi();
            playerModelWindow.OnCustomizationChanged -= PlayerModelWithStatsWindow_OnCustomizationChanged;
            ClearActiveTeammateProfile();
            RestoreFactionBadgePosition();

            if (LoadoutSelector != null)
            {
                GameObject.Destroy(LoadoutSelector.gameObject);
                LoadoutSelector = null;
            }

            if (EditLoadoutButtonRoot != null)
            {
                GameObject.Destroy(EditLoadoutButtonRoot.gameObject);
                EditLoadoutButtonRoot = null;
            }

            EditLoadoutButton = null;

            if (NicknameRenameButtonRoot != null)
            {
                GameObject.Destroy(NicknameRenameButtonRoot.gameObject);
                NicknameRenameButtonRoot = null;
            }

            NicknameRenameButton = null;

            if (TryGetClothingPanel(null, playerModelWindow, out RectTransform clothingPanel, out _, out _)
                && clothingPanel != null)
            {
                clothingPanel.gameObject.SetActive(false);
            }
        }

        private static void MoveFactionBadgeForFollowerProfile(OtherPlayerProfileScreen screen, InventoryPlayerModelWithStatsWindow playerModelWindow)
        {
            RectTransform iconsContainer = FindFactionBadgeIconsContainer(screen, playerModelWindow);
            if (iconsContainer == null)
            {
                return;
            }

            if (!ReferenceEquals(FactionBadgeIconsContainer, iconsContainer))
            {
                RestoreFactionBadgePosition();
                FactionBadgeIconsContainer = iconsContainer;
                OriginalFactionBadgeAnchoredPosition = iconsContainer.anchoredPosition;
            }

            if (OriginalFactionBadgeAnchoredPosition == null)
            {
                OriginalFactionBadgeAnchoredPosition = iconsContainer.anchoredPosition;
            }

            iconsContainer.anchoredPosition = OriginalFactionBadgeAnchoredPosition.Value + FactionBadgeFollowerOffset;
        }

        public static void RestoreFactionBadgePosition()
        {
            if (FactionBadgeIconsContainer != null && OriginalFactionBadgeAnchoredPosition != null)
            {
                FactionBadgeIconsContainer.anchoredPosition = OriginalFactionBadgeAnchoredPosition.Value;
            }

            FactionBadgeIconsContainer = null;
            OriginalFactionBadgeAnchoredPosition = null;
        }

        private static RectTransform FindFactionBadgeIconsContainer(OtherPlayerProfileScreen screen, InventoryPlayerModelWithStatsWindow playerModelWindow)
        {
            Transform iconsContainer = playerModelWindow?.transform.Find("CharacterPanel/PlayerModelView/IconsContainer")
                ?? screen?.transform.Find("PlayerModelWithStats/CharacterPanel/PlayerModelView/IconsContainer")
                ?? FindChildRecursive(playerModelWindow?.transform, "IconsContainer")
                ?? FindChildRecursive(screen?.transform, "IconsContainer");

            return iconsContainer as RectTransform;
        }

        private static Transform FindChildRecursive(Transform root, string childName)
        {
            if (root == null)
            {
                return null;
            }

            for (int index = 0; index < root.childCount; index++)
            {
                Transform child = root.GetChild(index);
                if (string.Equals(child.name, childName, StringComparison.Ordinal))
                {
                    return child;
                }

                Transform nested = FindChildRecursive(child, childName);
                if (nested != null)
                {
                    return nested;
                }
            }

            return null;
        }

        public static void PlayerModelWithStatsWindow_OnCustomizationChanged(dropDownItem suit)
        {
            if (ViewedProfile == null)
            {
                return;
            }

            try
            {
                string body = ViewedProfile.Customization[EBodyModelPart.Body];
                string feet = ViewedProfile.Customization[EBodyModelPart.Feet];
                string responseJson = RequestHandler.PostJson(SuitRoute, SerializeBody(new FriendlyTeammateSuitRequest
                {
                    aid = ViewedProfile.AccountId,
                    suit = new string[] { body, feet }
                }));
                EnsureBodySuccess(responseJson);
                MarkSquadRosterDirty(ViewedProfile?.AccountId);
            }
            catch (Exception ex)
            {
                Modules.Logger.LogError("[UI] Failed to persist teammate suit change.");
                Modules.Logger.LogError(ex);
            }
        }

    }

    internal class TeammateClothingTooltipEnterPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(InventoryCustomizationSelectorButton), nameof(InventoryCustomizationSelectorButton.OnPointerEnter));

        [PatchPrefix]
        private static bool PatchPrefix(InventoryCustomizationSelectorButton __instance) =>
            OtherPlayerProfileScreenPatch.PrepareTeammateClothingTooltip(__instance);
    }

    internal class TeammateClothingTooltipExitPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            AccessTools.Method(typeof(InventoryCustomizationSelectorButton), nameof(InventoryCustomizationSelectorButton.OnPointerExit));

        [PatchPrefix]
        private static bool PatchPrefix(InventoryCustomizationSelectorButton __instance) =>
            OtherPlayerProfileScreenPatch.PrepareTeammateClothingTooltip(__instance);
    }

    internal class OtherPlayerProfileScreenClosePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(OtherPlayerProfileScreen), "Close");
        }

        [PatchPostfix]
        private static void PatchPostfix(OtherPlayerProfileScreen __instance)
        {
            TeammateHiringPreview.RestoreScreen(__instance);
            OtherPlayerProfileScreenPatch.CloseHealthPreview();
            Action callback = OtherPlayerProfileScreenPatch.ActiveBackOverrideAction;
            OtherPlayerProfileScreenPatch.ActiveBackOverrideAction = null;
            OtherPlayerProfileScreenPatch.PendingBackOverrideAction = null;
            bool transitioningToBuildsScreen = TeammateEquipmentBuildsScreenFlow.ConsumeProfileTransition(callback);
            if (!transitioningToBuildsScreen)
            {
                TeammateEquipmentBuildsScreenFlow.ClearIfNotOpeningOrReturning();
                OtherPlayerProfileScreenPatch.RestoreMenuTaskBarForReturnOverride();
            }

            InventoryPlayerModelWithStatsWindow playerModelWindow =
                __instance._playerModelWithStatsWindow;
            if (playerModelWindow != null)
            {
                playerModelWindow.OnCustomizationChanged -= OtherPlayerProfileScreenPatch.PlayerModelWithStatsWindow_OnCustomizationChanged;
            }

            OtherPlayerProfileScreenPatch.CloseLoadoutEditorOverlay();
            OtherPlayerProfileScreenPatch.ClearActiveTeammateProfile();
            OtherPlayerProfileScreenPatch.ClearPendingRecruitProfileView();
            OtherPlayerProfileScreenPatch.StopPendingAggressionPersist();
            OtherPlayerProfileScreenPatch.ResetProficiencyUi();
            OtherPlayerProfileScreenPatch.CloseRenameOverlay();
            OtherPlayerProfileScreenPatch.RestoreFactionBadgePosition();

            if (OtherPlayerProfileScreenPatch.OriginalNicknameLabel != null)
            {
                if (OtherPlayerProfileScreenPatch.OriginalNicknameAnchoredPosition != null
                    && OtherPlayerProfileScreenPatch.OriginalNicknameLabel.transform is RectTransform labelRect)
                {
                    labelRect.anchoredPosition = OtherPlayerProfileScreenPatch.OriginalNicknameAnchoredPosition.Value;
                }

                OtherPlayerProfileScreenPatch.OriginalNicknameLabel = null;
                OtherPlayerProfileScreenPatch.OriginalNicknameAnchoredPosition = null;
            }

            if (OtherPlayerProfileScreenPatch.NicknameRenameButton != null)
            {
                if (OtherPlayerProfileScreenPatch.NicknameRenameButton.name == "pitFireTeam_NicknameRenameButton")
                {
                    if (OtherPlayerProfileScreenPatch.NicknameRenameButtonRoot != null)
                    {
                        GameObject.Destroy(OtherPlayerProfileScreenPatch.NicknameRenameButtonRoot.gameObject);
                    }
                    else
                    {
                        GameObject.Destroy(OtherPlayerProfileScreenPatch.NicknameRenameButton.gameObject);
                    }
                }

                OtherPlayerProfileScreenPatch.NicknameRenameButtonRoot = null;
                OtherPlayerProfileScreenPatch.NicknameRenameButton = null;
            }

            if (OtherPlayerProfileScreenPatch.EditLoadoutButton != null)
            {
                GameObject.Destroy(OtherPlayerProfileScreenPatch.EditLoadoutButton.gameObject);
                OtherPlayerProfileScreenPatch.EditLoadoutButton = null;
            }

            OtherPlayerProfileScreenPatch.ClearProfileDropdowns();
            OtherPlayerProfileScreenPatch.RestoreProfileModelLayout();
            OtherPlayerProfileScreenPatch.RestoreStockHideoutButtonPanel();
            OtherPlayerProfileScreenPatch.RestoreProfileRightSideContent(__instance);

            if (OtherPlayerProfileScreenPatch.LoadoutSelector != null)
            {
                GameObject.Destroy(OtherPlayerProfileScreenPatch.LoadoutSelector.gameObject);
                OtherPlayerProfileScreenPatch.LoadoutSelector = null;
            }

            if (OtherPlayerProfileScreenPatch.EditLoadoutButtonRoot != null)
            {
                GameObject.Destroy(OtherPlayerProfileScreenPatch.EditLoadoutButtonRoot.gameObject);
                OtherPlayerProfileScreenPatch.EditLoadoutButtonRoot = null;
            }

            OtherPlayerProfileScreenPatch.ClearSkillsPanel();

            if (transitioningToBuildsScreen || callback == null)
            {
                return;
            }

            if (pitFireTeam.Instance == null)
            {
                callback();
                return;
            }

            pitFireTeam.Instance.StartCoroutine(InvokeBackOverrideNextFrame(callback));
        }

        private static System.Collections.IEnumerator InvokeBackOverrideNextFrame(Action callback)
        {
            yield return null;
            callback?.Invoke();
        }
    }
}
