using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using WindingTale.Core.Common;
using WindingTale.Core.Definitions;
using WindingTale.Core.Files;
using WindingTale.Core.Objects;
using WindingTale.UI.Dialogs;
using WindingTale.UI.Utils;
using WindingTale.UI.Audio;

/// <summary>
/// A single shop, reached from the village by walking the cursor onto its spot and
/// pressing space. The village pulls its camera in on that spot and hands the shop over
/// on black (VillageScene.EnterShopRoutine), so the shop opens by fading its picture up
/// out of that black, and closes the same way: on Esc it fades back to black and hands
/// the village back, which pulls its camera back out to where it started.
///
/// Which shop this is comes in as an index -- the village spot the cursor entered on --
/// and picks the picture to show. The party is carried through untouched so the village
/// has it again on the way back.
///
/// What the player does inside a shop runs through a stack of dialogs. The home dialog
/// (greeting + action buttons) is pushed on entry and sits at the bottom; each action
/// that needs more -- the bar's Save and Load -- pushes a dialog over it, and backing out
/// pops back down. Only the top dialog is active, so only it takes input; the ones beneath
/// are hidden until they surface again. See PushDialog / PopDialog.
/// </summary>
public class ShoppingScene : MonoBehaviour
{
    /// <summary>The GlobalVariables key the village hands the entered spot's index over on.</summary>
    public const string ShopIndexVariableName = "ShopIndex";

    /// <summary>The GlobalVariables key the party is carried through on, the village's own key.</summary>
    public const string RecordVariableName = "GameRecord";

    /// <summary>The CommonStrings "Message-57" line shown after a save: "记录存储完毕！".</summary>
    private const int SaveDoneMessageId = 57;

    /// <summary>The CommonStrings "Confirm-52" line shown before a load: "确定要读取游戏吗？".</summary>
    private const int LoadConfirmId = 52;

    /// <summary>
    /// Asked before a save is written over an occupied slot. Kept as a literal, drawn in the
    /// dynamic record font, because the baked message atlases carry no 覆, 盖 or 档.
    /// </summary>
    private const string OverwriteConfirmText = "是否要覆盖存档？";

    /// <summary>
    /// Asked before the bar's Quit leaves for the title screen. No confirm string carries it,
    /// so it is a literal drawn in the record font, like OverwriteConfirmText.
    /// </summary>
    private const string QuitConfirmText = "确认退出吗？";

    /// <summary>CommonStrings "Message-63" shown when the purse cannot cover an item: "钱不够！".</summary>
    private const int NotEnoughMoneyMessageId = 63;

    /// <summary>CommonStrings "Message-62" shown when a creature's pack is full: "{名字}带不动了！".</summary>
    private const int ItemsFullMessageId = 62;

    /// <summary>CommonStrings "Message-58" that opens the Give flow: "谁的东西呢？" (whose item?).</summary>
    private const int GiveFromMessageId = 58;

    /// <summary>CommonStrings "Message-59" asked before picking the recipient: "要给谁呢？" (give to whom?).</summary>
    private const int GiveToMessageId = 59;

    /// <summary>CommonStrings "Confirm-54" asked before a buy: "这个{名字}，#{价格}元，要不要啊？".</summary>
    private const int BuyConfirmId = 54;

    /// <summary>Chapter 27's item shop stocks the Sky Key (item 814) while the party lacks one.</summary>
    private const int SkyKeyChapterId = 27;
    private const int SkyKeyItemId = 814;

    /// <summary>CommonStrings "Confirm-55" asked before a sale: "这个{名字}，#{价格}元，卖不卖啊？".</summary>
    private const int SellConfirmId = 55;

    /// <summary>The line under the sold item in the sold flourish. No message string carries it.</summary>
    private const string SoldBannerText = "卖出成功！";

    /// <summary>CommonStrings "Confirm-56" asked after buying an equippable item: "要装备上去吗？".</summary>
    private const int EquipConfirmId = 56;

    /// <summary>CommonStrings "Confirm-57" asked before a revive: "复活{名字}，#需要{价格}元，确定要复活吗？".</summary>
    private const int ReviveConfirmId = 57;

    /// <summary>CommonStrings "Message-60" shown when nobody has fallen: "队员中没有需要复活的！".</summary>
    private const int NoOneToReviveMessageId = 60;

    /// <summary>CommonStrings "Message-61" shown when nobody can change career: "队员中没有可以转职的！".</summary>
    private const int NoOneToTransferMessageId = 61;

    /// <summary>CommonStrings "Confirm-58" asked before a transfer: "{名字}转职为{职业}，#需要{价格}元，确定要转职吗？".</summary>
    private const int TransferConfirmId = 58;

    /// <summary>Shown once a transfer is done. No message string carries it.</summary>
    private const string TransferDoneText = "转职成功！";

    /// <summary>What the church charges for a career change -- the original's transferFee.</summary>
    private const int TransferFee = 300;

    /// <summary>What a special career change costs: one that needs an item (2xx / 3xx).</summary>
    private const int SpecialTransferFee = 500;

    /// <summary>The level a party member has to reach before the church will change their career.</summary>
    private const int TransferMinLevel = 20;

    /// <summary>The level a party member starts again from in their new career, as in the original.</summary>
    private const int TransferStartLevel = 1;

    /// <summary>
    /// What the church charges to bring a party member back, per level of that member. The
    /// original's price table did not survive into the data files, so this is the game's own
    /// number: it is the one place the revive price is decided, and the only thing to change
    /// to retune it. Read against the item prices in Data/Item.txt (a herb 10, a potion 80,
    /// a good weapon 1000) it puts a fallen veteran at a real but payable loss.
    /// </summary>
    private const int RevivePricePerLevel = 100;

    /// <summary>How long the bought-item flourish holds before the shop carries on, in seconds.</summary>
    private const float BoughtAnimationSeconds = 2f;

    /// <summary>How many shop pictures exist to be shown, VillageShop-01-1 up to this.</summary>
    private const int ShopPictureCount = 5;

    /// <summary>Time the shop takes to fade its picture up, and back down on the way out.</summary>
    public float fadeDuration = 0.3f;

    /// <summary>
    /// The home dialog prefab (greeting + four action buttons). Assigned in the inspector;
    /// instantiated once on entry and handed the shop kind so it picks its own greeting and
    /// buttons. See ShoppingHomeDialog.
    /// </summary>
    public GameObject shoppingHomeDialogPrefab = null;

    /// <summary>
    /// The save / load slot picker, pushed over the home dialog when the player chooses
    /// Save or Load at the bar. See ShoppingRecordDialog.
    /// </summary>
    public GameObject shoppingRecordDialogPrefab = null;

    /// <summary>
    /// The party creature picker, pushed over the home dialog when the player chooses Sell.
    /// See ShoppingCreaturesDialog.
    /// </summary>
    public GameObject shoppingCreaturesDialogPrefab = null;

    /// <summary>
    /// The item picker (Buy), pushed over the home dialog when the player chooses one of the
    /// Buy actions at an item / armor / secret shop. See ShoppingItemsDialog.
    /// </summary>
    public GameObject shoppingItemsDialogPrefab = null;

    /// <summary>The one-line notice shown after a save. See ShoppingMessageDialog.</summary>
    public GameObject shoppingMessageDialogPrefab = null;

    /// <summary>The yes / no question shown before a load. See ShoppingConfirmDialog.</summary>
    public GameObject shoppingConfirmDialogPrefab = null;

    private GameRecord record = null;

    /// <summary>
    /// The purse read-out ("$00000000"), a persistent HUD placed in the scene as an inactive
    /// root. Not on the dialog stack: it stays up while the pickers come and go, shown once the
    /// shop has faded up and hidden again on the way out. Left unset it is found by name at
    /// fade-in; a serialized reference (wired in the scene) skips that lookup.
    /// </summary>
    public GameObject moneyBarObject = null;

    private MoneyBar moneyBar = null;

    private ShoppingHomeDialog homeDialog = null;

    private int shopIndex = 0;

    private ScreenFader fader = null;

    /// <summary>True once the shop is fading out to the village; input is shut off from there.</summary>
    private bool leaving = false;

    /// <summary>
    /// The dialogs currently on screen, home dialog at the bottom. Only the top is active
    /// and taking input; PushDialog and PopDialog keep that so.
    /// </summary>
    private readonly Stack<GameObject> dialogStack = new Stack<GameObject>();

    /// <summary>
    /// The frame a push or pop last happened on. The scene skips its own Esc handling on
    /// that frame so the key press a dialog just acted on (a slot picker cancelled with
    /// Esc, say) does not also read through here and leave the shop in the same frame.
    /// </summary>
    private int stackChangedFrame = -1;

    /// <summary>The slot the load flow is waiting on the player to confirm reading from.</summary>
    private int pendingLoadSlot = -1;

    // The slot a save is waiting to overwrite while the overwrite question is up.
    private int pendingSaveSlot = -1;

