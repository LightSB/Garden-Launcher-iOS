using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Microsoft.Xna.Framework.Input.Touch;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;

namespace SDVMobileControls
{
    internal sealed partial class MobileControlsEngine
    {
        /// <summary>
        /// World-space overlays rendered during Display.RenderedWorld:
        /// 1. Direct touch Furniture drag-and-drop ghost + green/red tile grid.
        /// 2. Fallback Mobile green/red placement tile for plantable items where Object.isPlaceable() is false
        ///    (e.g., Coffee Bean (O)433 and edible mod seeds/fertilizers).
        /// </summary>
        public void DrawWorldOverlays(SpriteBatch sb)
        {
            if (sb == null || !IsMobileModeActive || _editMode || _saveMenuOpen || _guiHidden)
                return;
            if (Game1.activeClickableMenu != null || Game1.currentMinigame != null || IsBlockingCutsceneActive() || Game1.fadeToBlack)
                return;

            Farmer who = Game1.player;
            GameLocation loc = Game1.currentLocation;
            if (who == null || loc == null || Game1.mouseCursors == null)
                return;

            // 1. Live Furniture Drag-and-Drop Ghost Preview + Green/Red footprint tiles
            if (_furnPreviewActive && _furnPreviewItem != null)
            {
                if (!ReferenceEquals(who.ActiveObject, _furnPreviewItem))
                {
                    ClearFurniturePreview();
                }
                else
                {
                    try
                    {
                        _furnPreviewValid = IsFurniturePlacementValid(loc, who, _furnPreviewItem, _furnPreviewTile);
                        int tw = Math.Max(1, _furnPreviewItem.getTilesWide());
                        int th = Math.Max(1, _furnPreviewItem.getTilesHigh());
                        Rectangle srcTile = _furnPreviewValid
                            ? new Rectangle(194, 388, 16, 16)
                            : new Rectangle(210, 388, 16, 16);

                        for (int dx = 0; dx < tw; dx++)
                        {
                            for (int dy = 0; dy < th; dy++)
                            {
                                Vector2 pos = Game1.GlobalToLocal(Game1.viewport, new Vector2((_furnPreviewTile.X + dx) * 64f, (_furnPreviewTile.Y + dy) * 64f));
                                sb.Draw(Game1.mouseCursors, pos, srcTile, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.01f);
                            }
                        }

                        _furnPreviewItem.draw(sb, _furnPreviewTile.X, _furnPreviewTile.Y, 0.65f);
                    }
                    catch { }
                    return;
                }
            }

            // 2. Fallback green/red placement indicator for plantable seeds/fertilizers/saplings whose Object.isPlaceable() == false
            //    (vanilla drawMouseCursor() already renders green/red bounds for all items where isPlaceable() == true!)
            if (who.ActiveObject is StardewValley.Object heldObj && heldObj is not Furniture && !heldObj.isPlaceable())
            {
                bool isPlantable = heldObj.Category == StardewValley.Object.SeedsCategory ||
                                   heldObj.Category == StardewValley.Object.fertilizerCategory ||
                                   heldObj.isSapling();
                if (isPlantable)
                {
                    try
                    {
                        Vector2 grabTile = who.GetGrabTile();
                        bool canPlace = CanPlantOrFertilizeAtTile(loc, who, heldObj, grabTile);
                        Rectangle srcTile = canPlace
                            ? new Rectangle(194, 388, 16, 16)
                            : new Rectangle(210, 388, 16, 16);
                        Vector2 pos = Game1.GlobalToLocal(Game1.viewport, grabTile * 64f);
                        sb.Draw(Game1.mouseCursors, pos, srcTile, Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.01f);
                    }
                    catch { }
                }
            }
        }

        private static bool CanPlantOrFertilizeAtTile(GameLocation loc, Farmer who, StardewValley.Object item, Vector2 tile)
        {
            if (loc == null || who == null || item == null) return false;
            try
            {
                if (Utility.playerCanPlaceItemHere(loc, item, (int)tile.X * 64 + 32, (int)tile.Y * 64 + 32, who))
                    return true;
                if (loc.terrainFeatures != null && loc.terrainFeatures.TryGetValue(tile, out TerrainFeature tf) && tf is HoeDirt hd)
                {
                    if (item.Category == StardewValley.Object.fertilizerCategory)
                        return hd.CanApplyFertilizer(item.QualifiedItemId);
                    if (item.Category == StardewValley.Object.SeedsCategory)
                        return hd.canPlantThisSeedHere(item.ItemId);
                }
                if (loc.objects != null && loc.objects.TryGetValue(tile, out StardewValley.Object obj) && obj is IndoorPot pot && pot.hoeDirt.Value != null)
                {
                    HoeDirt phd = pot.hoeDirt.Value;
                    if (item.Category == StardewValley.Object.fertilizerCategory)
                        return phd.CanApplyFertilizer(item.QualifiedItemId);
                    if (item.Category == StardewValley.Object.SeedsCategory)
                        return phd.canPlantThisSeedHere(item.ItemId);
                }
            }
            catch { }
            return false;
        }

        private void ClearFurniturePreview()
        {
            _furnPreviewActive = false;
            _furnPreviewItem = null;
            _furnDragTouchId = -1;
            _furnDragMoved = false;
        }

        private static Point ComputeFurniturePreviewTile(GameLocation loc, Furniture f, Vector2 worldPos)
        {
            int tw = Math.Max(1, f.getTilesWide());
            int th = Math.Max(1, f.getTilesHigh());
            int tx = (int)Math.Floor(worldPos.X / 64f - (tw - 1) * 0.5f);
            int ty = (int)Math.Floor(worldPos.Y / 64f - (th - 1) * 0.5f);
            if (!f.isGroundFurniture())
            {
                int wallY = f.GetModifiedWallTilePosition(loc, tx, ty);
                if (wallY >= 0)
                    ty = wallY;
            }
            return new Point(tx, ty);
        }

        private void UpdateFurniturePreviewFromWorld(GameLocation loc, Farmer who, Furniture f, Vector2 worldPos)
        {
            if (loc == null || who == null || f == null) return;
            try
            {
                _furnPreviewItem = f;
                _furnPreviewTile = ComputeFurniturePreviewTile(loc, f, worldPos);
                _furnPreviewValid = IsFurniturePlacementValid(loc, who, f, _furnPreviewTile);
                _furnPreviewActive = true;
            }
            catch { }
        }

