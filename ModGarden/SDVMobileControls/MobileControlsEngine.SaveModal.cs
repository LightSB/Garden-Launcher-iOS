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
        // =========================================================================
        // STARDEW-PIXEL MULTI-SLOT SAVE MENU (Replaces legacy MODS drawer!)
        // =========================================================================
        private const int SaveVisibleRows = 4;

        private void OpenSaveMenu()
        {
            _gamepadHideHud = false;
            ResetGameplayState();
            _saveMenuOpen = true;
            UpdateOverlayPauseState(ModEntry.IsNativeGardenOpen());
            _saveSwipeTouchId = -1;
            _saveSwipeMoved = false;
            var slots = _saveSlots.GetSlotsForCurrentSave(forceRefresh: true);
            _saveSelectedIdx = slots.Count > 0 ? 0 : -1;
            _saveScrollIdx = 0;
            ModEntry.ExternalInput?.SetManagedSuppressed(true);
            ModEntry.ExternalInput?.FlushFarmerMovementAndState(restoreAutoRun: false);
            try { Game1.playSound("bigSelect"); } catch { }
        }

        private void CloseSaveMenu(bool flushExternal = true)
        {
            bool wasOpen = _saveMenuOpen;
            _saveMenuOpen = false;
            UpdateOverlayPauseState(ModEntry.IsNativeGardenOpen());
            _saveSwipeTouchId = -1;
            _saveSwipeMoved = false;
            if (wasOpen && flushExternal)
            {
                ModEntry.ExternalInput?.SetManagedSuppressed(IsUiOverlayBlockingExternalInput(_lastPadObj));
                ModEntry.ExternalInput?.FlushFarmerMovementAndState(restoreAutoRun: true);
            }
        }

        private Rectangle GetSaveSlotRowRect(int visibleRowIdx)
        {
            int gap = Math.Max(6, _saveListRect.Height / 40);
            int rowH = Math.Max(36, (_saveListRect.Height - gap * (SaveVisibleRows + 1)) / SaveVisibleRows);
            int y = _saveListRect.Y + gap + visibleRowIdx * (rowH + gap);
            return new Rectangle(_saveListRect.X + gap, y, _saveListRect.Width - gap * 2, rowH);
        }

        private void UpdateSaveMenuTouches(object pad, PadBridge br, TouchCollection touches, double nowSec)
        {
            var slots = _saveSlots.GetSlotsForCurrentSave();
            int maxScroll = Math.Max(0, slots.Count - SaveVisibleRows);
            _saveScrollIdx = Math.Clamp(_saveScrollIdx, 0, maxScroll);
            if (_saveSelectedIdx >= slots.Count) _saveSelectedIdx = slots.Count - 1;

            if (touches.Count == 0)
            {
                _saveSwipeTouchId = -1;
                _saveSwipeMoved = false;
                return;
            }

            for (int i = 0; i < touches.Count; i++)
            {
                TouchLocation tl = touches[i];
                Vector2 vp = MapRawToViewport(tl.Position);
                Point pt = new Point((int)vp.X, (int)vp.Y);

                if (tl.State == TouchLocationState.Pressed)
                {
                    if (_saveCloseRect.Contains(pt) || !_savePanelRect.Contains(pt))
                    {
                        CloseSaveMenu(flushExternal: true);
                        try { Game1.playSound("bigDeSelect"); } catch { }
                        return;
                    }
                    if (_saveNewBtnRect.Contains(pt))
                    {
                        _saveSlots.BeginPendingSnapshot(br);
                        bool ok = br != null && br.TryQuickSave(out string msg);
                        if (!ok)
                        {
                            _saveSlots.CancelPendingSnapshot();
                            ShowSaveToast(br != null ? GardenLang.L("CANNOT SAVE RIGHT NOW", "KHONG THE LUU LUC NAY") : GardenLang.L("QUICKSAVE ERROR", "QUICKSAVE LOI"), nowSec);
                            try { Game1.playSound("cancel"); } catch { }
                        }
                        else
                        {
                            ShowSaveToast(GardenLang.L("SAVING NEW SLOT...", "DANG LUU BAN MOI..."), nowSec);
                            CloseSaveMenu(flushExternal: true);
                            try { Game1.playSound("coin"); } catch { }
                        }
                        return;
                    }
                    if (_saveLoadBtnRect.Contains(pt))
                    {
                        if (Context.IsMultiplayer)
                        {
                            ShowSaveToast(GardenLang.L("EXIT TO TITLE BEFORE QUICKLOAD IN CO-OP", "THOAT RA MAN HINH CHINH TRUOC KHI TAI NHANH CO-OP"), nowSec);
                            try { Game1.playSound("cancel"); } catch { }
                            return;
                        }
                        if (_saveSelectedIdx >= 0 && _saveSelectedIdx < slots.Count)
                        {
                            bool ok = _saveSlots.RestoreAndLoadSlot(slots[_saveSelectedIdx], br, out string msg);
                            ShowSaveToast(msg, nowSec);
                            if (ok)
                            {
                                CloseSaveMenu(flushExternal: true);
                                try { Game1.playSound("bigSelect"); } catch { }
                            }
                            else
                            {
                                try { Game1.playSound("cancel"); } catch { }
                            }
                        }
                        else if (br != null && br.HasQuickSave())
                        {
                            bool ok = br.TryQuickLoad(out string msg);
                            ShowSaveToast(msg, nowSec);
                            if (ok) CloseSaveMenu(flushExternal: true);
                        }
                        else
                        {
                            ShowSaveToast(GardenLang.L("SELECT A SAVE SLOT TO LOAD", "CHON 1 BAN LUU DE TAI"), nowSec);
                            try { Game1.playSound("cancel"); } catch { }
                        }
                        return;
                    }
                    if (_saveDelBtnRect.Contains(pt))
                    {
                        if (_saveSelectedIdx >= 0 && _saveSelectedIdx < slots.Count)
                        {
                            if (_saveSlots.DeleteSlot(slots[_saveSelectedIdx]))
                            {
                                var updated = _saveSlots.GetSlotsForCurrentSave();
                                _saveSelectedIdx = updated.Count > 0 ? Math.Min(_saveSelectedIdx, updated.Count - 1) : -1;
                                _saveScrollIdx = Math.Clamp(_saveScrollIdx, 0, Math.Max(0, updated.Count - SaveVisibleRows));
                                ShowSaveToast(GardenLang.L("SAVE SLOT DELETED", "DA XOA BAN LUU"), nowSec);
                                try { Game1.playSound("trashcan"); } catch { }
                            }
                        }
                        return;
                    }
                    if (_saveUpBtnRect.Contains(pt))
                    {
                        if (_saveScrollIdx > 0) { _saveScrollIdx--; try { Game1.playSound("shwip"); } catch { } }
                        return;
                    }
                    if (_saveDnBtnRect.Contains(pt))
                    {
                        if (_saveScrollIdx < maxScroll) { _saveScrollIdx++; try { Game1.playSound("shwip"); } catch { } }
                        return;
                    }
                    if (_saveListRect.Contains(pt) && _saveSwipeTouchId < 0)
                    {
                        _saveSwipeTouchId = tl.Id;
                        _saveSwipeStartY = vp.Y;
                        _saveSwipeLastY = vp.Y;
                        _saveSwipeAccumY = 0f;
                        _saveSwipeMoved = false;
                    }
                }
                else if (tl.State == TouchLocationState.Moved && tl.Id == _saveSwipeTouchId)
                {
                    float dy = vp.Y - _saveSwipeLastY;
                    _saveSwipeLastY = vp.Y;
                    if (Math.Abs(vp.Y - _saveSwipeStartY) > 18f)
                        _saveSwipeMoved = true;
                    if (_saveSwipeMoved)
                    {
                        _saveSwipeAccumY += dy;
                        float step = Math.Max(34f, _saveListRect.Height / 5f);
                        while (Math.Abs(_saveSwipeAccumY) >= step)
                        {
                            int dir = _saveSwipeAccumY > 0 ? -1 : 1;
                            _saveSwipeAccumY -= Math.Sign(_saveSwipeAccumY) * step;
                            _saveScrollIdx = Math.Clamp(_saveScrollIdx + dir, 0, maxScroll);
                        }
                    }
                }
                else if ((tl.State == TouchLocationState.Released || tl.State == TouchLocationState.Invalid) && tl.Id == _saveSwipeTouchId)
                {
                    if (!_saveSwipeMoved && _saveListRect.Contains(pt))
                    {
                        for (int r = 0; r < SaveVisibleRows; r++)
                        {
                            int idx = _saveScrollIdx + r;
                            if (idx >= slots.Count) break;
                            if (GetSaveSlotRowRect(r).Contains(pt))
                            {
                                _saveSelectedIdx = idx;
                                try { Game1.playSound("smallSelect"); } catch { }
                                break;
                            }
                        }
                    }
                    _saveSwipeTouchId = -1;
                    _saveSwipeMoved = false;
                }
            }
        }

        private void DrawStardewPixelBox(SpriteBatch sb, Rectangle r, Color fill, Color outerBorder, Color innerBorder, int px)
        {
            sb.Draw(_pixel, r, fill);
            DrawRectOutline(sb, r, px, outerBorder);
            if (r.Width > px * 4 && r.Height > px * 4)
                DrawRectOutline(sb, new Rectangle(r.X + px, r.Y + px, r.Width - px * 2, r.Height - px * 2), px, innerBorder);
        }

        private void DrawStardewPixelButton(SpriteBatch sb, Rectangle r, string text, Color fill, Color hi, Color lo, Color ink, int fontSize, int px)
        {
            sb.Draw(_pixel, r, fill);
            sb.Draw(_pixel, new Rectangle(r.X + px, r.Y + px, r.Width - px * 2, px), hi);
            sb.Draw(_pixel, new Rectangle(r.X + px, r.Bottom - px * 2, r.Width - px * 2, px), lo);
            DrawRectOutline(sb, r, px, new Color(74, 37, 17));
            _bridge?.DrawCenteredString(sb, _pixel, text, r, ink, fontSize);
        }

        private static void DrawCenteredGameText(SpriteBatch sb, Texture2D pixel, PadBridge bridge, string text, Rectangle r, Color color, float scale, int fallbackFs)
        {
            PixelUi.DrawCenteredSmallFontSafe(sb, pixel, bridge, text, r, color, scale, fallbackFs);
        }

        private void DrawSaveMenuModal(SpriteBatch sb)
        {
            int px = Math.Max(2, (int)Math.Round(_vpH / 320f));
            sb.Draw(_pixel, new Rectangle(0, 0, _vpW, _vpH), Color.Black * 0.54f);

            // Native Stardew 9-slice dialog panel (Game1.menuTexture — automatically skinned by Cat Valley UI & UI mods!)
            PixelUi.DrawNativeDialogBox(sb, _pixel, _savePanelRect, 1f, drawShadow: true);

            float fBase = Math.Clamp(_vpH / 820f, 0.72f, 1.45f);
            int titleFs = Math.Max(2, _vpH / 230);
            int btnFs = Math.Max(1, _vpH / 290);
            int rowFs = Math.Max(1, _vpH / 320);
            Color ink = Game1.textColor;

            var slots = _saveSlots.GetSlotsForCurrentSave();
            string title = GardenLang.L($"QUICKSAVE MANAGER ({slots.Count})", $"QUẢN LÝ LƯU NHANH ({slots.Count})");
            var hdrRect = new Rectangle(_savePanelRect.X + px * 8, _savePanelRect.Y + px * 4, _savePanelRect.Width - _saveCloseRect.Width - px * 18, _saveCloseRect.Height);
            DrawCenteredGameText(sb, _pixel, _bridge, title, hdrRect, ink, fBase * 1.02f, titleFs);

            PixelUi.DrawNativeCloseX(sb, _saveCloseRect, 1f);

            // Native Stardew recessed list container (Game1.mouseCursors)
            PixelUi.DrawNativeSubBox(sb, _pixel, _saveListRect, Color.White, 0.92f);

            if (slots.Count == 0)
            {
                var empty1 = new Rectangle(_saveListRect.X + px * 4, _saveListRect.Y + _saveListRect.Height / 3, _saveListRect.Width - px * 8, _saveListRect.Height / 5);
                var empty2 = new Rectangle(_saveListRect.X + px * 4, empty1.Bottom + px * 2, _saveListRect.Width - px * 8, _saveListRect.Height / 5);
                DrawCenteredGameText(sb, _pixel, _bridge, GardenLang.L("No quick-saves yet", "Chưa có bản lưu nhanh nào"), empty1, ink, fBase * 0.90f, btnFs);
                DrawCenteredGameText(sb, _pixel, _bridge, GardenLang.L("Tap '+ New Save' to create a snapshot", "Bấm '+ Lưu mới' để tạo mốc thời gian"), empty2, ink * 0.82f, fBase * 0.78f, rowFs);
            }
            else
            {
                for (int r = 0; r < SaveVisibleRows; r++)
                {
                    int idx = _saveScrollIdx + r;
                    if (idx >= slots.Count) break;
                    SaveSlotInfo slot = slots[idx];
                    Rectangle rowRect = GetSaveSlotRowRect(r);
                    bool sel = (idx == _saveSelectedIdx);

                    PixelUi.DrawNativeSubBox(sb, _pixel, rowRect, sel ? new Color(255, 240, 188) : Color.White, sel ? 1f : 0.90f);

                    int pad = px * 4;
                    int halfH = Math.Max(14, (rowRect.Height - pad * 2) / 2);
                    var topLine = new Rectangle(rowRect.X + pad, rowRect.Y + pad, rowRect.Width - pad * 2, halfH);
                    var subLine = new Rectangle(rowRect.X + pad, topLine.Bottom, rowRect.Width - pad * 2, rowRect.Height - pad * 2 - halfH);

                    string prefix = slot.IsAutoSave ? "" : $"#{slots.Count - idx} ";
                    DrawCenteredGameText(sb, _pixel, _bridge, prefix + slot.FormatHeaderLine(), topLine, ink, fBase * 0.80f, rowFs);
                    DrawCenteredGameText(sb, _pixel, _bridge, slot.FormatDetailLine(), subLine, ink * 0.84f, fBase * 0.72f, Math.Max(1, rowFs));
                }
            }

            // Native Stardew Up/Down scroll buttons (Game1.mouseCursors arrows!)
            bool canUp = _saveScrollIdx > 0;
            bool canDn = _saveScrollIdx + SaveVisibleRows < slots.Count;
            PixelUi.DrawNativeButton(sb, _pixel, _bridge, _saveUpBtnRect, null, Color.White * (canUp ? 1f : 0.50f), fBase * 0.86f, _vpH, drawShadow: false);
            PixelUi.DrawNativeButton(sb, _pixel, _bridge, _saveDnBtnRect, null, Color.White * (canDn ? 1f : 0.50f), fBase * 0.86f, _vpH, drawShadow: false);
            try
            {
                if (Game1.mouseCursors != null)
                {
                    int arrSz = Math.Max(18, Math.Min(_saveUpBtnRect.Width, _saveUpBtnRect.Height) / 2);
                    var upR = new Rectangle(_saveUpBtnRect.Center.X - arrSz / 2, _saveUpBtnRect.Center.Y - arrSz / 2, arrSz, arrSz);
                    var dnR = new Rectangle(_saveDnBtnRect.Center.X - arrSz / 2, _saveDnBtnRect.Center.Y - arrSz / 2, arrSz, arrSz);
                    sb.Draw(Game1.mouseCursors, upR, new Rectangle(421, 459, 11, 12), Color.White * (canUp ? 1f : 0.45f));
                    sb.Draw(Game1.mouseCursors, dnR, new Rectangle(421, 472, 11, 12), Color.White * (canDn ? 1f : 0.45f));
                }
            }
            catch { }

            // Native Stardew bottom action buttons (+ Lưu mới | Tải bản này | Xóa)
            bool hasSel = (_saveSelectedIdx >= 0 && _saveSelectedIdx < slots.Count);
            PixelUi.DrawNativeButton(sb, _pixel, _bridge, _saveNewBtnRect, GardenLang.L("+ New Save", "+ Lưu mới"), new Color(234, 255, 232), fBase * 0.90f, _vpH);
            PixelUi.DrawNativeButton(sb, _pixel, _bridge, _saveLoadBtnRect, GardenLang.L("Load Slot", "Tải bản này"), hasSel ? new Color(255, 246, 218) : (Color.White * 0.55f), fBase * 0.90f, _vpH);
            PixelUi.DrawNativeButton(sb, _pixel, _bridge, _saveDelBtnRect, GardenLang.L("Delete", "Xóa"), hasSel ? new Color(255, 232, 228) : (Color.White * 0.55f), fBase * 0.90f, _vpH);
        }

    }
}