    /// <summary>
    /// The item the Buy flow is in the middle of purchasing -- carried from the item picker,
    /// through the "buy it?" confirm, to the creature picker that finally receives it.
    /// </summary>
    private ItemDefinition pendingBuyItem = null;

    /// <summary>The open Buy item picker, refreshed after a purchase (see ExtraStockIds).</summary>
    private ShoppingItemsDialog itemsDialog = null;

    /// <summary>The Sell picker, kept so the flow can bring the creature's item page back up.</summary>
    private ShoppingCreaturesDialog sellCreaturesDialog = null;

    /// <summary>The creature and pack slot the "sell it?" confirm is asking about.</summary>
    private FDCreature pendingSellCreature = null;
    private int pendingSellItemIndex = -1;

    /// <summary>
    /// The creature the pending item is about to be bought for, carried across the "equip it?"
    /// confirm. The purchase itself is deferred until that answer comes back, so it can buy
    /// (No) or buy-and-equip (Yes) in one step -- see OnEquipConfirmed / ExecutePurchase.
    /// </summary>
    private CreatureMapRecord pendingBuyFriend = null;

    /// <summary>
    /// The Give flow's chosen giver and the index of the item being given from its pack,
    /// carried from the first creature picker (whose item?) to the second (give to whom?).
    /// </summary>
    private CreatureMapRecord pendingGiveFriend = null;

    private int pendingGiveItemIndex = -1;

    /// <summary>
    /// The fallen party member the church is about to revive, and what it quoted for it,
    /// carried from the creature picker across the "复活...吗？" confirm. The price is kept
    /// rather than recomputed on the way back so the player is charged exactly what they
    /// were asked.
    /// </summary>
    private CreatureMapRecord pendingReviveFriend = null;

    private int pendingRevivePrice = 0;

    /// <summary>One line of the transfer list: who changes, and into what.</summary>
    private class TransferOption
    {
        public CreatureMapRecord Friend;
        public TransferDefinition Transfer;
    }

    /// <summary>The transfer the "确定要转职吗？" confirm is asking about.</summary>
    private TransferOption pendingTransfer = null;

    void Start()
    {
        shopIndex = GlobalVariables.Get<int>(ShopIndexVariableName);
        record = GlobalVariables.Get<GameRecord>(RecordVariableName);

        ShowBackground(shopIndex);
        PlayShopMusic(shopIndex);

        // The shop picture fades up out of the black the village handed over on; the home
        // dialog and the money bar are only put up once that has finished, so they appear on
        // the shop rather than fading in through the curtain with it.
        fader = ScreenFader.Create(1.0f);
        fader.FadeTo(0.0f, fadeDuration, () =>
        {
            ShowHomeDialog(shopIndex);
            ShowMoneyBar();
        });
    }

    /// <summary>
    /// Switches on the purse read-out for the first time and fills it with the current money.
    /// The bar lives in the scene as an inactive root; it is resolved once (a wired reference,
    /// or found by name), a MoneyBar controller is attached if the prefab carries none, and it
    /// is then left on for the life of the shop until LeaveShop hides it.
    /// </summary>
    private void ShowMoneyBar()
    {
        if (moneyBar == null)
        {
            GameObject barObject = ResolveMoneyBarObject();
            if (barObject == null)
            {
                Debug.LogWarning("Shopping scene has no MoneyBar in the scene to show.");
                return;
            }

            moneyBar = barObject.GetComponent<MoneyBar>();
            if (moneyBar == null)
            {
                moneyBar = barObject.AddComponent<MoneyBar>();
            }

            moneyBarObject = barObject;
        }

        RefreshMoneyBar();
        moneyBarObject.SetActive(true);
    }

    /// <summary>
    /// Tucks the purse read-out out of sight while the CreatureInfoDialog is up -- the bar is a
    /// screen-space overlay that would otherwise draw over that dialog, so it is hidden rather
    /// than left in front and shown again (ShowMoneyBar) when the dialog closes.
    /// </summary>
    private void HideMoneyBar()
    {
        if (moneyBarObject != null)
        {
            moneyBarObject.SetActive(false);
        }
    }

    /// <summary>
    /// The scene's MoneyBar root: the wired reference if there is one, else the inactive root
    /// GameObject named "MoneyBar" the scene ships with. GameObject.Find would miss it -- it
    /// only sees active objects -- so the scene's roots (which include the inactive ones) are
    /// walked instead.
    /// </summary>
    private GameObject ResolveMoneyBarObject()
    {
        if (moneyBarObject != null)
        {
            return moneyBarObject;
        }

        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        {
            if (root.name == "MoneyBar")
            {
                return root;
            }
        }

        return null;
    }

    /// <summary>Redraws the purse read-out from the current money -- after a buy or a sell.</summary>
    private void RefreshMoneyBar()
    {
        if (moneyBar != null && record != null)
        {
            moneyBar.SetMoney(record.TotalMoney);
        }
    }

    /// <summary>
    /// Puts up the home dialog for this shop and makes it the bottom of the dialog stack.
    /// The village hands the entered spot over as the shop index directly: pos 1-5 are the
    /// shops, matched one-to-one to the shop kinds (1=ItemShop .. 5=SecretShop), so the
    /// index is the shop kind with no offset -- pos 0 is the way on to the next chapter,
    /// never a shop, so a shop index is always 1-5. The chapter comes off the party record
    /// so the deeper dialogs have it.
    /// </summary>
    private void ShowHomeDialog(int shopIndex)
    {
        if (shoppingHomeDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no home dialog prefab to show.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingHomeDialogPrefab);
        homeDialog = dialogObject.GetComponent<ShoppingHomeDialog>();
        if (homeDialog == null)
        {
            Debug.LogWarning("Shopping home dialog prefab has no ShoppingHomeDialog component.");
            return;
        }

        homeDialog.OnActionSelected = OnHomeAction;

        int chapterId = record != null ? record.ChapterId : 0;
        homeDialog.Init(chapterId, shopIndex, record);

        // The home dialog is the bottom of the stack rather than a pushed dialog, so its
        // Init (which shows the greeting) has already run; just register it.
        dialogStack.Push(dialogObject);
        stackChangedFrame = Time.frameCount;
    }