        private static bool IsFurniturePlacementValid(GameLocation loc, Farmer who, Furniture f, Point tile)
        {
            if (loc == null || who == null || f == null) return false;
            Vector2 prevTileLoc = f.TileLocation;
            try
            {
                if (Utility.isPlacementForbiddenHere(loc))
                    return false;
                int px = tile.X * 64;
                int py = tile.Y * 64;
                bool canHere = f.canBePlacedHere(loc, new Vector2(tile.X, tile.Y));
                if (!canHere)
                    return false;
                int status = f.GetAdditionalFurniturePlacementStatus(loc, px, py, who);
                return status == 0;
            }
            catch { return false; }
            finally
            {
                try
                {
                    if (f.TileLocation != prevTileLoc)
                    {
                        f.TileLocation = prevTileLoc;
                        f.RecalculateBoundingBox();
                    }
                }
                catch { }
            }
        }

        private bool TryPlaceFurnitureAt(GameLocation loc, Farmer who, Furniture f, Point tile)
        {
            if (loc == null || who == null || f == null) return false;
            if (!ReferenceEquals(who.ActiveObject, f)) return false;
            try
            {
                int px = tile.X * 64;
                int py = tile.Y * 64;
                if (!IsFurniturePlacementValid(loc, who, f, tile))
                {
                    try { Game1.playSound("cancel"); } catch { }
                    return false;
                }

                // Prefer vanilla Utility.tryToPlaceItem when within normal reach (handles full vanilla messages & multiplayer sync)
                if (Utility.tryToPlaceItem(loc, f, px + 32, py + 32))
                {
                    ClearFurniturePreview();
                    return true;
                }

                // Room-wide placement inside DecoratableLocation (FarmHouse/Cabin/Shed/IslandFarmHouse) or within generous 4-tile reach
                int cheb = Math.Max(Math.Abs(who.TilePoint.X - tile.X), Math.Abs(who.TilePoint.Y - tile.Y));
                if (loc is DecoratableLocation || cheb <= 4)
                {
                    Furniture toPlace = f.Stack > 1 ? (Furniture)f.getOne() : f;
                    bool sameInstance = ReferenceEquals(toPlace, f);
                    if (!sameInstance)
                    {
                        try
                        {
                            toPlace.currentRotation.Value = f.currentRotation.Value;
                            toPlace.updateRotation();
                        }
                        catch { }
                    }
                    // C2 fix: When placing the last item (sameInstance), detach from player inventory BEFORE placementAction
                    // (matching vanilla Utility.tryToPlaceItem) so we NEVER call reduceActiveItemByOne() on the placed Furniture
                    // (which would drop f.Stack to 0 on the world object and cause it to vanish on pickup!).
                    int prevSlotIdx = who.CurrentToolIndex;
                    bool clearedSlot = false;
                    if (sameInstance && prevSlotIdx >= 0 && prevSlotIdx < who.Items.Count && ReferenceEquals(who.Items[prevSlotIdx], f))
                    {
                        who.Items[prevSlotIdx] = null;
                        clearedSlot = true;
                    }
                    try { toPlace.onDetachedFromParent(); } catch { }
                    if (toPlace.placementAction(loc, px, py, who))
                    {
                        if (!clearedSlot)
                            who.reduceActiveItemByOne();
                        ClearFurniturePreview();
                        return true;
                    }
                    else if (clearedSlot && prevSlotIdx >= 0 && prevSlotIdx < who.Items.Count && who.Items[prevSlotIdx] == null)
                    {
                        who.Items[prevSlotIdx] = f;
                    }
                }
            }
            catch { }
            return false;
        }

        private bool TryPickupFurniture(GameLocation loc, Farmer who, Furniture f)
        {
            if (loc == null || who == null || f == null) return false;
            try
            {
                // 1. If a table/furniture holds an object on top, pick up that tabletop item FIRST (matches vanilla PC click!)
                if (f.heldObject.Value != null)
                {
                    if (f.clicked(who) || f.heldObject.Value == null)
                        return true;
                }

                // 2. Otherwise pick up the furniture itself (safe: skips occupied beds & non-empty dressers via canBeRemoved!)
                // C2 self-heal: recover any previously placed Stack == 0 furniture before inventory acceptance/insertion!
                if (f.Stack <= 0)
                    f.Stack = 1;
                if (f.canBeRemoved(who) && who.couldInventoryAcceptThisItem(f))
                {
                    bool wasOn = f.isOn.Value;
                    f.performRemoveAction();
                    loc.furniture.Remove(f);
                    f.isOn.Value = false;
                    try { f.onDetachedFromParent(); } catch { }
                    if (f.Stack <= 0)
                        f.Stack = 1;
                    if (who.addItemToInventoryBool(f))
                    {
                        // Auto-select the picked-up furniture if player's hand was empty so they can drag/re-place immediately!
                        // Bug #16: Scan full 0..MaxItems-1 (includes slots 12..35 on Vertical Toolbar!)
                        if (who.ActiveObject == null && who.CurrentTool == null)
                        {
                            int maxSlots = Math.Min(Math.Max(12, who.MaxItems), who.Items.Count);
                            for (int s = 0; s < maxSlots; s++)
                            {
                                if (ReferenceEquals(who.Items[s], f))
                                {
                                    who.CurrentToolIndex = s;
                                    break;
                                }
                            }
                        }
                        try { Game1.playSound("coin"); } catch { }
                        return true;
                    }
                    else
                    {
                        // Bug #16: CRITICAL rollback — NEVER permanently delete furniture if backpack rejected it!
                        f.isOn.Value = wasOn;
                        if (!loc.furniture.Contains(f))
                            loc.furniture.Add(f);
                        try { Game1.playSound("cancel"); } catch { }
                    }
                }
            }
            catch { }
            return false;
        }