    void Update()
    {
        if (leaving || fader == null || fader.IsFading)
        {
            return;
        }

        // Esc leaves the shop, but only from the home dialog. While a dialog is pushed over
        // it, Esc belongs to that dialog (the slot picker cancels on it); and the frame a
        // dialog was just closed on is skipped so its own Esc does not leak through to here.
        if (dialogStack.Count > 1 || Time.frameCount == stackChangedFrame)
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace))
        {
            SoundEffects.Play(SoundEffect.DialogCancel);
            LeaveShop();
        }
    }

    /// <summary>
    /// Pushes a freshly instantiated dialog onto the stack: the dialog beneath is hidden
    /// (so it stops taking input) and the new one is shown on top.
    /// </summary>
    public void PushDialog(GameObject dialogObject)
    {
        if (dialogObject == null)
        {
            return;
        }

        if (dialogStack.Count > 0)
        {
            dialogStack.Peek().SetActive(false);
        }

        dialogStack.Push(dialogObject);
        dialogObject.SetActive(true);
        stackChangedFrame = Time.frameCount;
    }

    /// <summary>
    /// Pops and destroys the top dialog, bringing the one beneath back to the surface. The
    /// home dialog at the bottom is never popped -- backing out of it leaves the shop
    /// instead (see Update). The revealed home dialog is switched to its "back again"
    /// greeting.
    /// </summary>
    public void PopDialog()
    {
        if (dialogStack.Count <= 1)
        {
            return;
        }

        GameObject top = dialogStack.Pop();
        Destroy(top);

        GameObject revealed = dialogStack.Peek();
        revealed.SetActive(true);
        stackChangedFrame = Time.frameCount;

        // Coming back to the home dialog shows its "returned from a deeper dialog" line.
        if (homeDialog != null && revealed == homeDialog.gameObject)
        {
            homeDialog.ShowUpdateMessage();
        }
    }

    /// <summary>
    /// Pops every dialog above the home dialog, landing back on it. The Give flow uses this to
    /// collapse its whole picker chain before restarting from the top (see RestartGiveFlow).
    /// </summary>
    private void PopToHome()
    {
        while (dialogStack.Count > 1)
        {
            PopDialog();
        }
    }

    /// <summary>
    /// The home dialog's action buttons land here. Only the bar's Save and Load open a
    /// further dialog; the rest are not wired up yet.
    /// </summary>
    private void OnHomeAction(ShoppingHomeDialog.ShopAction action)
    {
        switch (action)
        {
            case ShoppingHomeDialog.ShopAction.SaveRecord:
                OpenRecordDialog(isSave: true);
                break;

            case ShoppingHomeDialog.ShopAction.LoadRecord:
                OpenRecordDialog(isSave: false);
                break;

            case ShoppingHomeDialog.ShopAction.QuitGame:
                OpenQuitConfirmDialog();
                break;

            case ShoppingHomeDialog.ShopAction.SellAny:
                OpenCreaturesDialog();
                break;

            case ShoppingHomeDialog.ShopAction.Give:
                OpenGiveFlow();
                break;

            case ShoppingHomeDialog.ShopAction.Equip:
                OpenEquipCreaturesDialog();
                break;

            case ShoppingHomeDialog.ShopAction.Revive:
                OpenReviveFlow();
                break;

            case ShoppingHomeDialog.ShopAction.Transfer:
                OpenTransferFlow();
                break;

            case ShoppingHomeDialog.ShopAction.ShowInfo:
                OpenShowInfoCreaturesDialog();
                break;

            case ShoppingHomeDialog.ShopAction.BuyItem:
            case ShoppingHomeDialog.ShopAction.BuyAmor:
            case ShoppingHomeDialog.ShopAction.BuySecret:
                OpenItemsDialog();
                break;
        }
    }

    /// <summary>
    /// Opens the slot picker for a save or a load. It reports the chosen slot back through
    /// OnRecordSlotSelected, which is where the two flows part.
    /// </summary>
    private void OpenRecordDialog(bool isSave)
    {
        if (shoppingRecordDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no record dialog prefab to show.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingRecordDialogPrefab);
        ShoppingRecordDialog dialog = dialogObject.GetComponent<ShoppingRecordDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Record dialog prefab has no ShoppingRecordDialog component.");
            Destroy(dialogObject);
            return;
        }

        // Saving may pick an empty slot (a fresh slot to write into); loading may not, since
        // there is nothing there to read.
        dialog.Init(slotIndex => OnRecordSlotSelected(isSave, slotIndex), allowEmpty: isSave);
        PushDialog(dialogObject);
    }

    /// <summary>
    /// Opens the party creature picker over the home dialog (the Sell action). It shows the
    /// whole party for the info panel; backing out of it (Esc) reports through OnClosed, which
    /// pops it back to the home dialog the same way the record picker's cancel does.
    /// </summary>
    private void OpenCreaturesDialog()
    {
        if (shoppingCreaturesDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no creatures dialog prefab to show.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingCreaturesDialogPrefab);
        ShoppingCreaturesDialog dialog = dialogObject.GetComponent<ShoppingCreaturesDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Creatures dialog prefab has no ShoppingCreaturesDialog component.");
            Destroy(dialogObject);
            return;
        }

        dialog.OnInfoDialogOpened = HideMoneyBar;
        dialog.OnInfoDialogClosed = ShowMoneyBar;
        dialog.Init(record, ShoppingCreaturesDialog.CreatureSelectType.All, CreatureInfoType.SelectAllItem,
            PopDialog, null, OnSellItemChosen);
        sellCreaturesDialog = dialog;
        PushDialog(dialogObject);
    }

    /// <summary>
    /// ShowInfo (the bar's and the church's 情报): the party picker over the home dialog;
    /// confirming anyone opens their info dialog view-only (CreatureInfoType.View), which
    /// closes back to the picker. Esc on the picker returns to the home dialog.
    /// </summary>
    private void OpenShowInfoCreaturesDialog()
    {
        if (shoppingCreaturesDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no creatures dialog prefab to show.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingCreaturesDialogPrefab);
        ShoppingCreaturesDialog dialog = dialogObject.GetComponent<ShoppingCreaturesDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Creatures dialog prefab has no ShoppingCreaturesDialog component.");
            Destroy(dialogObject);
            return;
        }

        // The money bar is an overlay that would draw over the info dialog; pull it while it is up.
        dialog.OnInfoDialogOpened = HideMoneyBar;
        dialog.OnInfoDialogClosed = ShowMoneyBar;
        dialog.Init(record, ShoppingCreaturesDialog.CreatureSelectType.All, CreatureInfoType.View, PopDialog);
        PushDialog(dialogObject);
    }

    /// <summary>
    /// Sell: the creature and the item to sell are picked (the info dialog has closed). The
    /// "这个{名字}，NN 元，卖不卖啊？" confirm (Confirm-55, at the item's sell price) is asked over
    /// the picker; the answer comes back to OnSellConfirmed.
    /// </summary>
    private void OnSellItemChosen(FDCreature creature, int itemIndex)
    {
        ItemDefinition item = DefinitionStore.Instance.GetItemDefinition(creature.GetItemAt(itemIndex));
        if (item == null)
        {
            return;
        }

        pendingSellCreature = creature;
        pendingSellItemIndex = itemIndex;

        FDMessage confirm = FDMessage.Create(
            FDMessage.MessageTypes.Confirm, SellConfirmId, item.SellPrice, 0, item.Name ?? string.Empty);
        OpenConfirmDialog(confirm, OnSellConfirmed);
    }

    /// <summary>
    /// The "sell it?" confirm has closed and is popped. No goes straight back to the
    /// creature's item page. Yes sells -- the sell price goes into the purse and the item
    /// leaves the pack -- plays the "卖出成功！" flourish, and then goes back to the item page.
    /// A pack the sale has emptied leaves the player on the creature picker instead.
    /// </summary>
    private void OnSellConfirmed(bool yes)
    {
        PopDialog();

        FDCreature creature = pendingSellCreature;
        int itemIndex = pendingSellItemIndex;
        pendingSellCreature = null;
        pendingSellItemIndex = -1;
        if (creature == null)
        {
            return;
        }

        if (!yes)
        {
            ReopenSellItems(creature);
            return;
        }

        ItemDefinition item = ExecuteSell(creature, itemIndex);
        if (item == null)
        {
            ReopenSellItems(creature);
            return;
        }

        GameObject animationObject = new GameObject("SoldItemAnimation");
        BoughtItemAnimationDialog animation = animationObject.AddComponent<BoughtItemAnimationDialog>();
        animation.Init(item, BoughtAnimationSeconds, () =>
        {
            PopDialog(); // the animation, back to the creature picker
            ReopenSellItems(creature);
        }, SoldBannerText);
        PushDialog(animationObject);
    }

    /// <summary>
    /// Takes the item out of the creature's pack and pays its sell price into the purse. The
    /// pack and the shifted equip indices are written back to the party record, as a buy does.
    /// Returns the item sold, or null when there was nothing at that slot.
    /// </summary>
    private ItemDefinition ExecuteSell(FDCreature creature, int itemIndex)
    {
        CreatureMapRecord friend = FindFriendById(creature.Id);
        ItemDefinition item = DefinitionStore.Instance.GetItemDefinition(creature.GetItemAt(itemIndex));
        if (friend == null || item == null)
        {
            return null;
        }

        creature.RemoveItemAt(itemIndex);
        WriteBackItems(friend, creature);

        record.TotalMoney += item.SellPrice;
        RefreshMoneyBar();

        return item;
    }

    /// <summary>Back to the creature's item page in the Sell picker, if it still has anything to sell.</summary>
    private void ReopenSellItems(FDCreature creature)
    {
        if (sellCreaturesDialog != null && creature.HasAnyItem())
        {
            sellCreaturesDialog.ReopenInfoDialog(creature);
        }
    }

    /// <summary>
    /// Opens the item picker (Buy) over the home dialog. The stock shown is the Shop.txt
    /// column for the shop the player is standing in -- see ShopIdForBuy -- and backing out
    /// (Esc) pops back to the home dialog through OnClosed, the same way the other pickers do.
    /// Confirming an item reports through OnItemSelected (OnItemToBuy).
    /// </summary>
    private void OpenItemsDialog()
    {
        if (shoppingItemsDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no items dialog prefab to show.");
            return;
        }

        int shopId = ShopIdForBuy(shopIndex);
        if (shopId < 0)
        {
            Debug.LogWarning("Shopping scene: shop index " + shopIndex + " has no Buy action.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingItemsDialogPrefab);
        ShoppingItemsDialog dialog = dialogObject.GetComponent<ShoppingItemsDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Items dialog prefab has no ShoppingItemsDialog component.");
            Destroy(dialogObject);
            return;
        }

        int chapterId = record != null ? record.ChapterId : 0;
        dialog.OnClosed = PopDialog;
        dialog.OnItemSelected = OnItemToBuy;
        dialog.Init(chapterId, shopId, ExtraStockIds(shopId));
        itemsDialog = dialog;
        PushDialog(dialogObject);
    }

    /// <summary>
    /// Items stocked on top of the Shop.txt list. Chapter 27's item shop sells the Sky Key
    /// (Data/Item.txt prices it 5000 to buy, 1 to sell) while nobody in the party carries one,
    /// so a party that sold or never made it can still reach the good ending; once bought it
    /// drops off the list again.
    /// </summary>
    private List<int> ExtraStockIds(int shopId)
    {
        List<int> extra = new List<int>();
        if (record != null && record.ChapterId == SkyKeyChapterId && shopId == (int)ShopType.Item
            && !PartyHasItem(SkyKeyItemId))
        {
            extra.Add(SkyKeyItemId);
        }
        return extra;
    }

    /// <summary>Whether any party member, living or fallen, carries the item.</summary>
    private bool PartyHasItem(int itemId)
    {
        return record != null && record.Friends != null
            && record.Friends.Exists(friend => friend != null && friend.ItemIds != null && friend.ItemIds.Contains(itemId));
    }

    /// <summary>
    /// The Shop.txt shop column (its ShopDefinition.ShopType id) a village shop buys from,
    /// keyed by the spot the player entered on: the item shop (1) buys the Item column (2),
    /// the armor shop (4) the Amor column (1), the secret shop (5) the Secret column (3). The
    /// church (2) and bar (3) have no Buy action and never reach here, so they map to -1.
    /// </summary>
    private static int ShopIdForBuy(int shopIndex)
    {
        switch (shopIndex)
        {
            case 1: return 2;   // ItemShop   -> Item column
            case 4: return 1;   // AmorShop   -> Amor column
            case 5: return 3;   // SecretShop -> Secret column
            default: return -1; // church / bar: no Buy
        }
    }

    /// <summary>
    /// A player picked an item to buy, from the item picker on top of the stack. With too
    /// little money the "钱不够！" notice is shown over the picker and nothing else happens;
    /// otherwise the "这个 ...，NN 元，要不要啊？" confirm is asked, and a Yes carries the item
    /// on to the creature picker (OnBuyConfirmed). Esc out of the picker backs to the home
    /// dialog through OnClosed as before.
    /// </summary>
    private void OnItemToBuy(int itemId)
    {
        ItemDefinition item = DefinitionStore.Instance.GetItemDefinition(itemId);
        if (item == null)
        {
            Debug.LogWarning("ShoppingScene: cannot buy unknown item " + itemId);
            return;
        }

        int money = record != null ? record.TotalMoney : 0;
        if (money < item.Price)
        {
            // "钱不够！" -- shown over the item picker, which any key pops back to.
            OpenMessageDialog(FDMessage.Create(FDMessage.MessageTypes.Information, NotEnoughMoneyMessageId));
            return;
        }

        pendingBuyItem = item;

        // "这个{名字}，NN 元，要不要啊？"
        FDMessage confirm = FDMessage.Create(
            FDMessage.MessageTypes.Confirm, BuyConfirmId, item.Price, 0, item.Name ?? string.Empty);
        OpenConfirmDialog(confirm, OnBuyConfirmed);
    }

    /// <summary>
    /// The "buy it?" confirm has closed. The confirm is popped either way. On No the item
    /// picker comes back for another pick; on Yes the creature picker opens over it, to choose
    /// who receives the item (OnCreatureToBuy).
    /// </summary>
    private void OnBuyConfirmed(bool yes)
    {
        PopDialog();

        if (!yes)
        {
            pendingBuyItem = null;
            return;
        }

        OpenBuyCreaturesDialog();
    }

    /// <summary>
    /// Opens the party creature picker (Buy: "who gets it?") over the item picker. Unlike the
    /// Sell picker it reports the chosen creature back through OnCreatureToBuy rather than
    /// opening the info dialog; Esc backs out through OnClosed, which pops it back to the item
    /// picker.
    /// </summary>
    private void OpenBuyCreaturesDialog()
    {
        if (shoppingCreaturesDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no creatures dialog prefab to show.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingCreaturesDialogPrefab);
        ShoppingCreaturesDialog dialog = dialogObject.GetComponent<ShoppingCreaturesDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Creatures dialog prefab has no ShoppingCreaturesDialog component.");
            Destroy(dialogObject);
            return;
        }

        dialog.Init(record, ShoppingCreaturesDialog.CreatureSelectType.All, CreatureInfoType.SelectAllItem, PopDialog, OnCreatureToBuy);
        PushDialog(dialogObject);
    }

    /// <summary>
    /// The player chose which creature receives the pending item. A full pack takes nothing:
    /// the "{名字}带不动了！" notice is shown over the picker (any key pops back to it) and no
    /// purchase is made. Otherwise, for an equippable item the "要装备上去吗？" question is asked
    /// first and the purchase waits on the answer (OnEquipConfirmed) -- Yes buys and equips, No
    /// just buys; a plain item is bought straight away.
    /// </summary>
    private void OnCreatureToBuy(FDCreature creature)
    {
        if (pendingBuyItem == null || creature == null)
        {
            return;
        }

        CreatureMapRecord friend = FindFriendById(creature.Id);
        if (friend == null)
        {
            Debug.LogWarning("ShoppingScene: no party record for creature " + creature.Id);
            return;
        }

        // A record with no pack list yet would leave the live creature's Items null, which
        // AddItem cannot append to; give it an empty list before the live creature shares it.
        if (friend.ItemIds == null)
        {
            friend.ItemIds = new List<int>();
        }

        // Rebuild a live creature to reuse the pack utility for the full check. Nothing is
        // bought yet, so this live creature is only read from here.
        FDCreature live = GameMapRecordManager.CreateCreatureFromRecord(friend);
        if (live.IsItemsFull())
        {
            // "{名字}带不动了！" -- shown over the creature picker, which any key pops back to.
            string name = LocalizationManager.GetCreatureString(friend.DefinitionId).GetLocalizedString();
            OpenMessageDialog(FDMessage.Create(FDMessage.MessageTypes.Information, ItemsFullMessageId, 0, 0, name));
            return;
        }

        // Equipment the buyer may not wear (a bow for a non-archer) is just bought.
        if (pendingBuyItem.IsEquipment() && (live.Definition == null || live.Definition.CanEquip(pendingBuyItem)))
        {
            // "要装备上去吗？" -- the purchase itself waits on the answer, then buys (No) or
            // buys and equips (Yes) in the one step.
            pendingBuyFriend = friend;
            OpenConfirmDialog(EquipConfirmId, OnEquipConfirmed);
            return;
        }

        ExecutePurchase(friend, equip: false);
    }

    /// <summary>
    /// The "equip it?" confirm has closed. The confirm is popped, then the purchase is made at
    /// last: on Yes the item is bought and equipped, on No it is only bought. Either way the
    /// bought flourish plays after.
    /// </summary>
    private void OnEquipConfirmed(bool yes)
    {
        PopDialog();

        CreatureMapRecord friend = pendingBuyFriend;
        pendingBuyFriend = null;
        if (friend == null)
        {
            return;
        }

        ExecutePurchase(friend, equip: yes);
    }

    /// <summary>
    /// Makes the purchase: the pending item drops into the creature's pack and its price leaves
    /// the purse, and -- when <paramref name="equip"/> -- the item just added is equipped. The
    /// pack list is the record's own (CreateCreatureFromRecord shares it) and the moved equip
    /// indices are written back, so both survive the trip back to the village. The bought
    /// flourish plays once it is done.
    /// </summary>
    private void ExecutePurchase(CreatureMapRecord friend, bool equip)
    {
        if (pendingBuyItem == null || friend == null)
        {
            return;
        }

        FDCreature live = GameMapRecordManager.CreateCreatureFromRecord(friend);
        live.AddItem(pendingBuyItem.ItemId);
        if (equip && (live.Definition == null || live.Definition.CanEquip(pendingBuyItem)))
        {
            live.EquipItemAt(live.Items.Count - 1);
        }
        WriteBackItems(friend, live);

        record.TotalMoney -= pendingBuyItem.Price;
        RefreshMoneyBar();
        SoundEffects.Play(SoundEffect.ShopPurchase);

        // The picker underneath may stock something only while the party lacks it (the Sky Key).
        if (itemsDialog != null)
        {
            itemsDialog.RefreshStock(ExtraStockIds(ShopIdForBuy(shopIndex)));
        }

        ShowBoughtAnimation();
    }

    /// <summary>
    /// Plays the bought-item flourish (a placeholder for now) over the creature picker for a
    /// couple of seconds, then pops both it and the picker to land back on the item picker so
    /// the player can buy again. The pending item is cleared once it is spent.
    /// </summary>
    private void ShowBoughtAnimation()
    {
        ItemDefinition item = pendingBuyItem;
        pendingBuyItem = null;

        GameObject animationObject = new GameObject("BoughtItemAnimation");
        BoughtItemAnimationDialog animation = animationObject.AddComponent<BoughtItemAnimationDialog>();
        animation.Init(item, BoughtAnimationSeconds, () =>
        {
            PopDialog(); // the animation
            PopDialog(); // the creature picker, back to the item picker
        });
        PushDialog(animationObject);
    }

    /// <summary>The party record for the creature with this id, or null if the party has none.</summary>
    private CreatureMapRecord FindFriendById(int creatureId)
    {
        if (record == null || record.Friends == null)
        {
            return null;
        }

        return record.Friends.Find(friend => friend != null && friend.Id == creatureId);
    }

    /// <summary>
    /// Copies a live creature's pack and equip indices back onto its party record after a buy
    /// or an equip, so the change is carried back to the village. The item list is the record's
    /// own (CreateCreatureFromRecord shares it), but the equip indices are separate ints and
    /// must be written across.
    /// </summary>
    private static void WriteBackItems(CreatureMapRecord friend, FDCreature creature)
    {
        friend.ItemIds = creature.Items;
        friend.AttackItemIndex = creature.AttackItemIndex;
        friend.DefendItemIndex = creature.DefendItemIndex;
    }

    /// <summary>
    /// The Give flow: hand one creature's item to another. It opens on "谁的东西呢？" (Message-58)
    /// leading into the giver picker; a giver and one of its items chosen there leads on through
    /// "要给谁呢？" (Message-59) to the recipient picker; and the item is moved across if the
    /// recipient has room, or "{名字}带不动了！" (Message-62) is shown if not. Every "back to the
    /// start" branch -- backing out of the recipient picker, or a completed give -- re-enters
    /// here, so Message-58 is always shown afresh (see RestartGiveFlow). Backing out of the
    /// giver picker leaves the flow entirely, back to the home dialog.
    /// </summary>
    private void OpenGiveFlow()
    {
        pendingGiveFriend = null;
        pendingGiveItemIndex = -1;

        // "谁的东西呢？" -> the giver picker.
        OpenMessageDialog(GiveFromMessageId, OpenGiveFromCreaturesDialog);
    }

    /// <summary>
    /// Collapses the Give flow's picker chain and reopens it from Message-58 -- what "back to
    /// the start" means, both for backing out of the recipient picker and after a give is done.
    /// </summary>
    private void RestartGiveFlow()
    {
        PopToHome();
        OpenGiveFlow();
    }

    /// <summary>
    /// Opens the "whose item?" picker (Give). Confirming a creature opens the info dialog to
    /// pick one of its items, reported back through OnGiveItemChosen; backing out (Esc) pops
    /// this picker -- Message-58 has already popped itself -- to land back on the home dialog.
    /// </summary>
    private void OpenGiveFromCreaturesDialog()
    {
        if (shoppingCreaturesDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no creatures dialog prefab to show.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingCreaturesDialogPrefab);
        ShoppingCreaturesDialog dialog = dialogObject.GetComponent<ShoppingCreaturesDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Creatures dialog prefab has no ShoppingCreaturesDialog component.");
            Destroy(dialogObject);
            return;
        }

        dialog.OnInfoDialogOpened = HideMoneyBar;
        dialog.OnInfoDialogClosed = ShowMoneyBar;
        dialog.Init(record, ShoppingCreaturesDialog.CreatureSelectType.All, CreatureInfoType.SelectAllItem,
            PopDialog, null, OnGiveItemChosen);
        PushDialog(dialogObject);
    }

    /// <summary>
    /// The giver and the item to give are settled (the info dialog reported an item index).
    /// They are kept for the move, then "要给谁呢？" (Message-59) leads into the recipient picker.
    /// </summary>
    private void OnGiveItemChosen(FDCreature creature, int itemIndex)
    {
        CreatureMapRecord giver = FindFriendById(creature.Id);
        if (giver == null)
        {
            Debug.LogWarning("ShoppingScene: no party record for creature " + creature.Id);
            return;
        }

        pendingGiveFriend = giver;
        pendingGiveItemIndex = itemIndex;

        // "要给谁呢？" -> the recipient picker.
        OpenMessageDialog(GiveToMessageId, OpenGiveToCreaturesDialog);
    }

    /// <summary>
    /// Opens the "give to whom?" picker (Give). Confirming a creature reports it straight back
    /// through OnGiveRecipientChosen (no item pick this time); backing out (Esc) restarts the
    /// Give flow at Message-58.
    /// </summary>
    private void OpenGiveToCreaturesDialog()
    {
        if (shoppingCreaturesDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no creatures dialog prefab to show.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingCreaturesDialogPrefab);
        ShoppingCreaturesDialog dialog = dialogObject.GetComponent<ShoppingCreaturesDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Creatures dialog prefab has no ShoppingCreaturesDialog component.");
            Destroy(dialogObject);
            return;
        }

        dialog.Init(record, ShoppingCreaturesDialog.CreatureSelectType.All, CreatureInfoType.SelectAllItem,
            RestartGiveFlow, OnGiveRecipientChosen);
        PushDialog(dialogObject);
    }

    /// <summary>
    /// The player chose who receives the pending item. A full pack takes nothing: the
    /// "{名字}带不动了！" notice is shown over the picker (any key pops back to it) and no move is
    /// made. Otherwise the item is moved across and the Give flow restarts at Message-58.
    /// </summary>
    private void OnGiveRecipientChosen(FDCreature creature)
    {
        if (pendingGiveFriend == null || creature == null)
        {
            return;
        }

        CreatureMapRecord recipient = FindFriendById(creature.Id);
        if (recipient == null)
        {
            Debug.LogWarning("ShoppingScene: no party record for creature " + creature.Id);
            return;
        }

        // A record with no pack list yet would leave the live creature's Items null, which
        // AddItem cannot append to; give it an empty list before the live creature shares it.
        if (recipient.ItemIds == null)
        {
            recipient.ItemIds = new List<int>();
        }

        FDCreature recipientLive = GameMapRecordManager.CreateCreatureFromRecord(recipient);
        if (recipientLive.IsItemsFull())
        {
            // "{名字}带不动了！" -- shown over the recipient picker, which any key pops back to.
            string name = LocalizationManager.GetCreatureString(recipient.DefinitionId).GetLocalizedString();
            OpenMessageDialog(FDMessage.Create(FDMessage.MessageTypes.Information, ItemsFullMessageId, 0, 0, name));
            return;
        }

        ExecuteGive(pendingGiveFriend, pendingGiveItemIndex, recipient);
        RestartGiveFlow();
    }

    /// <summary>
    /// Moves the pending item from the giver's pack to the recipient's: it is pulled from the
    /// giver at pendingGiveItemIndex and appended to the recipient. Both packs are the records'
    /// own lists (CreateCreatureFromRecord shares them) and the shifted equip indices are
    /// written back, so the move survives the trip back to the village. The recipient has
    /// already been checked to have room.
    /// </summary>
    private void ExecuteGive(CreatureMapRecord giver, int itemIndex, CreatureMapRecord recipient)
    {
        if (giver == null || recipient == null)
        {
            return;
        }

        FDCreature giverLive = GameMapRecordManager.CreateCreatureFromRecord(giver);
        int itemId = giverLive.GetItemAt(itemIndex);
        if (itemId < 0)
        {
            Debug.LogWarning("ShoppingScene: give item index " + itemIndex + " is out of range.");
            return;
        }

        giverLive.RemoveItemAt(itemIndex);
        WriteBackItems(giver, giverLive);

        FDCreature recipientLive = GameMapRecordManager.CreateCreatureFromRecord(recipient);
        recipientLive.AddItem(itemId);
        WriteBackItems(recipient, recipientLive);
    }

    /// <summary>
    /// The church's Revive flow. With nobody fallen there is nothing to open: the
    /// "队员中没有需要复活的！" notice is shown over the home dialog and any key returns to it.
    /// Otherwise the creature picker opens on the fallen alone, and a creature confirmed there
    /// leads to the price question (OnCreatureToRevive).
    ///
    /// Re-entered after each revive, so the picker is always rebuilt from the party as it now
    /// stands -- and the last revive lands on the notice, which is the truthful thing to say
    /// once the church has nothing left to do.
    /// </summary>
    private void OpenReviveFlow()
    {
        pendingReviveFriend = null;
        pendingRevivePrice = 0;

        if (!HasFallenFriend())
        {
            // "队员中没有需要复活的！" -- shown over the home dialog, which any key pops back to.
            OpenMessageDialog(NoOneToReviveMessageId);
            return;
        }

        OpenReviveCreaturesDialog();
    }

    /// <summary>
    /// Opens the creature picker on the fallen alone (CreatureSelectType.Dead). Like the Buy
    /// picker it reports the chosen creature back (OnCreatureToRevive) rather than opening the
    /// info dialog; Esc backs out through OnClosed to the home dialog.
    /// </summary>
    private void OpenReviveCreaturesDialog()
    {
        if (shoppingCreaturesDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no creatures dialog prefab to show.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingCreaturesDialogPrefab);
        ShoppingCreaturesDialog dialog = dialogObject.GetComponent<ShoppingCreaturesDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Creatures dialog prefab has no ShoppingCreaturesDialog component.");
            Destroy(dialogObject);
            return;
        }

        dialog.Init(record, ShoppingCreaturesDialog.CreatureSelectType.Dead, CreatureInfoType.View,
            PopDialog, OnCreatureToRevive);
        PushDialog(dialogObject);
    }

    /// <summary>
    /// The player picked who to bring back. Too little money takes the same answer a purchase
    /// does -- "钱不够！" over the picker, which any key pops back to -- and otherwise the
    /// "复活{名字}，#需要{价格}元，确定要复活吗？" question is asked, with the revive itself waiting
    /// on the answer (OnReviveConfirmed).
    /// </summary>
    private void OnCreatureToRevive(FDCreature creature)
    {
        if (creature == null)
        {
            return;
        }

        CreatureMapRecord friend = FindFriendById(creature.Id);
        if (friend == null)
        {
            Debug.LogWarning("ShoppingScene: no party record for creature " + creature.Id);
            return;
        }

        int price = RevivePrice(friend);
        int money = record != null ? record.TotalMoney : 0;
        if (money < price)
        {
            // "钱不够！" -- shown over the creature picker, which any key pops back to.
            OpenMessageDialog(FDMessage.Create(FDMessage.MessageTypes.Information, NotEnoughMoneyMessageId));
            return;
        }

        pendingReviveFriend = friend;
        pendingRevivePrice = price;

        string name = LocalizationManager.GetCreatureString(friend.DefinitionId).GetLocalizedString();
        FDMessage confirm = FDMessage.Create(
            FDMessage.MessageTypes.Confirm, ReviveConfirmId, price, 0, name);
        OpenConfirmDialog(confirm, OnReviveConfirmed);
    }

    /// <summary>
    /// The "revive them?" question has closed. The question is popped either way; a No lands
    /// back on the creature picker with nothing spent. A Yes brings the creature back, then
    /// pops the picker and re-enters the flow, so the list is rebuilt without them -- and the
    /// notice takes over once they were the last one.
    /// </summary>
    private void OnReviveConfirmed(bool yes)
    {
        PopDialog();

        CreatureMapRecord friend = pendingReviveFriend;
        int price = pendingRevivePrice;
        pendingReviveFriend = null;
        pendingRevivePrice = 0;

        if (!yes || friend == null)
        {
            return;
        }

        ExecuteRevive(friend, price);

        PopDialog(); // the creature picker, rebuilt from the party as it now stands
        OpenReviveFlow();
    }

    /// <summary>
    /// Brings a fallen party member back: full HP and MP, and the price out of the purse. The
    /// record is the party's own entry (FindFriendById hands back the live object, not a copy),
    /// so the healing travels home to the village and on into the next chapter with it.
    /// </summary>
    private void ExecuteRevive(CreatureMapRecord friend, int price)
    {
        friend.Hp = friend.HpMax;
        friend.Mp = friend.MpMax;

        if (record != null)
        {
            record.TotalMoney -= price;
        }

        RefreshMoneyBar();
        SoundEffects.Play(SoundEffect.Revive);
    }

    /// <summary>
    /// What the church charges for this one: RevivePricePerLevel for every level they carry.
    /// A record with no level yet (an older save) is charged as level 1 rather than nothing.
    /// </summary>
    private static int RevivePrice(CreatureMapRecord friend)
    {
        return Mathf.Max(1, friend.Level) * RevivePricePerLevel;
    }

    /// <summary>True when at least one party member is down at 0 HP, waiting to be revived.</summary>
    private bool HasFallenFriend()
    {
        if (record == null || record.Friends == null)
        {
            return false;
        }

        return record.Friends.Exists(friend => friend != null && friend.Hp <= 0);
    }

    /// <summary>
    /// The church's Transfer flow (the original's Shopping2ChurchDialog onTransfer). With nobody
    /// able to change career, "队员中没有可以转职的！" is shown over the home dialog. Otherwise the
    /// transfer list opens -- one row per change open to someone, "<icon> 名字 职业 -> <icon>
    /// 新职业" with the arrow at the middle of the screen, the icons the creature list's voxel ones -- on the record picker's cursor; a row confirmed there leads to the price
    /// question (OnTransferChosen).
    /// </summary>
    private void OpenTransferFlow()
    {
        pendingTransfer = null;

        List<TransferOption> options = GetTransferOptions();
        if (options.Count == 0)
        {
            OpenMessageDialog(NoOneToTransferMessageId);
            return;
        }

        if (shoppingRecordDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no record dialog prefab to show the transfer list on.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingRecordDialogPrefab);
        ShoppingRecordDialog dialog = dialogObject.GetComponent<ShoppingRecordDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Record dialog prefab has no ShoppingRecordDialog component.");
            Destroy(dialogObject);
            return;
        }

        List<ShoppingRecordDialog.ListRow> rows = new List<ShoppingRecordDialog.ListRow>();
        foreach (TransferOption option in options)
        {
            rows.Add(DescribeTransfer(option));
        }

        dialog.InitRows(rows, index => OnTransferChosen(options, index));
        PushDialog(dialogObject);
    }

    /// <summary>
    /// Every change open to the party, in party order: a member (fallen or not) of level
    /// TransferMinLevel or more whose definition has transfers in Data/Transfer (the base
    /// careers -- a changed career has none), one row per transfer, a special one (2xx / 3xx)
    /// only while they carry the item it asks for.
    /// </summary>
    private List<TransferOption> GetTransferOptions()
    {
        List<TransferOption> options = new List<TransferOption>();
        if (record == null || record.Friends == null)
        {
            return options;
        }

        foreach (CreatureMapRecord friend in record.Friends)
        {
            // A fallen member may change career too, as in the original. They stay fallen
            // (ExecuteTransfer leaves 0 HP at 0) and still need the church's revive.
            if (friend == null || friend.Level < TransferMinLevel)
            {
                continue;
            }

            TransfersDefinition transfers = DefinitionStore.Instance.GetTransfersDefinition(friend.DefinitionId);
            if (transfers == null || transfers.Transfers == null)
            {
                continue;
            }

            foreach (TransferDefinition transfer in transfers.Transfers)
            {
                if (DefinitionStore.Instance.GetCreatureDefinition(transfer.ToDefinitionId) == null)
                {
                    continue;
                }

                if (transfer.RequireItemId != 0
                    && (friend.ItemIds == null || !friend.ItemIds.Contains(transfer.RequireItemId)))
                {
                    continue;
                }

                options.Add(new TransferOption { Friend = friend, Transfer = transfer });
            }
        }

        return options;
    }

    private static ShoppingRecordDialog.ListRow DescribeTransfer(TransferOption option)
    {
        CreatureDefinition from = DefinitionStore.Instance.GetCreatureDefinition(option.Friend.DefinitionId);
        CreatureDefinition to = DefinitionStore.Instance.GetCreatureDefinition(option.Transfer.ToDefinitionId);

        return new ShoppingRecordDialog.ListRow
        {
            LeftIconAnimationId = from != null ? from.AnimationId : 0,
            LeftText = string.Format("{0} {1}", CreatureName(from), OccupationName(from)),
            RightIconAnimationId = to != null ? to.AnimationId : 0,
            RightText = OccupationName(to),
        };
    }

    private static string CreatureName(CreatureDefinition definition)
    {
        return definition != null ? definition.Name : string.Empty;
    }

    private static string OccupationName(CreatureDefinition definition)
    {
        OccupationDefinition occupation = definition != null
            ? DefinitionStore.Instance.GetOccupationDefinition(definition.Occupation)
            : null;
        return occupation != null ? occupation.Name : string.Empty;
    }

    /// <summary>
    /// A row of the transfer list was confirmed (or the list backed out of, -1, which pops it
    /// back to the home dialog). The "{名字}转职为{职业}，#需要{价格}元，确定要转职吗？" question
    /// (Confirm-58) is asked over the list, in the record font since it names careers the baked
    /// message atlas may not hold; the transfer waits on the answer (OnTransferConfirmed).
    /// </summary>
    private void OnTransferChosen(List<TransferOption> options, int index)
    {
        if (index < 0 || index >= options.Count)
        {
            PopDialog();
            return;
        }

        TransferOption option = options[index];
        pendingTransfer = option;

        CreatureDefinition from = DefinitionStore.Instance.GetCreatureDefinition(option.Friend.DefinitionId);
        CreatureDefinition to = DefinitionStore.Instance.GetCreatureDefinition(option.Transfer.ToDefinitionId);
        FDMessage confirm = FDMessage.Create(
            FDMessage.MessageTypes.Confirm, TransferConfirmId, TransferPrice(option), 0, CreatureName(from), OccupationName(to));

        ShoppingConfirmDialog dialog = InstantiateConfirmDialog();
        if (dialog == null)
        {
            return;
        }

        dialog.InitLiteral(LocalizationManager.GetFDMessageString(confirm).GetLocalizedString(), OnTransferConfirmed);
        PushDialog(dialog.gameObject);
    }

    /// <summary>
    /// The "确定要转职吗？" question has closed, and is popped either way; a No lands back on the
    /// list. A Yes with too little money says "钱不够！" over the list. Otherwise the transfer is
    /// made, the list is taken down, and "转职成功！" is shown; dismissing it brings the list back
    /// rebuilt -- or lands on the home dialog when nobody is left who can change.
    /// </summary>
    private void OnTransferConfirmed(bool yes)
    {
        PopDialog();

        TransferOption option = pendingTransfer;
        pendingTransfer = null;
        if (!yes || option == null)
        {
            return;
        }

        int money = record != null ? record.TotalMoney : 0;
        if (money < TransferPrice(option))
        {
            OpenMessageDialog(FDMessage.Create(FDMessage.MessageTypes.Information, NotEnoughMoneyMessageId));
            return;
        }

        ExecuteTransfer(option);

        PopDialog(); // the transfer list, rebuilt once the notice is dismissed
        OpenLiteralMessageDialog(TransferDoneText, () =>
        {
            if (GetTransferOptions().Count > 0)
            {
                OpenTransferFlow();
            }
        });
    }

    /// <summary>
    /// Changes the party member's career, as the original's doTransfer does: the item a special
    /// career asks for is used up, the fee is paid, the record takes the new definition at
    /// TransferStartLevel, every stat gains a roll from the transfer's ranges, and HP / MP are
    /// filled to the new maxima -- except a fallen member's HP, which stays at 0: changing
    /// career does not revive them. Magic already learned is kept; the new career's own spells come
    /// with its level-ups (Data/LevelUpMagic). The record is the party's own entry, so the change
    /// travels home to the village with it.
    /// </summary>
    private void ExecuteTransfer(TransferOption option)
    {
        CreatureMapRecord friend = option.Friend;
        TransferDefinition transfer = option.Transfer;

        if (transfer.RequireItemId != 0)
        {
            FDCreature live = GameMapRecordManager.CreateCreatureFromRecord(friend);
            int itemIndex = live.Items.IndexOf(transfer.RequireItemId);
            if (itemIndex >= 0)
            {
                live.RemoveItemAt(itemIndex);
                WriteBackItems(friend, live);
            }
        }

        if (record != null)
        {
            record.TotalMoney -= TransferPrice(option);
        }

        friend.DefinitionId = transfer.ToDefinitionId;
        friend.Level = TransferStartLevel;
        friend.Ap += FDRandom.IntFromSpan(transfer.ApRange);
        friend.Dp += FDRandom.IntFromSpan(transfer.DpRange);
        friend.Dx += FDRandom.IntFromSpan(transfer.DxRange);
        friend.HpMax += FDRandom.IntFromSpan(transfer.HpRange);
        friend.MpMax += FDRandom.IntFromSpan(transfer.MpRange);
        friend.Mv += FDRandom.IntFromSpan(transfer.MvRange);
        friend.Hp = friend.Hp > 0 ? friend.HpMax : 0;
        friend.Mp = friend.MpMax;

        RefreshMoneyBar();
        SoundEffects.Play(SoundEffect.ShopPurchase);
    }

    /// <summary>What this change costs: SpecialTransferFee for one that needs an item, else TransferFee.</summary>
    private static int TransferPrice(TransferOption option)
    {
        return option.Transfer.RequireItemId != 0 ? SpecialTransferFee : TransferFee;
    }

    /// <summary>
    /// The Equip flow: opens the creature picker; a chosen creature opens the info dialog in
    /// its equip role (CreatureInfoType.SelectEquipItem). Picking an item there equips it and
    /// keeps the info dialog open on the now-updated creature (see the picker's
    /// reopenInfoAfterSelect path and OnEquipItemSelected), so the player can re-equip in place;
    /// Esc backs out of the info dialog to the picker, and Esc again to the home dialog.
    /// </summary>
    private void OpenEquipCreaturesDialog()
    {
        if (shoppingCreaturesDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no creatures dialog prefab to show.");
            return;
        }

        GameObject dialogObject = Instantiate(shoppingCreaturesDialogPrefab);
        ShoppingCreaturesDialog dialog = dialogObject.GetComponent<ShoppingCreaturesDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Creatures dialog prefab has no ShoppingCreaturesDialog component.");
            Destroy(dialogObject);
            return;
        }

        dialog.OnInfoDialogOpened = HideMoneyBar;
        dialog.OnInfoDialogClosed = ShowMoneyBar;
        dialog.Init(record, ShoppingCreaturesDialog.CreatureSelectType.All, CreatureInfoType.SelectEquipItem,
            PopDialog, null, OnEquipItemSelected, reopenInfoAfterSelect: true);
        PushDialog(dialogObject);
    }

    /// <summary>
    /// Equips the item the info dialog picked on the creature shown there, and writes the moved
    /// equip indices back to that creature's party record so the change survives the trip back
    /// to the village. The info dialog only lets equipment that is not already worn be picked,
    /// so the index is always a valid, un-equipped equippable item. The picker reopens the
    /// info dialog after this, leaving the player on the equip page.
    /// </summary>
    private void OnEquipItemSelected(FDCreature creature, int itemIndex)
    {
        if (creature == null)
        {
            return;
        }

        creature.EquipItemAt(itemIndex);

        CreatureMapRecord friend = FindFriendById(creature.Id);
        if (friend != null)
        {
            WriteBackItems(friend, creature);
        }
    }

    /// <summary>
    /// The slot picker has closed on a choice. It is popped first, whichever way this goes;
    /// a negative slot means the player backed out and nothing more happens. Otherwise the
    /// save flow writes the record and shows the "saved" notice, and the load flow reads the
    /// slot and asks the player to confirm before it takes effect.
    /// </summary>
    private void OnRecordSlotSelected(bool isSave, int slotIndex)
    {
        PopDialog();

        if (slotIndex < 0)
        {
            return;
        }

        if (isSave)
        {
            // A slot that already holds a save is only written over once the player says so.
            if (GameRecordManager.LoadFromFile(slotIndex) != null)
            {
                pendingSaveSlot = slotIndex;
                OpenOverwriteConfirmDialog();
                return;
            }

            SaveToSlot(slotIndex);
        }
        else
        {
            // Read now to confirm the slot actually holds a save; an empty slot is nothing
            // to load, so the confirm question is skipped and the home dialog stays up.
            GameRecord loaded = GameRecordManager.LoadFromFile(slotIndex);
            if (loaded == null)
            {
                Debug.LogWarning("Load slot " + slotIndex + " is empty; nothing to read.");
                return;
            }

            pendingLoadSlot = slotIndex;
            OpenConfirmDialog(LoadConfirmId, OnLoadConfirmed);
        }
    }

    private void SaveToSlot(int slotIndex)
    {
        GameRecordManager.SaveToFile(slotIndex, record);
        OpenMessageDialog(SaveDoneMessageId);
    }

    /// <summary>Asks "是否要覆盖存档？" before a save is written over an occupied slot.</summary>
    private void OpenOverwriteConfirmDialog()
    {
        ShoppingConfirmDialog dialog = InstantiateConfirmDialog();
        if (dialog == null)
        {
            return;
        }

        dialog.InitLiteral(OverwriteConfirmText, OnOverwriteConfirmed);
        PushDialog(dialog.gameObject);
    }

    /// <summary>
    /// The overwrite question has closed. On Yes the save is written into the slot and the
    /// "saved" notice shown; on No the question is popped and the slot picker comes back, so
    /// the player can choose another slot or back out.
    /// </summary>
    private void OnOverwriteConfirmed(bool yes)
    {
        PopDialog();

        if (yes)
        {
            SaveToSlot(pendingSaveSlot);
        }
        else
        {
            OpenRecordDialog(isSave: true);
        }
    }

    /// <summary>
    /// The load confirm has closed. On Yes the record is read afresh and carried into the
    /// village, which the load drops the player back into. On No the question is just popped
    /// and the home dialog comes back.
    /// </summary>
    private void OnLoadConfirmed(bool yes)
    {
        PopDialog();

        if (!yes)
        {
            return;
        }

        GameRecord loaded = GameRecordManager.LoadFromFile(pendingLoadSlot);
        if (loaded == null)
        {
            Debug.LogWarning("Load slot " + pendingLoadSlot + " could not be read on confirm.");
            return;
        }

        leaving = true;
        GlobalVariables.Set(RecordVariableName, loaded);
        SceneManager.LoadScene(QuickVillageScene.VillageSceneNameForLoad(loaded.ChapterId), LoadSceneMode.Single);
    }

    /// <summary>The bar's Quit: "确认退出吗？" over the home dialog; the answer lands in OnQuitConfirmed.</summary>
    private void OpenQuitConfirmDialog()
    {
        ShoppingConfirmDialog dialog = InstantiateConfirmDialog();
        if (dialog == null)
        {
            return;
        }

        dialog.InitLiteral(QuitConfirmText, OnQuitConfirmed);
        PushDialog(dialog.gameObject);
    }

    /// <summary>
    /// The quit question has closed. No pops back to the home dialog; Yes leaves for the title
    /// screen the way the shop leaves for the village -- dialogs down, then the picture fades to
    /// black and the title is loaded on it. Nothing is saved on the way out.
    /// </summary>
    private void OnQuitConfirmed(bool yes)
    {
        PopDialog();

        if (!yes)
        {
            return;
        }

        leaving = true;
        HideDialogs();

        // The village left a "back from the shop" marker on the way in; going to the title
        // instead, it must not be found by the next village a load opens.
        GlobalVariables.Take<VillageScene.ShopReturnInfo>(VillageScene.ShopReturnVariableName);

        fader.FadeTo(1.0f, fadeDuration, () =>
        {
            SceneManager.LoadScene("TitleScene", LoadSceneMode.Single);
        });
    }

    /// <summary>Pushes a one-line notice that any key dismisses, popping back to whatever is beneath.</summary>
    private void OpenMessageDialog(int messageId)
    {
        ShoppingMessageDialog dialog = InstantiateMessageDialog();
        if (dialog == null)
        {
            return;
        }

        dialog.Init(messageId, PopDialog);
        PushDialog(dialog.gameObject);
    }

    /// <summary>
    /// Pushes a one-line notice that, on the first key, pops itself and then runs
    /// <paramref name="onDismissed"/> -- a prompt that leads straight into the dialog which
    /// follows it, the way the Give flow's "谁的东西呢？" leads into its picker. The plain
    /// OpenMessageDialog only pops back to whatever pushed it.
    /// </summary>
    private void OpenMessageDialog(int messageId, System.Action onDismissed)
    {
        ShoppingMessageDialog dialog = InstantiateMessageDialog();
        if (dialog == null)
        {
            return;
        }

        dialog.Init(messageId, () =>
        {
            PopDialog();
            onDismissed?.Invoke();
        });
        PushDialog(dialog.gameObject);
    }

    /// <summary>As OpenMessageDialog, for a line whose parameters ({名字} and the rest) are filled in.</summary>
    private void OpenMessageDialog(FDMessage message)
    {
        ShoppingMessageDialog dialog = InstantiateMessageDialog();
        if (dialog == null)
        {
            return;
        }

        dialog.Init(message, PopDialog);
        PushDialog(dialog.gameObject);
    }

    /// <summary>
    /// Pushes a literal notice (drawn in the record font) that, on the first key, pops itself
    /// and then runs <paramref name="onDismissed"/>.
    /// </summary>
    private void OpenLiteralMessageDialog(string text, System.Action onDismissed)
    {
        ShoppingMessageDialog dialog = InstantiateMessageDialog();
        if (dialog == null)
        {
            return;
        }

        dialog.InitLiteral(text, () =>
        {
            PopDialog();
            onDismissed?.Invoke();
        });
        PushDialog(dialog.gameObject);
    }

    private ShoppingMessageDialog InstantiateMessageDialog()
    {
        if (shoppingMessageDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no message dialog prefab to show.");
            return null;
        }

        GameObject dialogObject = Instantiate(shoppingMessageDialogPrefab);
        ShoppingMessageDialog dialog = dialogObject.GetComponent<ShoppingMessageDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Message dialog prefab has no ShoppingMessageDialog component.");
            Destroy(dialogObject);
            return null;
        }

        return dialog;
    }

    /// <summary>Pushes a yes / no question, reporting the answer back through onSelected.</summary>
    private void OpenConfirmDialog(int confirmId, System.Action<bool> onSelected)
    {
        ShoppingConfirmDialog dialog = InstantiateConfirmDialog();
        if (dialog == null)
        {
            return;
        }

        dialog.Init(confirmId, onSelected);
        PushDialog(dialog.gameObject);
    }

    /// <summary>As OpenConfirmDialog, for a question whose parameters ({名字}, {价格}) are filled in.</summary>
    private void OpenConfirmDialog(FDMessage message, System.Action<bool> onSelected)
    {
        ShoppingConfirmDialog dialog = InstantiateConfirmDialog();
        if (dialog == null)
        {
            return;
        }

        dialog.Init(message, onSelected);
        PushDialog(dialog.gameObject);
    }

    private ShoppingConfirmDialog InstantiateConfirmDialog()
    {
        if (shoppingConfirmDialogPrefab == null)
        {
            Debug.LogWarning("Shopping scene has no confirm dialog prefab to show.");
            return null;
        }

        GameObject dialogObject = Instantiate(shoppingConfirmDialogPrefab);
        ShoppingConfirmDialog dialog = dialogObject.GetComponent<ShoppingConfirmDialog>();
        if (dialog == null)
        {
            Debug.LogWarning("Confirm dialog prefab has no ShoppingConfirmDialog component.");
            Destroy(dialogObject);
            return null;
        }

        return dialog;
    }

    /// <summary>
    /// Leaves for the village: the picture fades to black and the village is loaded on
    /// it. The party and the return marker are handed back untouched -- the village put
    /// the marker up when it entered the shop -- so the village knows to back its camera
    /// out of this shop rather than fade in fresh.
    /// </summary>
    private void LeaveShop()
    {
        leaving = true;

        // Take the dialogs down before the curtain comes across, so only the shop picture
        // is left to fade out -- the dialog does not linger on screen through the fade.
        HideDialogs();

        GlobalVariables.Set(RecordVariableName, record);

        fader.FadeTo(1.0f, fadeDuration, () =>
        {
            SceneManager.LoadScene("VillageScene", LoadSceneMode.Single);
        });
    }

    /// <summary>
    /// Hides every dialog on the stack and the money bar with them, so only the shop picture
    /// is left to fade out on the way to the village -- the read-out does not linger on screen
    /// through the fade.
    /// </summary>
    private void HideDialogs()
    {
        foreach (GameObject dialog in dialogStack)
        {
            if (dialog != null)
            {
                dialog.SetActive(false);
            }
        }

        if (moneyBarObject != null)
        {
            moneyBarObject.SetActive(false);
        }
    }

    /// <summary>
    /// Starts this shop's music, faded in, chosen by the spot the village entered on: the
    /// armor and secret shops share the Amor track, the item shop the Item track, and the
    /// bar and church each their own. Pos 0 (the way on to the next chapter) never opens a
    /// shop, so it has no music and is left silent.
    /// </summary>
    private void PlayShopMusic(int shopIndex)
    {
        string clipName = ShopMusicName(shopIndex);
        string path = string.IsNullOrEmpty(clipName) ? null : "Audios/Musics/" + clipName;
        BackgroundMusic.GetOrCreate().PlayClipByName(path);
    }

    /// <summary>
    /// The Resources/Audios/Musics clip name for each shop, keyed by the spot the cursor entered
    /// on: item shop (1), church (2), bar (3), armor shop (4), secret shop (5). The armor
    /// and secret shops share the Amor track. Anything else has no music.
    /// </summary>
    private static string ShopMusicName(int shopIndex)
    {
        switch (shopIndex)
        {
            case 1: return "Shop_Item_HD_Final_V1"; // ItemShop
            case 2: return "Shop_Church_HD_Final";  // Church
            case 3: return "Shop_Bar_HD_Final";     // Bar
            case 4: return "Shop_Amor_HD_Final";    // AmorShop
            case 5: return "Shop_Amor_HD_Final";    // SecretShop -> Amor track
            default: return null;
        }
    }

    /// <summary>
    /// Puts the shop picture up full-screen, chosen by the spot the village entered on.
    /// Rendered through the camera rather than as an overlay so the fader's black
    /// curtain, which is an overlay, still lands on top of it.
    /// </summary>
    private void ShowBackground(int shopIndex)
    {
        Image image = FindBackgroundImage();
        if (image == null)
        {
            Debug.LogWarning("Shopping scene has no background image to draw the shop on.");
            return;
        }

        //// The shop index is the picture number directly: pos 1-5 show VillageShop-01-1
        //// through -5. Clamped to the pictures that exist.
        int pictureNo = Mathf.Clamp(shopIndex, 1, ShopPictureCount);
        string spritePath = string.Format("Shops/VillageShop-01-{0}", pictureNo);
        Sprite sprite = Resources.Load<Sprite>(spritePath);
        if (sprite == null)
        {
            Debug.LogWarning("Cannot load shop background: " + spritePath);
            return;
        }

        image.sprite = sprite;

        //// Fill the screen whatever the resolution turns out to be.
        RectTransform rect = image.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        Canvas canvas = image.canvas;
        if (canvas != null && Camera.main != null)
        {
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = Camera.main;
            canvas.planeDistance = 32.0f;
        }
    }

    private Image FindBackgroundImage()
    {
        GameObject background = GameObject.Find("Background");
        if (background != null)
        {
            Image image = background.GetComponentInChildren<Image>(true);
            if (image != null)
            {
                return image;
            }
        }

        return FindFirstObjectByType<Image>();
    }
}