        private bool TryDirectPetAnimalOrPet(GameLocation loc, Farmer who, Vector2? tapWorldPos, bool onlyIfNoBlockingObject)
        {
            if (loc == null || who == null || !who.CanMove || who.isRidingHorse() ||
                Game1.activeClickableMenu != null || Game1.dialogueUp || Game1.eventUp || Game1.fadeToBlack)
                return false;

            // Never steal Hay placement on a Barn/Coop trough or Hat/ButterflyPowder on Pets
            string activeQid = who.ActiveObject?.QualifiedItemId;
            if (onlyIfNoBlockingObject)
            {
                try
                {
                    Vector2 grabTile = who.GetGrabTile();
                    if (loc.objects != null && loc.objects.TryGetValue(grabTile, out StardewValley.Object gObj) && gObj != null &&
                        (gObj is Chest || gObj.bigCraftable.Value || gObj.readyForHarvest.Value))
                        return false;
                    if (activeQid == "(O)178" && loc is AnimalHouse &&
                        loc.doesTileHaveProperty((int)grabTile.X, (int)grabTile.Y, "Trough", "Back") != null)
                        return false;
                    if (loc.doesTileHaveProperty((int)grabTile.X, (int)grabTile.Y, "Action", "Buildings") != null)
                        return false;
                    Point gp = new Point((int)grabTile.X, (int)grabTile.Y);
                    if (loc.doors != null && loc.doors.ContainsKey(gp))
                        return false;
                    if (loc.characters != null)
                    {
                        Rectangle grabRect = new Rectangle(gp.X * 64, gp.Y * 64, 64, 64);
                        foreach (NPC n in loc.characters)
                        {
                            if (n != null && !(n is StardewValley.Characters.Pet) && n.IsVillager && n.GetBoundingBox().Intersects(grabRect))
                                return false;
                        }
                    }
                }
                catch { }
            }

            Vector2 playerCenter = who.GetBoundingBox().Center.ToVector2();

            // 1. Check unpetted FarmAnimals (supports large 2x2 barn animals, diagonal reach, animals standing on eggs/truffles/hay,
            //    and clears stale non-heart emotes like Zzz so the heart emote ALWAYS renders cleanly!)
            try
            {
                if (loc.Animals != null && loc.Animals.Length > 0)
                {
                    FarmAnimal bestAnimal = null;
                    float bestScore = float.MaxValue;
                    Vector2 grabCenter = who.GetGrabTile() * 64f + new Vector2(32f, 32f);

                    foreach (FarmAnimal animal in loc.Animals.Values)
                    {
                        if (animal == null || animal.wasPet.Value)
                            continue;
                        if (Game1.timeOfDay >= 1900 && !animal.isMoving())
                            continue;

                        Rectangle bb = animal.GetBoundingBox();
                        Vector2 ac = bb.Center.ToVector2();
                        float distToPlayer = Vector2.Distance(playerCenter, ac);
                        if (distToPlayer > (tapWorldPos.HasValue ? 132f : 112f))
                            continue;

                        if (tapWorldPos.HasValue)
                        {
                            Rectangle petBox = animal.GetCursorPetBoundingBox();
                            petBox.Inflate(20, 20);
                            bool hitBox = bb.Contains((int)tapWorldPos.Value.X, (int)tapWorldPos.Value.Y) ||
                                          petBox.Contains((int)tapWorldPos.Value.X, (int)tapWorldPos.Value.Y);
                            float tapDist = Vector2.Distance(ac, tapWorldPos.Value);
                            if (!hitBox && tapDist > 88f)
                                continue;
                            float score = hitBox ? tapDist * 0.25f : tapDist;
                            if (score < bestScore) { bestScore = score; bestAnimal = animal; }
                        }
                        else
                        {
                            float grabDist = Vector2.Distance(ac, grabCenter);
                            if (grabDist > 88f && distToPlayer > 84f)
                                continue;
                            if (grabDist < bestScore) { bestScore = grabDist; bestAnimal = animal; }
                        }
                    }

                    if (bestAnimal != null)
                    {
                        // Clear any non-heart ambient emote (e.g. Zzz) that would silently block Character.doEmote(20)
                        if (bestAnimal.IsEmoting && bestAnimal.CurrentEmote != 20)
                            bestAnimal.IsEmoting = false;
                        bestAnimal.pet(who, false);
                        return true;
                    }
                }
            }
            catch { }

            // 2. Check unpetted Dog / Cat Pet (StardewValley.Characters.Pet)
            try
            {
                if (loc.characters != null && !(who.CurrentItem is Hat) && activeQid != "(O)ButterflyPowder")
                {
                    int today = Game1.Date != null ? Game1.Date.TotalDays : -1;
                    long uid = who.UniqueMultiplayerID;
                    Vector2 grabCenter = who.GetGrabTile() * 64f + new Vector2(32f, 32f);
                    StardewValley.Characters.Pet bestPet = null;
                    float bestScore = float.MaxValue;

                    foreach (NPC npc in loc.characters)
                    {
                        if (!(npc is StardewValley.Characters.Pet pet))
                            continue;
                        if (today >= 0 && pet.lastPetDay != null && pet.lastPetDay.TryGetValue(uid, out int lastDay) && lastDay == today)
                            continue;

                        Rectangle bb = pet.GetBoundingBox();
                        Vector2 pc = bb.Center.ToVector2();
                        float distToPlayer = Vector2.Distance(playerCenter, pc);
                        if (distToPlayer > (tapWorldPos.HasValue ? 128f : 104f))
                            continue;

                        if (tapWorldPos.HasValue)
                        {
                            Rectangle pSprite = new Rectangle(bb.X - 18, bb.Y - 48, bb.Width + 36, bb.Height + 60);
                            bool hitBox = pSprite.Contains((int)tapWorldPos.Value.X, (int)tapWorldPos.Value.Y);
                            float tapDist = Vector2.Distance(pc, tapWorldPos.Value);
                            if (!hitBox && tapDist > 80f)
                                continue;
                            float score = hitBox ? tapDist * 0.25f : tapDist;
                            if (score < bestScore) { bestScore = score; bestPet = pet; }
                        }
                        else
                        {
                            float grabDist = Vector2.Distance(pc, grabCenter);
                            if (grabDist > 84f && distToPlayer > 78f)
                                continue;
                            if (grabDist < bestScore) { bestScore = grabDist; bestPet = pet; }
                        }
                    }

                    if (bestPet != null)
                    {
                        if (bestPet.IsEmoting && bestPet.CurrentEmote != 20)
                            bestPet.IsEmoting = false;
                        who.faceGeneralDirection(bestPet.Position);
                        if (bestPet.checkAction(who, loc))
                            return true;
                    }
                }
            }
            catch { }

            return false;
        }

        private bool TryDirectAdjacentTileTap(Vector2 vp)
        {
            Farmer who = Game1.player;
            GameLocation loc = Game1.currentLocation;
            if (who == null || loc == null) return false;

            Vector2 worldPos = ViewportToWorld(vp);
            // Allow tapping directly on any nearby unpetted FarmAnimal / Pet (even upper body of 2x2 Cows/Pigs!)
            if (TryDirectPetAnimalOrPet(loc, who, worldPos, onlyIfNoBlockingObject: false))
                return true;

            Point tappedTile = new Point((int)Math.Floor(worldPos.X / 64f), (int)Math.Floor(worldPos.Y / 64f));
            Point playerTile = who.TilePoint;
            int cheb = Math.Max(Math.Abs(playerTile.X - tappedTile.X), Math.Abs(playerTile.Y - tappedTile.Y));
            if (cheb > 1) return false;

            TileIntent intent = AutoToolAndCombat.InspectTile(loc, tappedTile, who, _cfg.AutoTool);
            if (intent.Kind != TileActionKind.None)
            {
                Point actionTile = intent.HasResolvedTile ? intent.ResolvedTile : tappedTile;
                TriggerTileIntent(who, actionTile, intent);
                return true;
            }

            // Empty adjacent/diagonal tile: face exact tile and trigger exact-tile Place/Interact or Targeted Tool Swing!
            // Never fire blind ButtonA/ButtonX pulses here — those target Farmer.GetGrabTile() ([1]) instead of tapped diagonal [0]/[2]!
            FaceTargetTile(who, tappedTile);
            if (who.ActiveObject != null)
            {
                if (IsTargetedPlaceableObject(who.ActiveObject))
                {
                    TryPlantSeedOnTile(loc, who, tappedTile);
                    return true;
                }
                try { Game1.tryToCheckAt(new Vector2(tappedTile.X, tappedTile.Y), who); } catch { }
                return true;
            }
            if (who.CurrentTool != null && !(who.CurrentTool is FishingRod) && !(who.CurrentTool is Slingshot))
            {
                FireTargetedToolSwing(who, tappedTile);
                return true;
            }
            if (who.CurrentTool == null)
            {
                try { Game1.tryToCheckAt(new Vector2(tappedTile.X, tappedTile.Y), who); } catch { }
                return true;
            }
            _actionPulseXFrames = 2;
            return true;
        }

        private bool TryHandleHudTap(Vector2 vp, out bool openedMenu, out int tappedToolbarSlot)
        {
            openedMenu = false;
            tappedToolbarSlot = -1;
            if (Game1.onScreenMenus == null || Game1.player == null)
                return false;

            Point uiPt = ViewportToUi(vp);

            foreach (IClickableMenu menu in Game1.onScreenMenus)
            {
                if (menu is Toolbar tb && tb.buttons != null)
                {
                    for (int i = 0; i < tb.buttons.Count && i < 12; i++)
                    {
                        ClickableComponent btn = tb.buttons[i];
                        if (btn != null && btn.bounds.Contains(uiPt))
                        {
                            tappedToolbarSlot = i;
                            return true;
                        }
                    }
                }
                else if (menu is DayTimeMoneyBox dt)
                {
                    if (dt.questButton != null && dt.questButton.bounds.Contains(uiPt))
                    {
                        try { dt.receiveLeftClick(uiPt.X, uiPt.Y, true); } catch { }
                        openedMenu = (Game1.activeClickableMenu != null);
                        return true;
                    }
                }
            }

            return false;
        }

        private bool TryGetToolbarViewportBounds(out Rectangle tbVpRect)
        {
            tbVpRect = Rectangle.Empty;
            if (Game1.onScreenMenus == null) return false;
            foreach (IClickableMenu menu in Game1.onScreenMenus)
            {
                if (menu is Toolbar tb && tb.buttons != null && tb.buttons.Count >= 12)
                {
                    Rectangle first = tb.buttons[0].bounds;
                    Rectangle last = tb.buttons[11].bounds;
                    if (first.Width <= 0 || last.Width <= 0) return false;
                    Vector2 tl = UiToViewport(new Point(first.X, first.Y));
                    Vector2 br = UiToViewport(new Point(last.Right, last.Bottom));
                    tbVpRect = new Rectangle((int)tl.X, (int)tl.Y, Math.Max(1, (int)(br.X - tl.X)), Math.Max(1, (int)(br.Y - tl.Y)));
                    return true;
                }
            }
            return false;
        }

        private void HandleWorldTap(Vector2 vp)
        {
            Farmer who = Game1.player;
            GameLocation loc = Game1.currentLocation;
            if (who == null || loc == null)
                return;

            // Instant Hook / Reel when fishing in Tap-to-Move or Hybrid mode (tap anywhere on screen!)
            if (who.CurrentTool is FishingRod fr && (fr.isFishing || fr.isNibbling))
            {
                ClearPath();
                _actionPulseXFrames = 3;
                return;
            }

            Vector2 worldPos = ViewportToWorld(vp);
            Point tappedTile = new Point((int)Math.Floor(worldPos.X / 64f), (int)Math.Floor(worldPos.Y / 64f));
            Point playerTile = who.TilePoint;
            int cheb = Math.Max(Math.Abs(playerTile.X - tappedTile.X), Math.Abs(playerTile.Y - tappedTile.Y));

            // If currently sitting on a chair/bench/sofa, tapping anywhere smoothly stands up first!
            if (who.IsSitting())
            {
                try { who.StopSitting(animate: true); } catch { }
                ClearPath();
                if (cheb == 0)
                    return;
            }

            TileIntent intent = AutoToolAndCombat.InspectTile(loc, tappedTile, who, _cfg.AutoTool);

            // Tap directly on farmer (cheb == 0):
            // - If currently A* walking -> cleanly stop (never accidentally eat food!)
            // - If riding horse -> dismount cleanly
            // - If an actionable target sits right under our feet (crop/soil/forage/monster/ladder/bed) -> handle that first!
            // - Otherwise if holding usable item (Food, Coffee, Bomb, Staircase, Totem) -> eat/use!
            if (cheb == 0)
            {
                if (_path != null && _path.Count > 0)
                {
                    ClearPath();
                    return;
                }
                if (who.isRidingHorse())
                {
                    ClearPath();
                    _actionPulseAFrames = 1;
                    return;
                }
                if ((intent.Kind == TileActionKind.None || !intent.AllowSameTile) && IsSelfUsableObject(who.ActiveObject))
                {
                    ClearPath();
                    _actionPulseAFrames = 1;
                    return;
                }
            }

            // Check interior/exterior loc.doors (e.g. villager bedroom doors) if not already an Action tile
            if (intent.Kind == TileActionKind.None)
            {
                try
                {
                    if (loc.doors != null && loc.doors.ContainsKey(tappedTile))
                    {
                        intent.Kind = TileActionKind.Interact;
                        intent.StopAdjacent = true;
                        intent.PreferCardinal = true;
                    }
                }
                catch { }
            }

            Point actionTile = intent.HasResolvedTile ? intent.ResolvedTile : tappedTile;
            int actionCheb = Math.Max(Math.Abs(playerTile.X - actionTile.X), Math.Abs(playerTile.Y - actionTile.Y));
            int actionManh = Math.Abs(playerTile.X - actionTile.X) + Math.Abs(playerTile.Y - actionTile.Y);

            // Detect Exit / Map-Edge Warps (FarmHouse exit rug, Shops exit, Coops/Barns exit, Mines, Map Exits!)
            // Building entry doors (Farmhouse, Coop, Barn, Shed, Town houses) are handled via Action/Building.doAction above!
            bool tappedWarp = false;
            Point warpGoal = tappedTile;
            if (intent.Kind == TileActionKind.None && TryFindNearbyWarp(loc, tappedTile, out Point foundWarp))
            {
                tappedWarp = true;
                warpGoal = foundWarp;
                intent.StopAdjacent = false;
            }

            bool requireCardNow = intent.PreferCardinal && HasWalkableCardinalNeighbor(loc, actionTile, playerTile, who);
            bool closeEnoughNow = (intent.Kind == TileActionKind.UseTool)
                ? (intent.AllowSameTile ? (actionCheb <= 1) : (actionCheb == 1))
                : (requireCardNow ? (actionManh == 1 || (intent.AllowSameTile && actionCheb == 0)) : (actionCheb <= 1));
            if (!tappedWarp && intent.Kind != TileActionKind.None && closeEnoughNow)
            {
                ClearPath();
                TriggerTileIntent(who, actionTile, intent);
                return;
            }

            // Tap empty adjacent tile while holding a placeable object (Chest, Keg, Fence, Path, Sprinkler, Furniture, Bomb, Seeds, etc.)!
            // Never fall back to blind _actionPulseAFrames (which targets Farmer.GetGrabTile() instead of tappedTile!).
            if (!tappedWarp && intent.Kind == TileActionKind.None && cheb == 1 && IsTargetedPlaceableObject(who.ActiveObject))
            {
                int prevFacing = who.FacingDirection;
                FaceTargetTile(who, tappedTile);
                if (TryPlantSeedOnTile(loc, who, tappedTile))
                {
                    ClearPath();
                    return;
                }
                who.FacingDirection = prevFacing;
            }

            Point pathGoal = tappedWarp ? FindWarpApproachTile(loc, warpGoal, playerTile, who) : actionTile;
            List<Point> path = PathFinder.FindPath(loc, playerTile, pathGoal, who, intent.StopAdjacent, intent.PreferCardinal);
            if (path == null)
            {
                // Even if A* couldn't path directly to an out-of-bounds door edge, if player is right beside the warp, push through!
                if (tappedWarp && Math.Max(Math.Abs(playerTile.X - warpGoal.X), Math.Abs(playerTile.Y - warpGoal.Y)) <= 2)
                {
                    ClearPath();
                    _pendingWarpTile = warpGoal;
                    _warpPushFrames = 28;
                    _warpPushStartHudCount = Game1.hudMessages?.Count ?? 0;
                }
                return;
            }

            if (path.Count == 0)
            {
                if (tappedWarp)
                {
                    ClearPath();
                    _pendingWarpTile = warpGoal;
                    _warpPushFrames = 28;
                    _warpPushStartHudCount = Game1.hudMessages?.Count ?? 0;
                    return;
                }
                if (intent.Kind != TileActionKind.None)
                {
                    ClearPath();
                    TriggerTileIntent(who, actionTile, intent);
                    return;
                }
            }

            ClearPath();
            _path = path;
            _pathIdx = 0;
            _targetTile = tappedWarp ? warpGoal : actionTile;
            _hasTargetTile = true;
            _pendingIntent = intent;
            _hasPendingWarp = tappedWarp;
            _pendingWarpTile = warpGoal;
            _warpPushFrames = 0;
            _lastPlayerPos = who.Position;
            _stuckFrames = 0;
        }

        private static bool IsWaterInFishingCastReach(GameLocation loc, Point playerTile, Point tappedTile)
        {
            if (loc == null) return false;
            try
            {
                // Must tap directly on water — OR on an impassable shoreline/cliff edge 1 tile beside water.
                // NEVER hijack taps on walkable piers, wooden docks, bridges, or beach floor!
                bool tapIsWater = loc.isWaterTile(tappedTile.X, tappedTile.Y);
                if (!tapIsWater)
                {
                    if (PathFinder.IsTileWalkable(loc, tappedTile.X, tappedTile.Y, Game1.player))
                        return false;

                    tapIsWater = loc.isWaterTile(tappedTile.X + 1, tappedTile.Y) ||
                                 loc.isWaterTile(tappedTile.X - 1, tappedTile.Y) ||
                                 loc.isWaterTile(tappedTile.X, tappedTile.Y + 1) ||
                                 loc.isWaterTile(tappedTile.X, tappedTile.Y - 1);
                    if (!tapIsWater) return false;
                }

                int cheb = Math.Max(Math.Abs(playerTile.X - tappedTile.X), Math.Abs(playerTile.Y - tappedTile.Y));
                if (cheb <= 2)
                    return true;
                if (cheb > 8)
                    return false;

                // Player tapped water 3..8 tiles away: start immediate charging ONLY if player is already standing
                // at the shore/dock/bridge (i.e. water exists within 1..3 tiles in the tapped direction).
                int dx = Math.Sign(tappedTile.X - playerTile.X);
                int dy = Math.Sign(tappedTile.Y - playerTile.Y);
                for (int step = 1; step <= 3; step++)
                {
                    if (loc.isWaterTile(playerTile.X + dx * step, playerTile.Y + dy * step))
                        return true;
                    if (dx != 0 && dy != 0)
                    {
                        if (loc.isWaterTile(playerTile.X + dx * step, playerTile.Y) ||
                            loc.isWaterTile(playerTile.X, playerTile.Y + dy * step))
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        // For unwalkable/out-of-bounds door warps (e.g. FarmHouse exit (3,12) or Building humanDoor),
        // pick the walkable CARDINAL tile directly in front of the door (e.g. rug (3,11)) so A* walks
        // squarely onto the rug instead of stopping diagonally against the wall!
        private static bool HasWalkableCardinalNeighbor(GameLocation loc, Point goal, Point playerTile, Farmer who)
        {
            if (loc == null) return false;
            int[] cdx = { 0, 1, 0, -1 };
            int[] cdy = { -1, 0, 1, 0 };
            for (int i = 0; i < 4; i++)
            {
                int cx = goal.X + cdx[i];
                int cy = goal.Y + cdy[i];
                if ((cx == playerTile.X && cy == playerTile.Y) || PathFinder.IsTileWalkable(loc, cx, cy, who))
                    return true;
            }
            return false;
        }

        private static Point FindWarpApproachTile(GameLocation loc, Point warpGoal, Point playerTile, Farmer who)
        {
            if (loc == null || PathFinder.IsTileWalkable(loc, warpGoal.X, warpGoal.Y, who))
                return warpGoal;

            Point[] cardinals =
            {
                new Point(warpGoal.X, warpGoal.Y - 1),
                new Point(warpGoal.X, warpGoal.Y + 1),
                new Point(warpGoal.X - 1, warpGoal.Y),
                new Point(warpGoal.X + 1, warpGoal.Y)
            };

            Point best = warpGoal;
            int bestDistSq = int.MaxValue;
            for (int i = 0; i < cardinals.Length; i++)
            {
                Point c = cardinals[i];
                if (!PathFinder.IsTileWalkable(loc, c.X, c.Y, who))
                    continue;
                int dx = c.X - playerTile.X;
                int dy = c.Y - playerTile.Y;
                int dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    best = c;
                }
            }
            return best;
        }

        private static bool TryFindNearbyWarp(GameLocation loc, Point tappedTile, out Point warpTile)
        {
            warpTile = tappedTile;
            if (loc == null)
                return false;

            try
            {
                int mapW = loc.Map?.Layers?[0]?.LayerWidth ?? 0;
                int mapH = loc.Map?.Layers?[0]?.LayerHeight ?? 0;
                bool tapOutOrBlocked = tappedTile.X < 0 || tappedTile.Y < 0 || tappedTile.X >= mapW || tappedTile.Y >= mapH ||
                                       !PathFinder.IsTileWalkable(loc, tappedTile.X, tappedTile.Y, Game1.player);

                int bestDistSq = int.MaxValue;
                bool found = false;

                if (loc.warps != null)
                {
                    for (int i = 0; i < loc.warps.Count; i++)
                    {
                        Warp w = loc.warps[i];
                        if (w == null || w.npcOnly.Value)
                            continue;
                        int dx = Math.Abs(w.X - tappedTile.X);
                        int dy = Math.Abs(w.Y - tappedTile.Y);
                        int cheb = Math.Max(dx, dy);

                        bool match;
                        if (cheb == 0)
                        {
                            match = true;
                        }
                        else if (tapOutOrBlocked)
                        {
                            match = (cheb <= 2);
                        }
                        else
                        {
                            // Walkable tap (e.g. FarmHouse exit rug (3,11)): ONLY match a cardinally adjacent
                            // unwalkable/out-of-bounds warp (like (3,12)) — never accidentally trigger open road edges!
                            match = (dx + dy == 1) && !PathFinder.IsTileWalkable(loc, w.X, w.Y, Game1.player);
                        }

                        if (!match) continue;
                        int dSq = dx * dx + dy * dy;
                        if (dSq < bestDistSq)
                        {
                            bestDistSq = dSq;
                            warpTile = new Point(w.X, w.Y);
                            found = true;
                        }
                    }
                }

                return found;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsSelfUsableObject(StardewValley.Object obj)
        {
            if (obj == null) return false;
            if (obj.Edibility > -300) return true; // Any edible food or drink (Coffee, Salad, Cheese, Elixir, etc.)
            string name = obj.Name ?? "";
            if (name.IndexOf("Totem", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Bomb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Staircase", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Tent", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Book", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Ticket", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return obj.isPlaceable();
        }

        private Vector2 StepPathFollower()
        {
            Farmer who = Game1.player;
            if (who == null || _path == null || _pathIdx >= _path.Count)
            {
                CompletePathArrival();
                return Vector2.Zero;
            }

            if (Vector2.DistanceSquared(who.Position, _lastPlayerPos) < 4f)
            {
                // 36 ticks (> Auto-Unstick's 18 ticks!) so Auto-Unstick rescues a frozen farmer BEFORE A* cancels!
                if (++_stuckFrames > 36)
                {
                    bool hadWarp = _hasPendingWarp;
                    Point warpT = _pendingWarpTile;
                    ClearPath();
                    if (hadWarp && Math.Max(Math.Abs(who.TilePoint.X - warpT.X), Math.Abs(who.TilePoint.Y - warpT.Y)) <= 2)
                    {
                        _pendingWarpTile = warpT;
                        _warpPushFrames = 26;
                        _warpPushStartHudCount = Game1.hudMessages?.Count ?? 0;
                    }
                    return Vector2.Zero;
                }
            }
            else
            {
                _lastPlayerPos = who.Position;
                _stuckFrames = 0;
            }

            Point wp = _path[_pathIdx];
            Vector2 wpCenter = new Vector2(wp.X * 64f + 32f, wp.Y * 64f + 32f);
            Vector2 playerCenter = who.GetBoundingBox().Center.ToVector2();
            Vector2 diff = wpCenter - playerCenter;

            bool isFinal = (_pathIdx == _path.Count - 1);
            bool isFinalCardinalStop = isFinal && _pendingIntent.PreferCardinal && _pendingIntent.Kind != TileActionKind.None;
            float arrivalRadius = isFinal ? (isFinalCardinalStop ? 11f : 14f) : 24f;

            // Advance waypoint cleanly when within arrival radius OR already passed intermediate waypoint toward next tile
            while (_pathIdx < _path.Count)
            {
                bool curFinal = (_pathIdx == _path.Count - 1);
                bool curFinalCard = curFinal && _pendingIntent.PreferCardinal && _pendingIntent.Kind != TileActionKind.None;
                float curRad = curFinal ? (curFinalCard ? 11f : 14f) : 24f;
                bool passedIntermediate = false;
                if (!curFinal && diff.LengthSquared() <= 42f * 42f)
                {
                    Point nextWp = _path[_pathIdx + 1];
                    Vector2 seg = new Vector2((nextWp.X - wp.X) * 64f, (nextWp.Y - wp.Y) * 64f);
                    if (Vector2.Dot(diff, seg) <= 0f)
                        passedIntermediate = true;
                }

                if (diff.Length() <= curRad || passedIntermediate ||
                    (curFinalCard && _stuckFrames >= 12 &&
                     Math.Abs(who.TilePoint.X - _targetTile.X) + Math.Abs(who.TilePoint.Y - _targetTile.Y) == 1))
                {
                    _pathIdx++;
                    if (_pathIdx >= _path.Count)
                    {
                        CompletePathArrival();
                        return Vector2.Zero;
                    }
                    wp = _path[_pathIdx];
                    wpCenter = new Vector2(wp.X * 64f + 32f, wp.Y * 64f + 32f);
                    diff = wpCenter - playerCenter;
                }
                else
                {
                    break;
                }
            }

            // Lookahead Path Smoothing:
            // 1) Straight-run lookahead ONLY when farmer is ALREADY aligned with (sdx, sdy) & within 16px perpendicular (never skips L-corners!).
            // 2) Mild open-corner rounding ONLY when unmounted and BOTH orthogonal bridge tiles are walkable!
            Vector2 aimTarget = wpCenter;
            if (_pathIdx + 1 < _path.Count)
            {
                Point next1 = _path[_pathIdx + 1];
                int sdx = next1.X - wp.X;
                int sdy = next1.Y - wp.Y;
                Point pt = who.TilePoint;
                int pdx = Math.Sign(wp.X - pt.X);
                int pdy = Math.Sign(wp.Y - pt.Y);
                bool alignedWithRun = (sdx != 0 || sdy != 0) && ((pdx == sdx && pdy == sdy) || pt == wp);
                if (alignedWithRun)
                {
                    float perpDist = (sdx == 0) ? Math.Abs(playerCenter.X - wpCenter.X)
                                   : (sdy == 0) ? Math.Abs(playerCenter.Y - wpCenter.Y)
                                   : Math.Abs((playerCenter.X - wpCenter.X) * sdy - (playerCenter.Y - wpCenter.Y) * sdx) * 0.7071f;
                    if (perpDist > 16f)
                        alignedWithRun = false;
                }

                if (alignedWithRun)
                {
                    int lookIdx = _pathIdx;
                    int maxLook = Math.Min(_path.Count - 1, _pathIdx + 3);
                    while (lookIdx < maxLook)
                    {
                        Point a = _path[lookIdx];
                        Point b = _path[lookIdx + 1];
                        if (b.X - a.X == sdx && b.Y - a.Y == sdy)
                            lookIdx++;
                        else
                            break;
                    }
                    if (lookIdx > _pathIdx)
                    {
                        Point farWp = _path[lookIdx];
                        aimTarget = new Vector2(farWp.X * 64f + 32f, farWp.Y * 64f + 32f);
                    }
                }
                else if (!who.isRidingHorse() && diff.LengthSquared() <= 36f * 36f && Game1.currentLocation != null)
                {
                    if (Math.Abs(next1.X - pt.X) <= 1 && Math.Abs(next1.Y - pt.Y) <= 1 &&
                        PathFinder.IsTileWalkable(Game1.currentLocation, next1.X, pt.Y, who) &&
                        PathFinder.IsTileWalkable(Game1.currentLocation, pt.X, next1.Y, who))
                    {
                        Vector2 nextCenter = new Vector2(next1.X * 64f + 32f, next1.Y * 64f + 32f);
                        aimTarget = Vector2.Lerp(wpCenter, nextCenter, 0.35f);
                    }
                }
            }

            Vector2 steer = aimTarget - playerCenter;
            if (steer.LengthSquared() < 1f)
                return Vector2.Zero;

            steer.Normalize();
            return steer;
        }

        private void CompletePathArrival()
        {
            Farmer who = Game1.player;
            Point target = _targetTile;
            TileIntent intent = _pendingIntent;
            bool hadWarp = _hasPendingWarp;
            Point warpTile = _pendingWarpTile;
            ClearPath();

            if (who == null)
                return;

            if (hadWarp)
            {
                // Walk straight into the Warp tile so GameLocation.isCollidingWithWarp exits doors reliably!
                _pendingWarpTile = warpTile;
                _warpPushFrames = 28;
                _warpPushStartHudCount = Game1.hudMessages?.Count ?? 0;
                return;
            }

            if (intent.Kind != TileActionKind.None)
            {
                int dx = Math.Abs(who.TilePoint.X - target.X);
                int dy = Math.Abs(who.TilePoint.Y - target.Y);
                int cheb = Math.Max(dx, dy);
                int manh = dx + dy;
                bool requireCard = intent.PreferCardinal && HasWalkableCardinalNeighbor(Game1.currentLocation, target, who.TilePoint, who);
                bool reachedAction = (intent.Kind == TileActionKind.UseTool)
                    ? (intent.AllowSameTile ? (cheb <= 1) : (cheb == 1))
                    : (requireCard ? (manh == 1 || (intent.AllowSameTile && cheb == 0)) : (cheb <= 1));
                if (reachedAction)
                    TriggerTileIntent(who, target, intent);
            }
            else if (intent.StopAdjacent)
            {
                // e.g., walked to water shoreline while holding FishingRod -> face the water ready to hold-charge!
                FaceTargetTile(who, target);
            }
        }

        internal void MaintainTargetedToolSwing()
        {
            if (!_targetedSwingActive)
                return;
            Farmer who = Game1.player;
            if (who == null || !who.UsingTool)
            {
                _targetedSwingActive = false;
                return;
            }
            who.lastClick = _targetedSwingWorld;
            Game1.wasMouseVisibleThisFrame = true;
        }

        private static bool IsTargetedPlaceableObject(StardewValley.Object obj)
        {
            if (obj == null)
                return false;
            return obj.Category == StardewValley.Object.SeedsCategory ||
                   obj.Category == StardewValley.Object.fertilizerCategory ||
                   obj.isPlaceable() ||
                   obj.bigCraftable.Value;
        }

        private static bool TryPlantSeedOnTile(GameLocation loc, Farmer who, Point tile)
        {
            if (loc == null || who == null || who.ActiveObject == null)
                return false;
            try
            {
                if (Utility.tryToPlaceItem(loc, who.ActiveObject, tile.X * 64 + 32, tile.Y * 64 + 32))
                    return true;
                // Fallback for edible seeds (e.g. Coffee Bean / modded edible seeds) where Object.isPlaceable() can be false
                if (who.ActiveObject.Category == StardewValley.Object.SeedsCategory &&
                    loc.terrainFeatures != null &&
                    loc.terrainFeatures.TryGetValue(new Vector2(tile.X, tile.Y), out TerrainFeature tf) &&
                    tf is HoeDirt hd && hd.crop == null &&
                    Utility.tileWithinRadiusOfPlayer(tile.X, tile.Y, 1, who) &&
                    hd.canPlantThisSeedHere(who.ActiveObject.ItemId))
                {
                    if (hd.plant(who.ActiveObject.ItemId, who, false))
                    {
                        who.reduceActiveItemByOne();
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        internal bool FireTargetedToolSwing(Farmer who, Point tile)
        {
            if (who == null || who.CurrentTool == null ||
                who.CurrentTool is FishingRod || who.CurrentTool is Slingshot ||
                who.UsingTool || !who.CanMove || who.isEating || who.isRidingHorse() || who.IsSitting() ||
                Game1.activeClickableMenu != null || Game1.dialogueUp || !CanUseToolInCurrentState() || Game1.fadeToBlack)
                return false;

            try
            {
                who.Halt();
                FaceTargetTile(who, tile);
                who.toolPower.Value = 0;
                who.toolHold.Value = 0;
                Vector2 targetWorld = new Vector2(tile.X * 64f + 32f, tile.Y * 64f + 32f);
                _targetedSwingActive = true;
                _targetedSwingWorld = targetWorld;
                who.lastClick = targetWorld;
                // Character.GetToolLocation(false) discards lastClick whenever !Game1.wasMouseVisibleThisFrame.
                // Keeping wasMouseVisibleThisFrame=true during the swing preserves exact diagonal tile targeting
                // while hardwareCursor=true + mouseCursorTransparency=0f in RenderSteps.HUD keeps the PC cursor invisible!
                Game1.wasMouseVisibleThisFrame = true;
                who.BeginUsingTool();
                // Upgraded Hoe / WateringCan pause in windup until EndUsingTool(); finish single-tile swing cleanly!
                if (who.UsingTool && (who.CurrentTool is Hoe || who.CurrentTool is WateringCan) && who.CurrentTool.UpgradeLevel > 0)
                    who.EndUsingTool();
                if (!who.UsingTool)
                    _targetedSwingActive = false;
                return true;
            }
            catch
            {
                _targetedSwingActive = false;
                return false;
            }
        }

        private static void FaceTargetTile(Farmer who, Point tile)
        {
            if (who == null) return;
            int dtx = tile.X - who.TilePoint.X;
            int dty = tile.Y - who.TilePoint.Y;
            if (dtx == 0 && dty == 0)
                return;
            // Exact cardinal direction when standing orthogonally adjacent so pixel edge offsets never aim wrong!
            if (Math.Abs(dtx) + Math.Abs(dty) == 1)
            {
                if (dty < 0) who.FacingDirection = 0;
                else if (dtx > 0) who.FacingDirection = 1;
                else if (dty > 0) who.FacingDirection = 2;
                else if (dtx < 0) who.FacingDirection = 3;
                return;
            }
            who.faceGeneralDirection(new Vector2(tile.X * 64f + 32f, tile.Y * 64f + 32f));
        }

        private void TriggerTileIntent(Farmer who, Point tile, TileIntent intent)
        {
            if (intent.Kind == TileActionKind.UseTool)
            {
                if (who.isRidingHorse() || !who.CanMove)
                    return;
                int cheb = Math.Max(Math.Abs(who.TilePoint.X - tile.X), Math.Abs(who.TilePoint.Y - tile.Y));
                if (cheb > 1)
                    return;
            }

            if (intent.PreferredToolSlot >= 0 && intent.PreferredToolSlot < who.Items.Count)
            {
                if (_cfg.RestoreToolAfterAuto && who.CurrentToolIndex != intent.PreferredToolSlot && _autoToolPrevSlot < 0)
                {
                    _autoToolPrevSlot = who.CurrentToolIndex;
                    _autoToolRestoreTimer = 36;
                }
                who.CurrentToolIndex = intent.PreferredToolSlot;
            }

            FaceTargetTile(who, tile);

            if (intent.Kind == TileActionKind.UseTool)
            {
                if (!FireTargetedToolSwing(who, tile))
                    _actionPulseXFrames = 2;
            }
            else if (intent.Kind == TileActionKind.Interact)
            {
                // Directly invoke loc.checkAction ONCE with SynthesizingTapAction=true (so Game1.didPlayerJustRightClick
                // returns true identically to PC right-click!). This fixes ShippingBin, FishPond, Furniture (TV/Bed/Dresser),
                // JunimoHut, MineShaft ladders/shafts, Mailboxes, Building doors, Shops, and modded buildings cleanly in 1 tap!
                bool handled = false;
                GameLocation loc = Game1.currentLocation;
                if (IsPlayableEventActive() &&
                    Game1.activeClickableMenu == null &&
                    !Game1.dialogueUp && !Game1.fadeToBlack)
                {
                    try
                    {
                        Game1.CurrentEvent?.receiveActionPress(tile.X, tile.Y);
                        handled = Game1.dialogueUp || Game1.activeClickableMenu != null;
                    }
                    catch { }
                }
                if (!handled && loc != null &&
                    Game1.activeClickableMenu == null &&
                    !Game1.dialogueUp && !Game1.eventUp && !Game1.fadeToBlack)
                {
                    // Prioritize direct petting of unpetted FarmAnimal / Pet at target tile (works even on eggs/truffles/hay!)
                    handled = TryDirectPetAnimalOrPet(loc, who, new Vector2(tile.X * 64f + 32f, tile.Y * 64f + 32f), onlyIfNoBlockingObject: false);
                }
                if (!handled && loc != null &&
                    Game1.activeClickableMenu == null &&
                    !Game1.dialogueUp && !IsBlockingCutsceneActive() && !Game1.fadeToBlack)
                {
                    ModEntry.SynthesizingTapAction = true;
                    MouseState savedOldMouse = Game1.oldMouseState;
                    MouseState savedCurMouse = default;
                    bool patchedMouseState = false;
                    try
                    {
                        // Zero-Harmony native right-click synthesis: ensures Game1.didPlayerJustRightClick() returns true
                        // even on 0% JIT where 0Harmony.dll is a no-op AND Game1.input is SMAPI's SInputState!
                        // Fixes diagonal/direct ShippingBin, FishPond, Furniture (without ripping table decor!), Chests, Well, etc.
                        if (Game1.input != null)
                        {
                            if (!_sInputMouseStateResolved)
                            {
                                _sInputMouseStateResolved = true;
                                _sInputMouseStateField = Game1.input.GetType().GetField("<MouseState>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                            }
                            if (InputCurrentMouseStateField != null || _sInputMouseStateField != null)
                            {
                                savedCurMouse = Game1.input.GetMouseState();
                                Game1.oldMouseState = new MouseState(
                                    savedOldMouse.X, savedOldMouse.Y, savedOldMouse.ScrollWheelValue,
                                    savedOldMouse.LeftButton, savedOldMouse.MiddleButton, ButtonState.Released,
                                    savedOldMouse.XButton1, savedOldMouse.XButton2);
                                var synthRight = new MouseState(
                                    savedCurMouse.X, savedCurMouse.Y, savedCurMouse.ScrollWheelValue,
                                    savedCurMouse.LeftButton, savedCurMouse.MiddleButton, ButtonState.Pressed,
                                    savedCurMouse.XButton1, savedCurMouse.XButton2);
                                InputCurrentMouseStateField?.SetValue(Game1.input, synthRight);
                                _sInputMouseStateField?.SetValue(Game1.input, synthRight);
                                patchedMouseState = true;
                            }
                        }
                        handled = Game1.tryToCheckAt(new Vector2(tile.X, tile.Y), who);
                    }
                    catch { }
                    finally
                    {
                        if (patchedMouseState && Game1.input != null)
                        {
                            try
                            {
                                Game1.oldMouseState = savedOldMouse;
                                InputCurrentMouseStateField?.SetValue(Game1.input, savedCurMouse);
                                _sInputMouseStateField?.SetValue(Game1.input, savedCurMouse);
                            }
                            catch { }
                        }
                        ModEntry.SynthesizingTapAction = false;
                    }

                    // Seeds / Fertilizer on HoeDirt, Crab Pots on water, and placeable objects use exact-tile placement!
                    if (!handled && who.ActiveObject != null &&
                        Game1.activeClickableMenu == null && !Game1.dialogueUp && !Game1.eventUp && !Game1.fadeToBlack)
                    {
                        handled = TryPlantSeedOnTile(loc, who, tile);
                    }
                }

                // Never pulse blind ButtonA for seeds/fertilizer/placeables (ButtonA targets Farmer.GetGrabTile(),
                // causing diagonal taps on [0]/[2] to accidentally plant on facing tile [1]!) or while riding a Horse!
                if (!handled && !IsTargetedPlaceableObject(who.ActiveObject) && !who.isRidingHorse() &&
                    Game1.activeClickableMenu == null && !Game1.dialogueUp && !IsBlockingCutsceneActive() && !Game1.fadeToBlack)
                    _actionPulseAFrames = 2;
            }
        }

    }
}
