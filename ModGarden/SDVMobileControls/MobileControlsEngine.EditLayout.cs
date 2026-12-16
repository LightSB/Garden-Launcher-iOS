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
        private void ClearEditDragAndSnapState()
        {
            _editTouchId = -1;
            _editDragTarget = EditTarget.None;
            _editDragCustomId = -1;
            _editResizing = false;
            _editDragStarted = false;
            _editDragSnapshotPushed = false;
            _editBarDragged = false;
            _activeSnapGuides.Clear();
            _activeSnapGaps.Clear();
            _snappedPeerCustomIds.Clear();
            _snappedPeerTarget = EditTarget.None;
            _snapLockXValid = false;
            _snapLockYValid = false;
            _snapLockXKey = 0;
            _snapLockYKey = 0;
            _snapLastResizeKey = 0;
            _editLiveBadgeText = null;
            _editPinchActive = false;
            _editPinchIdA = -1;
            _editPinchIdB = -1;
            _editNudgeTouchId = -1;
            _editNudgeDx = 0;
            _editNudgeDy = 0;
            _editNudgeHoldFrames = 0;
        }

        private void PushEditUndoSnapshot()
        {
            if (_editUndoStack.Count >= 25)
                _editUndoStack.RemoveAt(0);
            _editUndoStack.Add(_cfg.CaptureLayoutSnapshot());
        }

        private void EnterEditLayoutMode()
        {
            _gamepadHideHud = false;
            ResetGameplayState();
            _editMode = true;
            UpdateOverlayPauseState(ModEntry.IsNativeGardenOpen());
            _keyPickerOpen = false;
            _pickerStatusText = null;
            _editUndoStack.Clear();
            _editEntrySnapshot = _cfg.CaptureLayoutSnapshot();
            ClearEditDragAndSnapState();

            if (_cfg.CustomKeys.Count > 0 && _cfg.Mode == MobileControlMode.TapToMove)
            {
                _editSelected = EditTarget.CustomKey;
                _editSelectedCustomId = _cfg.CustomKeys[0].Id;
            }
            else if (_cfg.Mode != MobileControlMode.TapToMove)
            {
                _editSelected = EditTarget.Tool;
                _editSelectedCustomId = -1;
            }
            else if (_cfg.ShowTopUtility)
            {
                _editSelected = EditTarget.TopBar;
                _editSelectedCustomId = -1;
            }
            else
            {
                _editSelected = EditTarget.None;
                _editSelectedCustomId = -1;
            }

            ModEntry.ExternalInput?.SetManagedSuppressed(true);
            ModEntry.ExternalInput?.FlushFarmerMovementAndState(restoreAutoRun: false);
            ComputeLayout(force: true);
        }

        private void ExitEditLayoutMode()
        {
            bool wasEdit = _editMode;
            _editMode = false;
            UpdateOverlayPauseState(ModEntry.IsNativeGardenOpen());
            _keyPickerOpen = false;
            _pickerStatusText = null;
            _editUndoStack.Clear();
            _editEntrySnapshot = null;
            ClearEditDragAndSnapState();
            ResetGameplayState();
            if (wasEdit)
            {
                ModEntry.ExternalInput?.SetManagedSuppressed(IsUiOverlayBlockingExternalInput(_lastPadObj));
                ModEntry.ExternalInput?.FlushFarmerMovementAndState(restoreAutoRun: true);
            }
        }

        // =========================================================================
        // DEDICATED EDIT LAYOUT MODE + MAGNETIC SNAP + SHAPE LOCK + PC KEY PICKER
        // =========================================================================
        private CustomKeyButton FindCustomKeyById(int id)
        {
            if (id <= 0) return null;
            for (int i = 0; i < _cfg.CustomKeys.Count; i++)
                if (_cfg.CustomKeys[i].Id == id) return _cfg.CustomKeys[i];
            return null;
        }

        private void RefreshEditUiModRects()
        {
            _editUiModRects.Clear();
            try
            {
                if (Game1.onScreenMenus == null) return;
                for (int i = 0; i < Game1.onScreenMenus.Count; i++)
                {
                    var m = Game1.onScreenMenus[i];
                    if (m == null || m.width < 20 || m.height < 20) continue;
                    // Skip hidden vanilla Toolbar when Vertical Mobile Toolbar is active
                    if (m is Toolbar && _cfg.VerticalToolbar) continue;
                    Vector2 tl = UiToViewport(new Point(m.xPositionOnScreen, m.yPositionOnScreen));
                    Vector2 br = UiToViewport(new Point(m.xPositionOnScreen + m.width, m.yPositionOnScreen + m.height));
                    int w = (int)Math.Round(br.X - tl.X);
                    int h = (int)Math.Round(br.Y - tl.Y);
                    if (w < 24 || h < 24 || w > (int)(_vpW * 0.72f) || h > (int)(_vpH * 0.72f))
                        continue;
                    int x = Math.Clamp((int)Math.Round(tl.X), 0, Math.Max(0, _vpW - w));
                    int y = Math.Clamp((int)Math.Round(tl.Y), 0, Math.Max(0, _vpH - h));
                    _editUiModRects.Add(new Rectangle(x, y, w, h));
                }
            }
            catch { }
        }

        private List<PeerSnapRect> BuildMagneticPeerRects(EditTarget excludeTarget, int excludeCustomId)
        {
            var peers = new List<PeerSnapRect>(24);
            for (int i = 0; i < _cfg.CustomKeys.Count; i++)
            {
                var cb = _cfg.CustomKeys[i];
                if (excludeTarget == EditTarget.CustomKey && cb.Id == excludeCustomId) continue;
                Rectangle r = GetCustomKeyRect(cb);
                if (r.Width > 0 && r.Height > 0)
                    peers.Add(new PeerSnapRect(r, EditTarget.CustomKey, cb.Id, isUiMod: false));
            }
            if (_cfg.Mode != MobileControlMode.TapToMove)
            {
                EditTarget[] std = { EditTarget.Joy, EditTarget.Tool, EditTarget.Act };
                for (int i = 0; i < std.Length; i++)
                {
                    if (std[i] == excludeTarget) continue;
                    Rectangle r = GetEditRect(std[i]);
                    if (r.Width > 0 && r.Height > 0)
                        peers.Add(new PeerSnapRect(r, std[i], -1, isUiMod: false));
                }
            }
            if (_cfg.ShowTopUtility && excludeTarget != EditTarget.TopBar && !_topBarGroupRect.IsEmpty)
                peers.Add(new PeerSnapRect(_topBarGroupRect, EditTarget.TopBar, -1, isUiMod: false));
            if (_cfg.VerticalToolbar && excludeTarget != EditTarget.Toolbar && _verticalToolbar.Bounds.Width > 0)
                peers.Add(new PeerSnapRect(_verticalToolbar.Bounds, EditTarget.Toolbar, -1, isUiMod: false));

            RefreshEditUiModRects();
            for (int i = 0; i < _editUiModRects.Count; i++)
                peers.Add(new PeerSnapRect(_editUiModRects[i], EditTarget.None, -1, isUiMod: true));

            return peers;
        }

        internal int GetMagneticDockGapPx()
        {
            return Math.Clamp((int)Math.Round(Math.Max(1, _vpH) * 0.013f), 8, 14);
        }

        internal Vector2 ApplyMagneticSnapToRect(
            float rawX,
            float rawY,
            float w,
            float h,
            List<PeerSnapRect> peers,
            out bool snappedAny)
        {
            _activeSnapGuides.Clear();
            _activeSnapGaps.Clear();
            _snappedPeerCustomIds.Clear();
            _snappedPeerTarget = EditTarget.None;
            snappedAny = false;

            if (!_cfg.LayoutMagnet)
            {
                _snapLockXValid = false;
                _snapLockYValid = false;
                return new Vector2(rawX, rawY);
            }

            float pullPx = Math.Clamp(_vpH * 0.022f, 13f, 22f);
            float breakPx = pullPx * 1.48f;
            int dockGap = GetMagneticDockGapPx();

            float bestX = rawX;
            float bestDistX = float.MaxValue;
            int bestPrioX = 99;
            int bestKeyX = 0;
            SnapGuide bestGuideX = default;
            bool hasGuideX = false;
            SnapGapBadge bestGapX = default;
            bool hasGapX = false;
            PeerSnapRect bestPeerX = default;
            bool hasPeerX = false;

            void TryCandX(float candX, int prio, int key, SnapGuide guide, bool hasGap, SnapGapBadge gap, bool hasPeer, PeerSnapRect peer)
            {
                float d = Math.Abs(rawX - candX);
                float limit = (_snapLockXValid && _snapLockXKey == key) ? breakPx : pullPx;
                if (prio == 3) limit = Math.Min(limit, 6.5f); // Soft grid only when very close
                if (d > limit) return;
                // Slightly favor continuing an active hysteresis lock unless a much closer higher-priority peer appears
                float score = d + prio * 2.2f;
                if (_snapLockXValid && _snapLockXKey == key) score -= 4.5f;
                float bestScore = bestDistX + bestPrioX * 2.2f;
                if (_snapLockXValid && _snapLockXKey == bestKeyX) bestScore -= 4.5f;
                if (score < bestScore)
                {
                    bestX = candX;
                    bestDistX = d;
                    bestPrioX = prio;
                    bestKeyX = key;
                    bestGuideX = guide;
                    hasGuideX = true;
                    bestGapX = gap;
                    hasGapX = hasGap;
                    bestPeerX = peer;
                    hasPeerX = hasPeer;
                }
            }

            float bestY = rawY;
            float bestDistY = float.MaxValue;
            int bestPrioY = 99;
            int bestKeyY = 0;
            SnapGuide bestGuideY = default;
            bool hasGuideY = false;
            SnapGapBadge bestGapY = default;
            bool hasGapY = false;
            PeerSnapRect bestPeerY = default;
            bool hasPeerY = false;

            void TryCandY(float candY, int prio, int key, SnapGuide guide, bool hasGap, SnapGapBadge gap, bool hasPeer, PeerSnapRect peer)
            {
                float d = Math.Abs(rawY - candY);
                float limit = (_snapLockYValid && _snapLockYKey == key) ? breakPx : pullPx;
                if (prio == 3) limit = Math.Min(limit, 6.5f);
                if (d > limit) return;
                float score = d + prio * 2.2f;
                if (_snapLockYValid && _snapLockYKey == key) score -= 4.5f;
                float bestScore = bestDistY + bestPrioY * 2.2f;
                if (_snapLockYValid && _snapLockYKey == bestKeyY) bestScore -= 4.5f;
                if (score < bestScore)
                {
                    bestY = candY;
                    bestDistY = d;
                    bestPrioY = prio;
                    bestKeyY = key;
                    bestGuideY = guide;
                    hasGuideY = true;
                    bestGapY = gap;
                    hasGapY = hasGap;
                    bestPeerY = peer;
                    hasPeerY = hasPeer;
                }
            }

            // Priority 1: Peer buttons + UI-Mod HUD edges (dock + center + edges)
            if (peers != null)
            {
                for (int i = 0; i < peers.Count; i++)
                {
                    var peer = peers[i];
                    Rectangle pr = peer.Rect;
                    int pTag = (i + 1) * 16;
                    SnapGuideKind alignKind = peer.IsUiMod ? SnapGuideKind.UiModEdge : SnapGuideKind.PeerAlign;
                    SnapGuideKind dockKind = peer.IsUiMod ? SnapGuideKind.UiModEdge : SnapGuideKind.PeerDock;
                    int prio = peer.IsUiMod ? 1 : 0;

                    float spanY0 = Math.Min(rawY, pr.Top);
                    float spanY1 = Math.Max(rawY + h, pr.Bottom);
                    float spanX0 = Math.Min(rawX, pr.Left);
                    float spanX1 = Math.Max(rawX + w, pr.Right);

                    // Horizontal magnetic docking (when vertically near peer)
                    float dyOverlap = Math.Abs((rawY + h * 0.5f) - pr.Center.Y);
                    if (dyOverlap <= Math.Max(h, pr.Height) * 2.4f)
                    {
                        int gapYMid = (int)((Math.Max(rawY, pr.Top) + Math.Min(rawY + h, pr.Bottom)) * 0.5f);
                        if (gapYMid <= 0 || gapYMid >= _vpH) gapYMid = pr.Center.Y;

                        float rightDockX = pr.Right + dockGap;
                        TryCandX(rightDockX, prio, pTag + 1,
                            new SnapGuide(true, rightDockX, spanY0, spanY1, dockKind),
                            true, new SnapGapBadge(new Rectangle(pr.Right, gapYMid - 10, dockGap, 20), true, $"{dockGap}"),
                            true, peer);

                        float leftDockX = pr.Left - dockGap - w;
                        TryCandX(leftDockX, prio, pTag + 2,
                            new SnapGuide(true, pr.Left - dockGap, spanY0, spanY1, dockKind),
                            true, new SnapGapBadge(new Rectangle(pr.Left - dockGap, gapYMid - 10, dockGap, 20), true, $"{dockGap}"),
                            true, peer);
                    }

                    // Horizontal alignment (Center-X, Left, Right)
                    TryCandX(pr.Center.X - w * 0.5f, prio, pTag + 3,
                        new SnapGuide(true, pr.Center.X, spanY0, spanY1, alignKind), false, default, true, peer);
                    TryCandX(pr.Left, prio, pTag + 4,
                        new SnapGuide(true, pr.Left, spanY0, spanY1, alignKind), false, default, true, peer);
                    TryCandX(pr.Right - w, prio, pTag + 5,
                        new SnapGuide(true, pr.Right, spanY0, spanY1, alignKind), false, default, true, peer);

                    // Vertical magnetic docking (when horizontally near peer)
                    float dxOverlap = Math.Abs((rawX + w * 0.5f) - pr.Center.X);
                    if (dxOverlap <= Math.Max(w, pr.Width) * 2.4f)
                    {
                        int gapXMid = (int)((Math.Max(rawX, pr.Left) + Math.Min(rawX + w, pr.Right)) * 0.5f);
                        if (gapXMid <= 0 || gapXMid >= _vpW) gapXMid = pr.Center.X;

                        float belowDockY = pr.Bottom + dockGap;
                        TryCandY(belowDockY, prio, pTag + 6,
                            new SnapGuide(false, belowDockY, spanX0, spanX1, dockKind),
                            true, new SnapGapBadge(new Rectangle(gapXMid - 14, pr.Bottom, 28, dockGap), false, $"{dockGap}"),
                            true, peer);

                        float aboveDockY = pr.Top - dockGap - h;
                        TryCandY(aboveDockY, prio, pTag + 7,
                            new SnapGuide(false, pr.Top - dockGap, spanX0, spanX1, dockKind),
                            true, new SnapGapBadge(new Rectangle(gapXMid - 14, pr.Top - dockGap, 28, dockGap), false, $"{dockGap}"),
                            true, peer);
                    }

                    // Vertical alignment (Center-Y, Top, Bottom)
                    TryCandY(pr.Center.Y - h * 0.5f, prio, pTag + 8,
                        new SnapGuide(false, pr.Center.Y, spanX0, spanX1, alignKind), false, default, true, peer);
                    TryCandY(pr.Top, prio, pTag + 9,
                        new SnapGuide(false, pr.Top, spanX0, spanX1, alignKind), false, default, true, peer);
                    TryCandY(pr.Bottom - h, prio, pTag + 10,
                        new SnapGuide(false, pr.Bottom, spanX0, spanX1, alignKind), false, default, true, peer);
                }
            }

            // Priority 2: Screen Center & Safe-Area Margins
            float safeL = Math.Max(10, _safeLeftPx + 8);
            float safeR = Math.Max(safeL + 40, _vpW - Math.Max(10, _safeRightPx + 8));
            float safeT = Math.Max(8, _safeTopPx + 8);
            float safeB = Math.Max(safeT + 40, _vpH - Math.Max(10, _safeBottomPx + 8));

            TryCandX(_vpW * 0.5f - w * 0.5f, 1, 9001, new SnapGuide(true, _vpW * 0.5f, 0, _vpH, SnapGuideKind.ScreenCenter), false, default, false, default);
            TryCandX(safeL, 2, 9002, new SnapGuide(true, safeL, safeT, safeB, SnapGuideKind.SafeMargin), false, default, false, default);
            TryCandX(safeR - w, 2, 9003, new SnapGuide(true, safeR, safeT, safeB, SnapGuideKind.SafeMargin), false, default, false, default);

            TryCandY(_vpH * 0.5f - h * 0.5f, 1, 9011, new SnapGuide(false, _vpH * 0.5f, 0, _vpW, SnapGuideKind.ScreenCenter), false, default, false, default);
            TryCandY(safeT, 2, 9012, new SnapGuide(false, safeT, safeL, safeR, SnapGuideKind.SafeMargin), false, default, false, default);
            TryCandY(safeB - h, 2, 9013, new SnapGuide(false, safeB, safeL, safeR, SnapGuideKind.SafeMargin), false, default, false, default);

            // Priority 3: Gentle soft-grid fallback in open space (4.5px pull so free dragging stays silky smooth)
            float gridStep = Math.Max(16f, (float)Math.Round(_vpH / 34f));
            if (!hasGuideX)
            {
                float gx = (float)Math.Round(rawX / gridStep) * gridStep;
                if (Math.Abs(rawX - gx) <= 4.5f)
                {
                    TryCandX(gx, 3, 9500 + (int)Math.Round(gx), default, false, default, false, default);
                    hasGuideX = false; // Don't clutter screen with lines for soft grid
                }
            }
            if (!hasGuideY)
            {
                float gy = (float)Math.Round(rawY / gridStep) * gridStep;
                if (Math.Abs(rawY - gy) <= 4.5f)
                {
                    TryCandY(gy, 3, 9600 + (int)Math.Round(gy), default, false, default, false, default);
                    hasGuideY = false;
                }
            }

            // Hysteresis state + crisp native haptic click on new magnetic lock!
            bool lockXChanged = false;
            if (bestKeyX != 0 && bestPrioX <= 2)
            {
                if (!_snapLockXValid || _snapLockXKey != bestKeyX)
                    lockXChanged = true;
                _snapLockXValid = true;
                _snapLockXKey = bestKeyX;
                _snapLockXVal = bestX;
                snappedAny = true;
                if (hasGuideX) _activeSnapGuides.Add(bestGuideX);
                if (hasGapX) _activeSnapGaps.Add(bestGapX);
                if (hasPeerX)
                {
                    if (bestPeerX.CustomId > 0) _snappedPeerCustomIds.Add(bestPeerX.CustomId);
                    else if (bestPeerX.Target != EditTarget.None) _snappedPeerTarget = bestPeerX.Target;
                }
            }
            else
            {
                _snapLockXValid = false;
                _snapLockXKey = 0;
            }

            bool lockYChanged = false;
            if (bestKeyY != 0 && bestPrioY <= 2)
            {
                if (!_snapLockYValid || _snapLockYKey != bestKeyY)
                    lockYChanged = true;
                _snapLockYValid = true;
                _snapLockYKey = bestKeyY;
                _snapLockYVal = bestY;
                snappedAny = true;
                if (hasGuideY) _activeSnapGuides.Add(bestGuideY);
                if (hasGapY) _activeSnapGaps.Add(bestGapY);
                if (hasPeerY)
                {
                    if (bestPeerY.CustomId > 0) _snappedPeerCustomIds.Add(bestPeerY.CustomId);
                    else if (bestPeerY.Target != EditTarget.None) _snappedPeerTarget = bestPeerY.Target;
                }
            }
            else
            {
                _snapLockYValid = false;
                _snapLockYKey = 0;
            }

            if (lockXChanged || lockYChanged)
                ModEntry.TriggerNativeHaptic(0);

            return new Vector2(bestX, bestY);
        }

        private void ApplyMagneticResizeSnap(CustomKeyButton activeKey, ref float visW, ref float visH, out string tag)
        {
            tag = null;
            if (!_cfg.LayoutMagnet || activeKey == null)
                return;

            const float tol = 10f;
            int snapKey = 0;

            if (activeKey.Shape == 1 || activeKey.Shape == 2)
            {
                float side = (visW + visH) * 0.5f;
                float bestSide = side;
                float bestD = tol + 1f;
                for (int i = 0; i < _cfg.CustomKeys.Count; i++)
                {
                    var o = _cfg.CustomKeys[i];
                    if (o.Id == activeKey.Id) continue;
                    Rectangle r = GetCustomKeyRect(o);
                    float refSide = (o.Shape == 1 || o.Shape == 2) ? r.Height : Math.Min(r.Width, r.Height);
                    float d = Math.Abs(side - refSide);
                    if (d <= tol && d < bestD)
                    {
                        bestD = d;
                        bestSide = refSide;
                        snapKey = 1000 + o.Id;
                        tag = "=" + o.Label;
                        _snappedPeerCustomIds.Add(o.Id);
                    }
                }
                visW = bestSide;
                visH = bestSide;
            }
            else
            {
                float bestW = visW, bestDW = tol + 1f;
                float bestH = visH, bestDH = tol + 1f;
                for (int i = 0; i < _cfg.CustomKeys.Count; i++)
                {
                    var o = _cfg.CustomKeys[i];
                    if (o.Id == activeKey.Id) continue;
                    Rectangle r = GetCustomKeyRect(o);
                    float dw = Math.Abs(visW - r.Width);
                    if (dw <= tol && dw < bestDW) { bestDW = dw; bestW = r.Width; snapKey |= (1 << 1) | (o.Id << 4); _snappedPeerCustomIds.Add(o.Id); }
                    float dh = Math.Abs(visH - r.Height);
                    if (dh <= tol && dh < bestDH) { bestDH = dh; bestH = r.Height; snapKey |= (1 << 2) | (o.Id << 10); _snappedPeerCustomIds.Add(o.Id); }
                }
                visW = bestW;
                visH = bestH;
                if (Math.Abs(visW - visH) <= 8f)
                {
                    float sq = (visW + visH) * 0.5f;
                    visW = sq;
                    visH = sq;
                    snapKey = 777;
                    tag = "1:1";
                }
                else if (snapKey != 0)
                {
                    tag = GardenLang.L("MATCH", "KHOP");
                }
            }

            if (snapKey != 0 && snapKey != _snapLastResizeKey)
                ModEntry.TriggerNativeHaptic(0);
            _snapLastResizeKey = snapKey;
        }

        private void SetCustomKeyFromVpRect(CustomKeyButton b, float visX, float visY, float visW, float visH)
        {
            if (b == null || _vpW <= 0 || _vpH <= 0) return;
            float sc = Math.Max(0.65f, _cfg.EffectivePcKeyScale);
            float maxVisW = _vpW * 0.35f;
            float maxVisH = _vpH * 0.45f;

            if (b.Shape == 1 || b.Shape == 2)
            {
                float maxSide = Math.Min(maxVisW, maxVisH);
                float side = Math.Clamp((visW + visH) * 0.5f, 34f, maxSide);
                visW = side;
                visH = side;
                visX = Math.Clamp(visX, 2f, Math.Max(2f, _vpW - side - 2f));
                visY = Math.Clamp(visY, 2f, Math.Max(2f, _vpH - side - 2f));

                float baseSide = Math.Clamp(side / sc, 36f, Math.Min(_vpW * 0.35f, _vpH * 0.45f));
                float cx = visX + side * 0.5f;
                float cy = visY + side * 0.5f;
                b.H = Math.Clamp(baseSide / _vpH, 0.045f, 0.45f);
                b.W = Math.Clamp(baseSide / _vpW, 0.025f, 0.35f);
                b.X = Math.Clamp((cx - baseSide * 0.5f) / _vpW, 0.0f, Math.Max(0.001f, 1.0f - b.W));
                b.Y = Math.Clamp((cy - baseSide * 0.5f) / _vpH, 0.0f, Math.Max(0.001f, 1.0f - b.H));
                return;
            }

            visW = Math.Clamp(visW, 34f, maxVisW);
            visH = Math.Clamp(visH, 34f, maxVisH);
            visX = Math.Clamp(visX, 2f, Math.Max(2f, _vpW - visW - 2f));
            visY = Math.Clamp(visY, 2f, Math.Max(2f, _vpH - visH - 2f));

            float baseW = Math.Clamp(visW / sc, 36f, _vpW * 0.35f);
            float baseH = Math.Clamp(visH / sc, 36f, _vpH * 0.45f);
            float rcx = visX + visW * 0.5f;
            float rcy = visY + visH * 0.5f;
            b.W = Math.Clamp(baseW / _vpW, 0.025f, 0.35f);
            b.H = Math.Clamp(baseH / _vpH, 0.045f, 0.45f);
            b.X = Math.Clamp((rcx - baseW * 0.5f) / _vpW, 0.0f, Math.Max(0.001f, 1.0f - b.W));
            b.Y = Math.Clamp((rcy - baseH * 0.5f) / _vpH, 0.0f, Math.Max(0.001f, 1.0f - b.H));
        }

        // Moving a key must never round its saved dimensions through the resize path.
        private void MoveCustomKeyToVpPos(CustomKeyButton b, float visX, float visY)
        {
            if (b == null || _vpW <= 0 || _vpH <= 0) return;
            Rectangle r = GetCustomKeyRect(b);
            float baseW = b.Shape == 0 ? Math.Max(1f, b.W * _vpW) : Math.Max(36f, b.H * _vpH);
            float baseH = b.Shape == 0 ? Math.Max(1f, b.H * _vpH) : baseW;
            visX = Math.Clamp(visX, 2f, Math.Max(2f, _vpW - r.Width - 2f));
            visY = Math.Clamp(visY, 2f, Math.Max(2f, _vpH - r.Height - 2f));
            b.X = Math.Clamp((visX + r.Width / 2 - baseW * 0.5f) / _vpW, 0f, Math.Max(0f, 1f - baseW / _vpW));
            b.Y = Math.Clamp((visY + r.Height / 2 - baseH * 0.5f) / _vpH, 0f, Math.Max(0f, 1f - baseH / _vpH));
        }

        private void ApplyAutoSetupLayout()
        {
            PushEditUndoSnapshot();
            ClearEditDragAndSnapState();
            ComputeLayout(force: true);
            RefreshEditUiModRects();
            int gap = Math.Max(6, _vpH / 100);
            int safeL = Math.Max(gap, _safeLeftPx + gap);
            int safeR = _vpW - Math.Max(gap, _safeRightPx + gap);
            int safeT = Math.Max(gap, _safeTopPx + gap);
            int safeB = _vpH - Math.Max(gap, _safeBottomPx + gap);
            int controlsL = safeL;
            int controlsR = safeR;
            if (_cfg.VerticalToolbar && !_verticalToolbar.Bounds.IsEmpty)
            {
                if (_cfg.ToolbarSide == 0) controlsL = Math.Max(controlsL, _verticalToolbar.Bounds.Right + gap);
                else controlsR = Math.Min(controlsR, _verticalToolbar.Bounds.Left - gap);
            }

            _cfg.TopBarX = Math.Clamp((controlsL + 4f) / Math.Max(1, _vpW), 0.01f, 0.85f);
            _cfg.TopBarY = Math.Clamp((safeT + 4f) / Math.Max(1, _vpH), 0.005f, 0.90f);

            if (_cfg.Mode != MobileControlMode.TapToMove)
            {
                // Compact corner controls leave the center free for the game and PC key rows.
                _cfg.InvJoyW = 0.23f; _cfg.InvJoyH = 0.30f;
                _cfg.InvToolW = 0.075f; _cfg.InvToolH = 0.22f;
                _cfg.InvActW = 0.075f; _cfg.InvActH = 0.22f;
                _cfg.VisJoyR = 0.13f;
                _cfg.VisToolR = 0.075f;
                _cfg.VisActR = 0.075f;
                ComputeLayout(force: true);

                void PlaceControl(EditTarget target, int x, int y)
                {
                    Rectangle r = GetEditRect(target);
                    EditTarget logical = target;
                    if (_cfg.SwapRightButtons && target == EditTarget.Tool) logical = EditTarget.Act;
                    else if (_cfg.SwapRightButtons && target == EditTarget.Act) logical = EditTarget.Tool;
                    if (IsInvisibleBarMode)
                    {
                        float nx = (_cfg.LeftHandedMobile ? _vpW - x - r.Width : x) / (float)_vpW;
                        float ny = y / (float)_vpH;
                        if (logical == EditTarget.Joy) { _cfg.InvJoyX = nx; _cfg.InvJoyY = ny; }
                        else if (logical == EditTarget.Tool) { _cfg.InvToolX = nx; _cfg.InvToolY = ny; }
                        else { _cfg.InvActX = nx; _cfg.InvActY = ny; }
                    }
                    else
                    {
                        float cx = (x + r.Width * 0.5f) / _vpW;
                        float cy = Math.Clamp((y + r.Height * 0.5f) / _vpH, 0.08f, 0.95f);
                        if (_cfg.LeftHandedMobile) cx = 1f - cx;
                        if (logical == EditTarget.Joy) { _cfg.VisJoyX = cx; _cfg.VisJoyY = cy; }
                        else if (logical == EditTarget.Tool) { _cfg.VisToolX = cx; _cfg.VisToolY = cy; }
                        else { _cfg.VisActX = cx; _cfg.VisActY = cy; }
                    }
                }

                Rectangle joy = GetEditRect(EditTarget.Joy);
                Rectangle tool = GetEditRect(EditTarget.Tool);
                Rectangle act = GetEditRect(EditTarget.Act);
                int bottom = Math.Min(safeB, (int)(_vpH * 0.985f));
                bool leftHanded = _cfg.LeftHandedMobile;
                PlaceControl(EditTarget.Joy, leftHanded ? controlsR - joy.Width : controlsL, bottom - joy.Height);
                int outerW = _cfg.SwapRightButtons ? tool.Width : act.Width;
                int outerX = leftHanded ? controlsL : controlsR - outerW;
                int innerX = leftHanded ? outerX + outerW + gap : outerX - gap - (_cfg.SwapRightButtons ? act.Width : tool.Width);
                PlaceControl(EditTarget.Tool, _cfg.SwapRightButtons ? outerX : innerX, bottom - tool.Height);
                PlaceControl(EditTarget.Act, _cfg.SwapRightButtons ? innerX : outerX, bottom - act.Height);
            }
            ComputeLayout(force: true);

            var occupied = new List<Rectangle>(_editUiModRects);
            if (_cfg.ShowTopUtility) occupied.Add(_topBarGroupRect);
            if (_cfg.VerticalToolbar && !_verticalToolbar.Bounds.IsEmpty) occupied.Add(_verticalToolbar.Bounds);
            // Reserve the clock area even while its native HUD menu is temporarily hidden.
            int clockW = Math.Max(215, (int)(_vpW * 0.21f));
            occupied.Add(new Rectangle(Math.Max(safeL, controlsR - clockW), safeT, clockW, Math.Max(96, (int)(_vpH * 0.25f))));
            if (_cfg.Mode != MobileControlMode.TapToMove)
            {
                occupied.Add(GetEditRect(EditTarget.Joy));
                occupied.Add(GetEditRect(EditTarget.Tool));
                occupied.Add(GetEditRect(EditTarget.Act));
            }

            GetMenuPillNormalizedSize(out float normW, out float normH);
            for (int i = 0; i < _cfg.CustomKeys.Count; i++)
            {
                CustomKeyButton key = _cfg.CustomKeys[i];
                key.Shape = 0;
                key.W = normW;
                key.H = normH;
                Rectangle keyRect = GetCustomKeyRect(key);
                bool placed = false;
                // First keep clean rows, then inspect finer rows around irregular UI-mod widgets.
                for (int pass = 0; pass < 2 && !placed; pass++)
                {
                    int rowStep = pass == 0 ? keyRect.Height + gap : 1;
                    for (int y = safeT; y + keyRect.Height <= safeB && !placed; y += rowStep)
                    {
                        int x = safeL;
                        while (x + keyRect.Width <= safeR)
                        {
                            Rectangle candidate = new Rectangle(x, y, keyRect.Width, keyRect.Height);
                            int nextX = x;
                            for (int j = 0; j < occupied.Count; j++)
                            {
                                Rectangle blocker = occupied[j];
                                blocker.Inflate(gap, gap);
                                if (candidate.Intersects(blocker)) nextX = Math.Max(nextX, blocker.Right);
                            }
                            if (nextX == x)
                            {
                                MoveCustomKeyToVpPos(key, x, y);
                                Rectangle actual = GetCustomKeyRect(key);
                                // Scaling and viewport clamping may shift the requested position.
                                if (actual.Left < safeL || actual.Top < safeT) { x++; continue; }
                                if (actual.Right > safeR || actual.Bottom > safeB) break;
                                for (int j = 0; j < occupied.Count; j++)
                                {
                                    Rectangle blocker = occupied[j];
                                    blocker.Inflate(gap, gap);
                                    if (actual.Intersects(blocker)) nextX = Math.Max(nextX, blocker.Right);
                                }
                                if (nextX == x)
                                {
                                    occupied.Add(actual);
                                    placed = true;
                                    break;
                                }
                            }
                            x = nextX;
                        }
                    }
                }
                if (!placed)
                {
                    // Keep a valid prior layout when UI widgets leave no room for every key.
                    _cfg.RestoreLayoutSnapshot(_editUndoStack[_editUndoStack.Count - 1]);
                    ComputeLayout(force: true);
                    _editLiveBadgeAnchor = _editToolbarRect;
                    _editLiveBadgeText = GardenLang.L("No free room", "Không đủ chỗ");
                    ModEntry.TriggerNativeHaptic(0);
                    return;
                }
            }
            ComputeLayout(force: true);
            _editLiveBadgeAnchor = _editToolbarRect;
            _editLiveBadgeText = GardenLang.L("Auto Layout", "Đã tự xếp");
            ModEntry.TriggerNativeHaptic(2);
            try { Game1.playSound("smallSelect"); } catch { }
        }

        internal void CycleCustomKeyShape(int customId)
        {
            var b = FindCustomKeyById(customId);
            if (b == null) return;
            PushEditUndoSnapshot();
            Rectangle cur = GetCustomKeyRect(b);
            int nextShape = (b.Shape + 1) % 3; // 0=Rect -> 1=Square -> 2=Circle -> 0=Rect
            b.Shape = nextShape;
            if (nextShape == 1 || nextShape == 2)
            {
                float side = Math.Clamp((cur.Width + cur.Height) * 0.5f, 36f, Math.Min(_vpW * 0.35f, _vpH * 0.45f));
                SetCustomKeyFromVpRect(b, cur.Center.X - side * 0.5f, cur.Center.Y - side * 0.5f, side, side);
            }
            else
            {
                // Switching back to Rectangle keeps clean slightly-wider pill proportion if it was a tiny square
                float rw = Math.Max(cur.Width, Math.Min(_vpW * 0.35f, cur.Height * 1.18f));
                float rh = cur.Height;
                SetCustomKeyFromVpRect(b, cur.Center.X - rw * 0.5f, cur.Center.Y - rh * 0.5f, rw, rh);
            }
            ComputeLayout(force: true);
            ModEntry.TriggerNativeHaptic(1);
            try { Game1.playSound("smallSelect"); } catch { }
        }

        internal void MatchAllCustomKeySizes(int sourceCustomId)
        {
            var src = FindCustomKeyById(sourceCustomId);
            if (src == null) return;
            PushEditUndoSnapshot();
            Rectangle srcR = GetCustomKeyRect(src);

            if (_cfg.CustomKeys.Count <= 1)
            {
                // Single key -> quick 1:1 balanced sizing
                float side = Math.Clamp((srcR.Width + srcR.Height) * 0.5f, 40f, Math.Min(_vpW * 0.35f, _vpH * 0.45f));
                SetCustomKeyFromVpRect(src, srcR.Center.X - side * 0.5f, srcR.Center.Y - side * 0.5f, side, side);
            }
            else
            {
                for (int i = 0; i < _cfg.CustomKeys.Count; i++)
                {
                    var o = _cfg.CustomKeys[i];
                    if (o.Id == src.Id) continue;
                    Rectangle or = GetCustomKeyRect(o);
                    o.Shape = src.Shape;
                    SetCustomKeyFromVpRect(o, or.Center.X - srcR.Width * 0.5f, or.Center.Y - srcR.Height * 0.5f, srcR.Width, srcR.Height);
                }
            }
            ComputeLayout(force: true);
            ModEntry.TriggerNativeHaptic(2);
            try { Game1.playSound("coin"); } catch { }
        }

        internal void TidyAlignCustomKeys()
        {
            if (_cfg.CustomKeys.Count < 2) return;
            PushEditUndoSnapshot();
            int gap = GetMagneticDockGapPx();
            float safeL = Math.Max(10, _safeLeftPx + 8);
            float safeR = Math.Max(safeL + 80, _vpW - Math.Max(10, _safeRightPx + 8));
            float safeT = Math.Max(8, _safeTopPx + 8);
            float safeB = Math.Max(safeT + 80, _vpH - Math.Max(10, _safeBottomPx + 8));

            var entries = new List<(CustomKeyButton Btn, Rectangle Rect)>(_cfg.CustomKeys.Count);
            float sumW = 0f, sumH = 0f;
            for (int i = 0; i < _cfg.CustomKeys.Count; i++)
            {
                var b = _cfg.CustomKeys[i];
                var r = GetCustomKeyRect(b);
                entries.Add((b, r));
                sumW += r.Width;
                sumH += r.Height;
            }
            float avgW = sumW / entries.Count;
            float avgH = sumH / entries.Count;

            // Detect if user arranged them mostly as a single vertical column vs horizontal rows
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < entries.Count; i++)
            {
                var c = entries[i].Rect.Center;
                if (c.X < minX) minX = c.X;
                if (c.X > maxX) maxX = c.X;
                if (c.Y < minY) minY = c.Y;
                if (c.Y > maxY) maxY = c.Y;
            }

            if ((maxX - minX) <= avgW * 0.85f && (maxY - minY) > avgH * 0.8f)
            {
                // Vertical column tidy!
                entries.Sort((a, b) => a.Rect.Center.Y.CompareTo(b.Rect.Center.Y));
                float avgCx = 0f;
                for (int i = 0; i < entries.Count; i++) avgCx += entries[i].Rect.Center.X;
                avgCx /= entries.Count;

                float totalH = 0f;
                for (int i = 0; i < entries.Count; i++) totalH += entries[i].Rect.Height + (i > 0 ? gap : 0);
                float startY = Math.Clamp(entries[0].Rect.Top, safeT, Math.Max(safeT, safeB - totalH));
                float curY = startY;
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    float nx = Math.Clamp(avgCx - e.Rect.Width * 0.5f, safeL, Math.Max(safeL, safeR - e.Rect.Width));
                    MoveCustomKeyToVpPos(e.Btn, nx, curY);
                    curY += e.Rect.Height + gap;
                }
            }
            else
            {
                // Cluster into horizontal rows (within 0.72 * avgH) and neatly pack each row with exact magnetic gap!
                entries.Sort((a, b) => a.Rect.Center.Y.CompareTo(b.Rect.Center.Y));
                var rows = new List<List<(CustomKeyButton Btn, Rectangle Rect)>>();
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    if (rows.Count == 0 || Math.Abs(e.Rect.Center.Y - rows[rows.Count - 1][0].Rect.Center.Y) > avgH * 0.72f)
                        rows.Add(new List<(CustomKeyButton, Rectangle)> { e });
                    else
                        rows[rows.Count - 1].Add(e);
                }

                float prevRowBottom = -1f;
                for (int ri = 0; ri < rows.Count; ri++)
                {
                    var row = rows[ri];
                    row.Sort((a, b) => a.Rect.Center.X.CompareTo(b.Rect.Center.X));
                    float avgCy = 0f;
                    float rowTotalW = 0f;
                    float rowMaxH = 0f;
                    for (int j = 0; j < row.Count; j++)
                    {
                        avgCy += row[j].Rect.Center.Y;
                        rowTotalW += row[j].Rect.Width + (j > 0 ? gap : 0);
                        if (row[j].Rect.Height > rowMaxH) rowMaxH = row[j].Rect.Height;
                    }
                    avgCy /= row.Count;
                    if (prevRowBottom > 0f && (avgCy - rowMaxH * 0.5f) < prevRowBottom + gap)
                        avgCy = prevRowBottom + gap + rowMaxH * 0.5f;
                    avgCy = Math.Clamp(avgCy, safeT + rowMaxH * 0.5f, Math.Max(safeT + rowMaxH * 0.5f, safeB - rowMaxH * 0.5f));

                    float startX = Math.Clamp(row[0].Rect.Left, safeL, Math.Max(safeL, safeR - rowTotalW));
                    float curX = startX;
                    for (int j = 0; j < row.Count; j++)
                    {
                        var e = row[j];
                        float ny = avgCy - e.Rect.Height * 0.5f;
                        MoveCustomKeyToVpPos(e.Btn, curX, ny);
                        curX += e.Rect.Width + gap;
                    }
                    prevRowBottom = avgCy + rowMaxH * 0.5f;
                }
            }

            ComputeLayout(force: true);
            ModEntry.TriggerNativeHaptic(2);
            try { Game1.playSound("coin"); } catch { }
        }

        private void ApplySelectedNudge(int dxPx, int dyPx, bool pushUndo)
        {
            if (_editSelected == EditTarget.None || (dxPx == 0 && dyPx == 0)) return;
            if (pushUndo) PushEditUndoSnapshot();
            float dx = dxPx / Math.Max(1f, _vpW);
            float dy = dyPx / Math.Max(1f, _vpH);

            if (_editSelected == EditTarget.CustomKey)
            {
                var b = FindCustomKeyById(_editSelectedCustomId);
                if (b != null)
                {
                    Rectangle r = GetCustomKeyRect(b);
                    MoveCustomKeyToVpPos(b, r.X + dxPx, r.Y + dyPx);
                }
            }
            else if (_editSelected == EditTarget.Toolbar)
            {
                if (dxPx != 0) _cfg.ToolbarSide = dxPx > 0 ? 1 : 0;
                if (dyPx != 0) _cfg.ToolbarY = Math.Clamp(_cfg.ToolbarY + dy * 1.4f, 0.0f, 1.0f);
            }
            else if (_editSelected == EditTarget.TopBar)
            {
                _cfg.TopBarX = Math.Clamp(_cfg.TopBarX + dx, 0.01f, 0.85f);
                _cfg.TopBarY = Math.Clamp(_cfg.TopBarY + dy, 0.005f, 0.90f);
            }
            else
            {
                ApplyStandardControlDelta(_editSelected, resize: false, new Vector2(dxPx, dyPx));
            }
            ComputeLayout(force: true);
            ModEntry.TriggerNativeHaptic(0);
        }

        private void ApplySelectedSizeStep(int sign)
        {
            if (_editSelected == EditTarget.None || sign == 0) return;
            PushEditUndoSnapshot();
            float factor = sign > 0 ? 1.07f : (1f / 1.07f);

            if (_editSelected == EditTarget.CustomKey)
            {
                var b = FindCustomKeyById(_editSelectedCustomId);
                if (b != null)
                {
                    Rectangle r = GetCustomKeyRect(b);
                    float nw = r.Width * factor;
                    float nh = r.Height * factor;
                    if (b.Shape == 1 || b.Shape == 2) { float s = (nw + nh) * 0.5f; nw = s; nh = s; }
                    SetCustomKeyFromVpRect(b, r.Center.X - nw * 0.5f, r.Center.Y - nh * 0.5f, nw, nh);
                }
            }
            else if (_editSelected == EditTarget.Toolbar)
            {
                _cfg.ToolbarSize = Math.Clamp(_cfg.ToolbarSize + sign * 0.06f, 0.55f, 1.50f);
            }
            else if (_editSelected == EditTarget.TopBar)
            {
                _cfg.HudScale = Math.Clamp(_cfg.HudScale + sign * 0.06f, 0.65f, 1.50f);
            }
            else
            {
                float stepPx = sign * Math.Max(8f, Math.Min(_vpW, _vpH) * 0.025f);
                ApplyStandardControlDelta(_editSelected, resize: true, new Vector2(stepPx, stepPx));
            }
            ComputeLayout(force: true);
            ModEntry.TriggerNativeHaptic(1);
            try { Game1.playSound("smallSelect"); } catch { }
        }

        private void UpdateEditLayoutTouches(TouchCollection touches)
        {
            if (touches.Count == 0)
            {
                // Bug #39: Do NOT auto-save to disk during Edit Layout (only Save button persists; Cancel restores _editEntrySnapshot!)
                ClearEditDragAndSnapState();
                return;
            }

            // 1. Rapid Multi-Add PC Key Picker Modal
            if (_keyPickerOpen)
            {
                for (int i = 0; i < touches.Count; i++)
                {
                    TouchLocation tl = touches[i];
                    if (tl.State != TouchLocationState.Pressed) continue;
                    Vector2 vp = MapRawToViewport(tl.Position);
                    Point pt = new Point((int)vp.X, (int)vp.Y);

                    if (_pickerCloseRect.Contains(pt) || _pickerDoneRect.Contains(pt) || !_pickerPanelRect.Contains(pt))
                    {
                        _keyPickerOpen = false;
                        _pickerStatusText = null;
                        _editTouchId = tl.Id;
                        _editDragTarget = EditTarget.None;
                        try { Game1.playSound("smallSelect"); } catch { }
                        return;
                    }

                    for (int k = 0; k < PcKeyCatalog.Length; k++)
                    {
                        Rectangle cell = GetKeyPickerCellRect(k);
                        if (cell.Contains(pt))
                        {
                            var kc = PcKeyCatalog[k];
                            if (_cfg.CustomKeys.Count >= 16)
                            {
                                _pickerStatusText = GardenLang.L("Max 16 keys reached!", "Đã đạt tối đa 16 phím!");
                                try { Game1.playSound("cancel"); } catch { }
                                return;
                            }
                            PushEditUndoSnapshot();
                            int anchorId = (_editSelected == EditTarget.CustomKey) ? _editSelectedCustomId : -1;
                            GetMenuPillNormalizedSize(out float normW, out float normH);
                            var added = _cfg.AddCustomKey(kc.Label, (int)kc.Key, anchorId, normW, normH, save: false, viewportW: _vpW, viewportH: _vpH);
                            if (added != null)
                            {
                                _editSelected = EditTarget.CustomKey;
                                _editSelectedCustomId = added.Id;
                                _pickerStatusText = GardenLang.L(
                                    $"Added {added.Label} ({_cfg.CustomKeys.Count}/16) — tap more or Done",
                                    $"Đã thêm {added.Label} ({_cfg.CustomKeys.Count}/16) — chạm thêm hoặc Xong");
                                ComputeLayout(force: true);
                                ModEntry.TriggerNativeHaptic(1);
                                try { Game1.playSound("coin"); } catch { }
                            }
                            else
                            {
                                _editUndoStack.RemoveAt(_editUndoStack.Count - 1);
                                _pickerStatusText = GardenLang.L("No free room for another key", "Khong du cho them phim");
                                try { Game1.playSound("cancel"); } catch { }
                            }
                            return;
                        }
                    }
                }
                return;
            }

            // 2. Two-Finger Pinch-to-Resize on currently selected element (outside toolbar & inspector!)
            {
                bool canPinch = _editSelected != EditTarget.None && _editSelected != EditTarget.EditMenuBar;
                int activeCount = 0;
                TouchLocation first0 = default, first1 = default;
                bool foundA = false, foundB = false;
                TouchLocation pinchA = default, pinchB = default;

                for (int i = 0; i < touches.Count; i++)
                {
                    var tl = touches[i];
                    if (tl.State == TouchLocationState.Pressed || tl.State == TouchLocationState.Moved)
                    {
                        if (activeCount == 0) first0 = tl;
                        else if (activeCount == 1) first1 = tl;
                        activeCount++;

                        if (_editPinchActive)
                        {
                            if (tl.Id == _editPinchIdA) { pinchA = tl; foundA = true; }
                            else if (tl.Id == _editPinchIdB) { pinchB = tl; foundB = true; }
                        }
                    }
                }

                if (_editPinchActive)
                {
                    if (!canPinch || !foundA || !foundB || _editPinchStartDist <= 10f)
                    {
                        ClearEditDragAndSnapState();
                        return;
                    }
                    Vector2 p0 = MapRawToViewport(pinchA.Position);
                    Vector2 p1 = MapRawToViewport(pinchB.Position);
                    float dist = Vector2.Distance(p0, p1);
                    float ratio = Math.Clamp(dist / _editPinchStartDist, 0.40f, 2.60f);
                    _snappedPeerCustomIds.Clear();
                    if (_editSelected == EditTarget.CustomKey)
                    {
                        var cb = FindCustomKeyById(_editSelectedCustomId);
                        if (cb != null)
                        {
                            float nw = _editPinchBaseW * ratio;
                            float nh = _editPinchBaseH * ratio;
                            ApplyMagneticResizeSnap(cb, ref nw, ref nh, out string tag);
                            SetCustomKeyFromVpRect(cb, _editPinchCenterVp.X - nw * 0.5f, _editPinchCenterVp.Y - nh * 0.5f, nw, nh);
                            Rectangle nr = GetCustomKeyRect(cb);
                            _editLiveBadgeAnchor = nr;
                            _editLiveBadgeText = string.IsNullOrEmpty(tag) ? $"{nr.Width}x{nr.Height}" : $"{nr.Width}x{nr.Height} {tag}";
                        }
                    }
                    else if (_editSelected == EditTarget.TopBar)
                    {
                        _cfg.HudScale = Math.Clamp(_editPinchBaseScale * ratio, 0.65f, 1.50f);
                        _editLiveBadgeAnchor = _topBarGroupRect;
                        _editLiveBadgeText = $"{(int)Math.Round(_cfg.HudScale * 100)}%";
                    }
                    else if (_editSelected == EditTarget.Toolbar)
                    {
                        _cfg.ToolbarSize = Math.Clamp(_editPinchBaseScale * ratio, 0.55f, 1.50f);
                        _editLiveBadgeAnchor = _verticalToolbar.Bounds;
                        _editLiveBadgeText = $"{(int)Math.Round(_cfg.ToolbarSize * 100)}%";
                    }
                    else
                    {
                        ApplyStandardPinchResize(_editSelected, ratio);
                        Rectangle nr = GetEditRect(_editSelected);
                        _editLiveBadgeAnchor = nr;
                        _editLiveBadgeText = $"{nr.Width}x{nr.Height}";
                    }
                    ComputeLayout(force: true);
                    return;
                }
                else if (canPinch && activeCount >= 2)
                {
                    Vector2 p0 = MapRawToViewport(first0.Position);
                    Vector2 p1 = MapRawToViewport(first1.Position);
                    Point pt0 = new Point((int)p0.X, (int)p0.Y);
                    Point pt1 = new Point((int)p1.X, (int)p1.Y);
                    float dist = Vector2.Distance(p0, p1);
                    if (dist >= 36f &&
                        !_editToolbarRect.Contains(pt0) && !_editInspectorRect.Contains(pt0) &&
                        !_editToolbarRect.Contains(pt1) && !_editInspectorRect.Contains(pt1))
                    {
                        ClearEditDragAndSnapState();
                        PushEditUndoSnapshot();
                        _editPinchActive = true;
                        _editPinchIdA = first0.Id;
                        _editPinchIdB = first1.Id;
                        _editPinchStartDist = dist;
                        if (_editSelected == EditTarget.CustomKey)
                        {
                            var cb = FindCustomKeyById(_editSelectedCustomId);
                            if (cb != null)
                            {
                                Rectangle cr = GetCustomKeyRect(cb);
                                _editPinchBaseW = cr.Width;
                                _editPinchBaseH = cr.Height;
                                _editPinchCenterVp = new Vector2(cr.Center.X, cr.Center.Y);
                            }
                        }
                        else if (_editSelected == EditTarget.TopBar) _editPinchBaseScale = _cfg.HudScale;
                        else if (_editSelected == EditTarget.Toolbar) _editPinchBaseScale = _cfg.ToolbarSize;
                        else
                        {
                            Rectangle er = GetEditRect(_editSelected);
                            _editPinchBaseW = er.Width;
                            _editPinchBaseH = er.Height;
                            _editPinchCenterVp = new Vector2(er.Center.X, er.Center.Y);
                            _editPinchBaseScale = GetStandardRadiusOrScale(_editSelected);
                        }
                        return;
                    }
                }
            }

            // 3. Hold-to-Repeat Micro-Nudge Processing
            if (_editNudgeTouchId >= 0)
            {
                bool stillHeld = false;
                for (int i = 0; i < touches.Count; i++)
                {
                    if (touches[i].Id == _editNudgeTouchId && (touches[i].State == TouchLocationState.Pressed || touches[i].State == TouchLocationState.Moved))
                    {
                        stillHeld = true;
                        break;
                    }
                }
                if (stillHeld)
                {
                    _editNudgeHoldFrames++;
                    if (_editNudgeHoldFrames >= 18 && (_editNudgeHoldFrames % 4) == 0)
                        ApplySelectedNudge(_editNudgeDx, _editNudgeDy, pushUndo: false);
                    return;
                }
                else
                {
                    _editNudgeTouchId = -1;
                    _editNudgeDx = 0;
                    _editNudgeDy = 0;
                    _editNudgeHoldFrames = 0;
                }
            }

            // 4. Primary Touch Loop (Toolbar, Contextual Inspector, Drag, Resize)
            for (int i = 0; i < touches.Count; i++)
            {
                TouchLocation tl = touches[i];
                Vector2 vp = MapRawToViewport(tl.Position);
                Point pt = new Point((int)vp.X, (int)vp.Y);

                if (tl.State == TouchLocationState.Pressed && _editTouchId < 0)
                {
                    // --- Primary Movable Toolbar Buttons ---
                    if (_editAddKeyBtnRect.Contains(pt))
                    {
                        _keyPickerOpen = true;
                        _pickerStatusText = null;
                        _editTouchId = tl.Id;
                        _editDragTarget = EditTarget.None;
                        ModEntry.TriggerNativeHaptic(1);
                        try { Game1.playSound("smallSelect"); } catch { }
                        return;
                    }
                    if (_editAutoBtnRect.Contains(pt))
                    {
                        ApplyAutoSetupLayout();
                        _editTouchId = tl.Id;
                        return;
                    }
                    if (_editMagnetBtnRect.Contains(pt))
                    {
                        _cfg.LayoutMagnet = !_cfg.LayoutMagnet;
                        ModEntry.TriggerNativeHaptic(1);
                        try { Game1.playSound("smallSelect"); } catch { }
                        return;
                    }
                    if (_editUndoBtnRect.Contains(pt))
                    {
                        if (_editUndoStack.Count > 0)
                        {
                            var snap = _editUndoStack[_editUndoStack.Count - 1];
                            _editUndoStack.RemoveAt(_editUndoStack.Count - 1);
                            _cfg.RestoreLayoutSnapshot(snap);
                            if (_editSelected == EditTarget.CustomKey && FindCustomKeyById(_editSelectedCustomId) == null)
                            {
                                _editSelected = EditTarget.None;
                                _editSelectedCustomId = -1;
                            }
                            ComputeLayout(force: true);
                            ModEntry.TriggerNativeHaptic(2);
                            try { Game1.playSound("smallSelect"); } catch { }
                        }
                        return;
                    }
                    if (_editResetBtnRect.Contains(pt))
                    {
                        PushEditUndoSnapshot();
                        _cfg.ResetLayoutDefaults();
                        _editBarNormX = 0.50f;
                        _editBarNormY = 0.03f;
                        ComputeLayout(force: true);
                        ModEntry.TriggerNativeHaptic(2);
                        try { Game1.playSound("smallSelect"); } catch { }
                        return;
                    }
                    if (_editCancelBtnRect.Contains(pt))
                    {
                        // Bug #39: Restore exact entry snapshot so Cancel ALWAYS undoes every edit cleanly!
                        if (_editEntrySnapshot != null)
                            _cfg.RestoreLayoutSnapshot(_editEntrySnapshot);
                        else
                            _cfg.Reload(force: true);
                        ComputeLayout(force: true);
                        ExitEditLayoutMode();
                        try { Game1.playSound("cancel"); } catch { }
                        return;
                    }
                    if (_editSaveBtnRect.Contains(pt))
                    {
                        _cfg.Save();
                        ExitEditLayoutMode();
                        ModEntry.TriggerNativeHaptic(2);
                        try { Game1.playSound("coin"); } catch { }
                        return;
                    }
                    if (_editBarMoveBtnRect.Contains(pt) || _editToolbarRect.Contains(pt))
                    {
                        _editTouchId = tl.Id;
                        _editDragTarget = EditTarget.EditMenuBar;
                        _editDragCustomId = -1;
                        _editResizing = false;
                        _editDragLastVp = vp;
                        _editDragPressStartVp = vp;
                        _editBarPressStartVp = vp;
                        _editBarDragged = false;
                        continue;
                    }

                    // --- Contextual Selected-Element Inspector Bar ---
                    if (_editSelected != EditTarget.None && !_editInspectorRect.IsEmpty && _editInspectorRect.Contains(pt))
                    {
                        int step = Math.Max(2, _vpH / 320);
                        if (_inspLeftRect.Contains(pt))
                        {
                            _editNudgeTouchId = tl.Id; _editNudgeDx = -step; _editNudgeDy = 0; _editNudgeHoldFrames = 0;
                            ApplySelectedNudge(-step, 0, pushUndo: true);
                            return;
                        }
                        if (_inspRightRect.Contains(pt))
                        {
                            _editNudgeTouchId = tl.Id; _editNudgeDx = step; _editNudgeDy = 0; _editNudgeHoldFrames = 0;
                            ApplySelectedNudge(step, 0, pushUndo: true);
                            return;
                        }
                        if (_inspUpRect.Contains(pt))
                        {
                            _editNudgeTouchId = tl.Id; _editNudgeDx = 0; _editNudgeDy = -step; _editNudgeHoldFrames = 0;
                            ApplySelectedNudge(0, -step, pushUndo: true);
                            return;
                        }
                        if (_inspDownRect.Contains(pt))
                        {
                            _editNudgeTouchId = tl.Id; _editNudgeDx = 0; _editNudgeDy = step; _editNudgeHoldFrames = 0;
                            ApplySelectedNudge(0, step, pushUndo: true);
                            return;
                        }
                        if (_inspMinusRect.Contains(pt)) { ApplySelectedSizeStep(-1); return; }
                        if (_inspPlusRect.Contains(pt)) { ApplySelectedSizeStep(+1); return; }

                        if (_editSelected == EditTarget.CustomKey && _editSelectedCustomId > 0)
                        {
                            if (!_inspShapeRect.IsEmpty && _inspShapeRect.Contains(pt))
                            {
                                CycleCustomKeyShape(_editSelectedCustomId);
                                return;
                            }
                            if (!_inspMatchRect.IsEmpty && _inspMatchRect.Contains(pt))
                            {
                                MatchAllCustomKeySizes(_editSelectedCustomId);
                                return;
                            }
                            if (!_inspTidyRect.IsEmpty && _inspTidyRect.Contains(pt))
                            {
                                TidyAlignCustomKeys();
                                return;
                            }
                            if (!_inspDelRect.IsEmpty && _inspDelRect.Contains(pt))
                            {
                                PushEditUndoSnapshot();
                                _cfg.RemoveCustomKey(_editSelectedCustomId, save: false);
                                _editSelected = _cfg.CustomKeys.Count > 0 ? EditTarget.CustomKey : EditTarget.None;
                                _editSelectedCustomId = _cfg.CustomKeys.Count > 0 ? _cfg.CustomKeys[_cfg.CustomKeys.Count - 1].Id : -1;
                                ComputeLayout(force: true);
                                ModEntry.TriggerNativeHaptic(2);
                                try { Game1.playSound("trashcan"); } catch { }
                                return;
                            }
                        }
                        else if (_editSelected == EditTarget.Toolbar && !_inspFlipSideRect.IsEmpty && _inspFlipSideRect.Contains(pt))
                        {
                            PushEditUndoSnapshot();
                            _cfg.ToolbarSide = _cfg.ToolbarSide == 1 ? 0 : 1;
                            ComputeLayout(force: true);
                            ModEntry.TriggerNativeHaptic(1);
                            try { Game1.playSound("smallSelect"); } catch { }
                            return;
                        }
                        // Swallow taps on inspector background
                        return;
                    }

                    // --- Hit-Test Controls ---
                    // CRITICAL UX FIX: ONLY the ALREADY SELECTED element checks its corner resize handle!
                    // Unselected PC keys ALWAYS select & drag cleanly — never accidentally resizing small keys!
                    EditTarget hit = EditTarget.None;
                    int hitCustomId = -1;
                    bool resize = false;

                    if (_editSelected == EditTarget.CustomKey && _editSelectedCustomId > 0)
                    {
                        var selBtn = FindCustomKeyById(_editSelectedCustomId);
                        if (selBtn != null && HitSelectedResizeHandle(GetCustomKeyRect(selBtn), vp))
                        {
                            hit = EditTarget.CustomKey;
                            hitCustomId = selBtn.Id;
                            resize = true;
                        }
                    }
                    else if (_editSelected == EditTarget.Toolbar && _cfg.VerticalToolbar && _verticalToolbar.Bounds.Width > 0)
                    {
                        if (HitToolbarResizeHandle(_verticalToolbar.Bounds, _cfg.ToolbarSide, vp))
                        {
                            hit = EditTarget.Toolbar;
                            resize = true;
                        }
                    }
                    else if (_editSelected == EditTarget.TopBar && _cfg.ShowTopUtility)
                    {
                        if (HitSelectedResizeHandle(_topBarGroupRect, vp))
                        {
                            hit = EditTarget.TopBar;
                            resize = true;
                        }
                    }
                    else if ((_editSelected == EditTarget.Joy || _editSelected == EditTarget.Tool || _editSelected == EditTarget.Act) &&
                             _cfg.Mode != MobileControlMode.TapToMove)
                    {
                        if (HitSelectedResizeHandle(GetEditRect(_editSelected), vp))
                        {
                            hit = _editSelected;
                            resize = true;
                        }
                    }

                    // 1. Hit-test Custom PC Key bodies (expanded +10px touch halo, picking closest center!)
                    if (hit == EditTarget.None)
                    {
                        float bestDistSq = float.MaxValue;
                        for (int k = _cfg.CustomKeys.Count - 1; k >= 0; k--)
                        {
                            var cb = _cfg.CustomKeys[k];
                            Rectangle cr = GetCustomKeyRect(cb);
                            Rectangle expanded = new Rectangle(cr.X - 10, cr.Y - 10, cr.Width + 20, cr.Height + 20);
                            if (expanded.Contains(pt))
                            {
                                float dxC = vp.X - cr.Center.X;
                                float dyC = vp.Y - cr.Center.Y;
                                float dSq = dxC * dxC + dyC * dyC;
                                // Prioritize direct inside hit over halo
                                if (cr.Contains(pt)) dSq *= 0.25f;
                                if (dSq < bestDistSq)
                                {
                                    bestDistSq = dSq;
                                    hit = EditTarget.CustomKey;
                                    hitCustomId = cb.Id;
                                }
                            }
                        }
                    }

                    // 2. Hit-test Vertical Toolbar body
                    if (hit == EditTarget.None && _cfg.VerticalToolbar && _verticalToolbar.Bounds.Width > 0 && _verticalToolbar.Bounds.Contains(pt))
                        hit = EditTarget.Toolbar;

                    // 3. Hit-test standard Mobile controls
                    if (hit == EditTarget.None && _cfg.Mode != MobileControlMode.TapToMove)
                    {
                        Rectangle rTool = GetEditRect(EditTarget.Tool);
                        Rectangle rAct = GetEditRect(EditTarget.Act);
                        Rectangle rJoy = GetEditRect(EditTarget.Joy);
                        if (rTool.Contains(pt)) hit = EditTarget.Tool;
                        else if (rAct.Contains(pt)) hit = EditTarget.Act;
                        else if (rJoy.Contains(pt)) hit = EditTarget.Joy;
                    }

                    // 4. Hit-test Top Utility Bar
                    if (hit == EditTarget.None && _cfg.ShowTopUtility && _topBarGroupRect.Contains(pt))
                        hit = EditTarget.TopBar;

                    if (hit != EditTarget.None)
                    {
                        bool selectionChanged = (hit != _editSelected || hitCustomId != _editSelectedCustomId);
                        _editTouchId = tl.Id;
                        _editDragTarget = hit;
                        _editDragCustomId = hitCustomId;
                        _editSelected = hit;
                        _editSelectedCustomId = hitCustomId;
                        _editResizing = resize;
                        _editDragLastVp = vp;
                        _editDragPressStartVp = vp;
                        _editDragStarted = resize; // Resize starts right away; move uses 5px tap-select deadzone!
                        _editDragSnapshotPushed = false;
                        _snapLockXValid = false;
                        _snapLockYValid = false;
                        _snapLastResizeKey = 0;

                        // Seed raw unsnapped drag/resize state from exact visual rect
                        Rectangle startR = (hit == EditTarget.CustomKey)
                            ? GetCustomKeyRect(FindCustomKeyById(hitCustomId))
                            : GetEditRect(hit);
                        _editRawPosVp = new Vector2(startR.X, startR.Y);
                        _editRawSizeVp = new Vector2(startR.Width, startR.Height);
                        _editResizeAnchorVp = new Vector2(startR.X, startR.Y);

                        if (selectionChanged)
                        {
                            ComputeLayout(force: true);
                            ModEntry.TriggerNativeHaptic(0);
                        }
                    }
                    else
                    {
                        // Tapping empty space clears selection cleanly
                        _editSelected = EditTarget.None;
                        _editSelectedCustomId = -1;
                        ComputeLayout(force: true);
                    }
                }
                else if (tl.State == TouchLocationState.Moved && tl.Id == _editTouchId && _editDragTarget != EditTarget.None)
                {
                    if (!_editDragStarted && Vector2.Distance(vp, _editDragPressStartVp) < 5f)
                        continue;

                    if (!_editDragStarted)
                    {
                        _editDragStarted = true;
                        _editDragLastVp = _editDragPressStartVp;
                    }

                    Vector2 d = vp - _editDragLastVp;
                    _editDragLastVp = vp;

                    if (_editDragTarget == EditTarget.EditMenuBar && Vector2.Distance(vp, _editBarPressStartVp) >= 12f)
                        _editBarDragged = true;

                    if (!_editDragSnapshotPushed && _editDragTarget != EditTarget.EditMenuBar)
                    {
                        PushEditUndoSnapshot();
                        _editDragSnapshotPushed = true;
                    }

                    ApplyEditDelta(_editDragTarget, _editDragCustomId, _editResizing, d, vp);
                    ComputeLayout(force: true);
                }
                else if ((tl.State == TouchLocationState.Released || tl.State == TouchLocationState.Invalid) && tl.Id == _editTouchId)
                {
                    if (_editDragTarget == EditTarget.EditMenuBar)
                    {
                        if (!_editBarDragged)
                        {
                            _editBarNormY = (_editBarNormY < 0.45f) ? 0.86f : 0.03f;
                            ComputeLayout(force: true);
                            ModEntry.TriggerNativeHaptic(1);
                            try { Game1.playSound("smallSelect"); } catch { }
                        }
                    }
                    ClearEditDragAndSnapState();
                }
            }
        }

        private Rectangle GetEditRect(EditTarget t)
        {
            switch (t)
            {
                case EditTarget.Joy:
                    if (IsInvisibleBarMode) return _invJoyRect;
                    int jd = (int)(_visJoyRadius * 2f);
                    return new Rectangle((int)(_visJoyCenter.X - _visJoyRadius), (int)(_visJoyCenter.Y - _visJoyRadius), jd, jd);
                case EditTarget.Tool:
                    return IsInvisibleBarMode ? _invToolRect : _visToolRect;
                case EditTarget.Act:
                    return IsInvisibleBarMode ? _invActRect : _visActRect;
                case EditTarget.TopBar:
                    return _topBarGroupRect;
                case EditTarget.Toolbar:
                    return _verticalToolbar.Bounds;
                case EditTarget.EditMenuBar:
                    return _editToolbarRect;
                default:
                    return Rectangle.Empty;
            }
        }

        internal Rectangle GetCustomKeyRect(CustomKeyButton b)
        {
            if (b == null) return Rectangle.Empty;
            float sc = _cfg.EffectivePcKeyScale;
            if (b.Shape == 1 || b.Shape == 2)
            {
                // Locked 1:1 pixel Square / Circle regardless of iPhone/iPad aspect ratio!
                float baseSide = Math.Max(36f, b.H * _vpH);
                int side = Math.Max(32, (int)Math.Round(baseSide * sc));
                int scx = (int)Math.Round(b.X * _vpW + baseSide * 0.5f);
                int scy = (int)Math.Round(b.Y * _vpH + baseSide * 0.5f);
                int sx = Math.Clamp(scx - side / 2, 2, Math.Max(2, _vpW - side - 2));
                int sy = Math.Clamp(scy - side / 2, 2, Math.Max(2, _vpH - side - 2));
                return new Rectangle(sx, sy, side, side);
            }
            float baseW = Math.Max(1f, b.W * _vpW);
            float baseH = Math.Max(1f, b.H * _vpH);
            int w = Math.Max(1, (int)Math.Round(baseW * sc));
            int h = Math.Max(1, (int)Math.Round(baseH * sc));
            int cx = (int)Math.Round(b.X * _vpW + baseW * 0.5f);
            int cy = (int)Math.Round(b.Y * _vpH + baseH * 0.5f);
            int x = Math.Clamp(cx - w / 2, 2, Math.Max(2, _vpW - w - 2));
            int y = Math.Clamp(cy - h / 2, 2, Math.Max(2, _vpH - h - 2));
            return new Rectangle(x, y, w, h);
        }

        private bool HitSelectedResizeHandle(Rectangle r, Vector2 vp)
        {
            if (r.IsEmpty) return false;
            // Bug #51: Clamp handle center identically to DrawOuterResizeHandle so buttons near right/bottom screen edges match 1:1!
            int g = Math.Clamp(Math.Max(24, _vpH / 30), 22, 34);
            int hxLeft = Math.Clamp(r.Right + 4 - g / 2, 2, Math.Max(2, _vpW - g - 2));
            int hyTop = Math.Clamp(r.Bottom + 4 - g / 2, 2, Math.Max(2, _vpH - g - 2));
            float hx = hxLeft + g * 0.5f;
            float hy = hyTop + g * 0.5f;
            float rad = Math.Clamp(Math.Min(r.Width, r.Height) * 0.36f, 18f, 30f);
            float dx = vp.X - hx;
            float dy = vp.Y - hy;
            return (dx * dx + dy * dy) <= (rad * rad);
        }

        private bool HitToolbarResizeHandle(Rectangle r, int side, Vector2 vp)
        {
            if (r.IsEmpty) return false;
            float grip = Math.Max(34f, Math.Min(_vpW, _vpH) * 0.048f);
            float hx = side == 1 ? r.Left : r.Right;
            float hy = r.Bottom;
            return Math.Abs(vp.X - hx) <= grip && Math.Abs(vp.Y - hy) <= grip;
        }

        private float GetStandardRadiusOrScale(EditTarget target)
        {
            if (IsInvisibleBarMode) return 1f;
            bool swap = _cfg.SwapRightButtons;
            EditTarget logical = target;
            if (swap && target == EditTarget.Tool) logical = EditTarget.Act;
            else if (swap && target == EditTarget.Act) logical = EditTarget.Tool;
            if (logical == EditTarget.Joy) return _cfg.VisJoyR;
            if (logical == EditTarget.Tool) return _cfg.VisToolR;
            return _cfg.VisActR;
        }

        private void ApplyStandardPinchResize(EditTarget target, float ratio)
        {
            bool mirrorX = _cfg.LeftHandedMobile;
            bool swap = _cfg.SwapRightButtons;
            EditTarget logical = target;
            if (swap && target == EditTarget.Tool) logical = EditTarget.Act;
            else if (swap && target == EditTarget.Act) logical = EditTarget.Tool;

            if (IsInvisibleBarMode)
            {
                float nw = Math.Clamp(_editPinchBaseW * ratio / Math.Max(1f, _vpW), logical == EditTarget.Joy ? 0.12f : 0.055f, logical == EditTarget.Joy ? 0.75f : 0.45f);
                float nh = Math.Clamp(_editPinchBaseH * ratio / Math.Max(1f, _vpH), logical == EditTarget.Joy ? 0.18f : 0.12f, 0.95f);
                float cxN = _editPinchCenterVp.X / Math.Max(1f, _vpW);
                float cyN = _editPinchCenterVp.Y / Math.Max(1f, _vpH);
                float nx = mirrorX ? Math.Clamp(1f - cxN - nw * 0.5f, 0.01f, 0.99f - nw) : Math.Clamp(cxN - nw * 0.5f, 0.01f, 0.99f - nw);
                float ny = Math.Clamp(cyN - nh * 0.5f, 0.01f, 0.99f - nh);
                if (logical == EditTarget.Joy) { _cfg.InvJoyW = nw; _cfg.InvJoyH = nh; _cfg.InvJoyX = nx; _cfg.InvJoyY = ny; }
                else if (logical == EditTarget.Tool) { _cfg.InvToolW = nw; _cfg.InvToolH = nh; _cfg.InvToolX = nx; _cfg.InvToolY = ny; }
                else if (logical == EditTarget.Act) { _cfg.InvActW = nw; _cfg.InvActH = nh; _cfg.InvActX = nx; _cfg.InvActY = ny; }
            }
            else
            {
                if (logical == EditTarget.Joy) _cfg.VisJoyR = Math.Clamp(_editPinchBaseScale * ratio, 0.07f, 0.22f);
                else if (logical == EditTarget.Tool) _cfg.VisToolR = Math.Clamp(_editPinchBaseScale * ratio, 0.045f, 0.16f);
                else if (logical == EditTarget.Act) _cfg.VisActR = Math.Clamp(_editPinchBaseScale * ratio, 0.045f, 0.16f);
            }
        }

        private void ApplyStandardControlDelta(EditTarget target, bool resize, Vector2 deltaPx)
        {
            float dx = deltaPx.X / Math.Max(1f, _vpW);
            float dy = deltaPx.Y / Math.Max(1f, _vpH);
            float unit = Math.Max(1f, Math.Min(_vpW, _vpH));
            bool mirrorX = _cfg.LeftHandedMobile;
            float moveDx = mirrorX ? -dx : dx;
            bool swap = _cfg.SwapRightButtons;
            EditTarget logical = target;
            if (swap && target == EditTarget.Tool) logical = EditTarget.Act;
            else if (swap && target == EditTarget.Act) logical = EditTarget.Tool;

            if (IsInvisibleBarMode)
            {
                if (logical == EditTarget.Joy)
                {
                    if (resize)
                    {
                        float oldW = _cfg.InvJoyW;
                        float maxW = mirrorX ? Math.Min(0.75f, _cfg.InvJoyX + _cfg.InvJoyW) : Math.Min(0.75f, 0.99f - _cfg.InvJoyX);
                        _cfg.InvJoyW = Math.Clamp(oldW + dx, 0.14f, maxW);
                        if (mirrorX) _cfg.InvJoyX = Math.Clamp(_cfg.InvJoyX - (_cfg.InvJoyW - oldW), 0.0f, 0.99f - _cfg.InvJoyW);
                        _cfg.InvJoyH = Math.Clamp(_cfg.InvJoyH + dy, 0.20f, Math.Min(0.95f, 0.99f - _cfg.InvJoyY));
                    }
                    else
                    {
                        _cfg.InvJoyX = Math.Clamp(_cfg.InvJoyX + moveDx, 0.0f, 0.99f - _cfg.InvJoyW);
                        _cfg.InvJoyY = Math.Clamp(_cfg.InvJoyY + dy, 0.0f, 0.99f - _cfg.InvJoyH);
                    }
                }
                else if (logical == EditTarget.Tool)
                {
                    if (resize)
                    {
                        float oldW = _cfg.InvToolW;
                        float maxW = mirrorX ? Math.Min(0.45f, _cfg.InvToolX + _cfg.InvToolW) : Math.Min(0.45f, 0.99f - _cfg.InvToolX);
                        _cfg.InvToolW = Math.Clamp(oldW + dx, 0.06f, maxW);
                        if (mirrorX) _cfg.InvToolX = Math.Clamp(_cfg.InvToolX - (_cfg.InvToolW - oldW), 0.01f, 0.99f - _cfg.InvToolW);
                        _cfg.InvToolH = Math.Clamp(_cfg.InvToolH + dy, 0.14f, Math.Min(0.95f, 0.99f - _cfg.InvToolY));
                    }
                    else
                    {
                        _cfg.InvToolX = Math.Clamp(_cfg.InvToolX + moveDx, 0.01f, 0.99f - _cfg.InvToolW);
                        _cfg.InvToolY = Math.Clamp(_cfg.InvToolY + dy, 0.01f, 0.99f - _cfg.InvToolH);
                    }
                }
                else if (logical == EditTarget.Act)
                {
                    if (resize)
                    {
                        float oldW = _cfg.InvActW;
                        float maxW = mirrorX ? Math.Min(0.45f, _cfg.InvActX + _cfg.InvActW) : Math.Min(0.45f, 0.99f - _cfg.InvActX);
                        _cfg.InvActW = Math.Clamp(oldW + dx, 0.06f, maxW);
                        if (mirrorX) _cfg.InvActX = Math.Clamp(_cfg.InvActX - (_cfg.InvActW - oldW), 0.01f, 0.99f - _cfg.InvActW);
                        _cfg.InvActH = Math.Clamp(_cfg.InvActH + dy, 0.14f, Math.Min(0.95f, 0.99f - _cfg.InvActY));
                    }
                    else
                    {
                        _cfg.InvActX = Math.Clamp(_cfg.InvActX + moveDx, 0.01f, 0.99f - _cfg.InvActW);
                        _cfg.InvActY = Math.Clamp(_cfg.InvActY + dy, 0.01f, 0.99f - _cfg.InvActH);
                    }
                }
            }
            else
            {
                float dr = (deltaPx.X + deltaPx.Y) * 0.35f / unit;
                if (logical == EditTarget.Joy)
                {
                    if (resize) _cfg.VisJoyR = Math.Clamp(_cfg.VisJoyR + dr, 0.07f, 0.22f);
                    else { _cfg.VisJoyX = Math.Clamp(_cfg.VisJoyX + moveDx, 0.06f, 0.94f); _cfg.VisJoyY = Math.Clamp(_cfg.VisJoyY + dy, 0.10f, 0.92f); }
                }
                else if (logical == EditTarget.Tool)
                {
                    if (resize) _cfg.VisToolR = Math.Clamp(_cfg.VisToolR + dr, 0.045f, 0.16f);
                    else { _cfg.VisToolX = Math.Clamp(_cfg.VisToolX + moveDx, 0.06f, 0.94f); _cfg.VisToolY = Math.Clamp(_cfg.VisToolY + dy, 0.10f, 0.92f); }
                }
                else if (logical == EditTarget.Act)
                {
                    if (resize) _cfg.VisActR = Math.Clamp(_cfg.VisActR + dr, 0.045f, 0.16f);
                    else { _cfg.VisActX = Math.Clamp(_cfg.VisActX + moveDx, 0.06f, 0.94f); _cfg.VisActY = Math.Clamp(_cfg.VisActY + dy, 0.10f, 0.92f); }
                }
            }
        }

        private void ApplyEditDelta(EditTarget target, int customId, bool resize, Vector2 deltaPx, Vector2 curVp)
        {
            float dx = deltaPx.X / Math.Max(1f, _vpW);
            float dy = deltaPx.Y / Math.Max(1f, _vpH);
            float unit = Math.Max(1f, Math.Min(_vpW, _vpH));

            if (target == EditTarget.EditMenuBar)
            {
                _editBarNormX = Math.Clamp(_editBarNormX + dx, 0.05f, 0.95f);
                _editBarNormY = Math.Clamp(_editBarNormY + dy, 0.01f, 0.92f);
                return;
            }

            if (target == EditTarget.Toolbar)
            {
                if (resize)
                {
                    float signedDx = (_cfg.ToolbarSide == 1 ? -deltaPx.X : deltaPx.X);
                    float dScale = (signedDx + deltaPx.Y * 0.35f) / Math.Max(120f, unit * 0.28f);
                    _cfg.ToolbarSize = Math.Clamp(_cfg.ToolbarSize + dScale, 0.55f, 1.50f);
                    _editLiveBadgeAnchor = _verticalToolbar.Bounds;
                    _editLiveBadgeText = $"{(int)Math.Round(_cfg.ToolbarSize * 100)}%";
                }
                else
                {
                    int oldSide = _cfg.ToolbarSide;
                    if (curVp.X > _vpW * 0.62f) _cfg.ToolbarSide = 1;
                    else if (curVp.X < _vpW * 0.38f) _cfg.ToolbarSide = 0;
                    if (_cfg.ToolbarSide != oldSide) ModEntry.TriggerNativeHaptic(1);
                    _cfg.ToolbarY = Math.Clamp(_cfg.ToolbarY + dy * 1.35f, 0.0f, 1.0f);
                    _editLiveBadgeAnchor = _verticalToolbar.Bounds;
                    _editLiveBadgeText = _cfg.ToolbarSide == 1 ? GardenLang.L("RIGHT", "PHAI") : GardenLang.L("LEFT", "TRAI");
                }
                return;
            }

            if (target == EditTarget.CustomKey)
            {
                var b = FindCustomKeyById(customId);
                if (b == null) return;
                _activeSnapGuides.Clear();
                _activeSnapGaps.Clear();
                _snappedPeerCustomIds.Clear();

                if (resize)
                {
                    if (b.Shape == 1 || b.Shape == 2)
                    {
                        // Strictly locked 1:1 aspect ratio for Square & Circle!
                        float dSide = (deltaPx.X + deltaPx.Y) * 0.5f;
                        float maxSide = Math.Min(_vpW * 0.35f, _vpH * 0.45f);
                        _editRawSizeVp = new Vector2(
                            GardenLang.ClampFloat(_editRawSizeVp.X + dSide, 34f, maxSide),
                            GardenLang.ClampFloat(_editRawSizeVp.Y + dSide, 34f, maxSide));
                    }
                    else
                    {
                        _editRawSizeVp = new Vector2(
                            GardenLang.ClampFloat(_editRawSizeVp.X + deltaPx.X, 34f, _vpW * 0.35f),
                            GardenLang.ClampFloat(_editRawSizeVp.Y + deltaPx.Y, 34f, _vpH * 0.45f));
                    }

                    float rw = _editRawSizeVp.X;
                    float rh = _editRawSizeVp.Y;
                    ApplyMagneticResizeSnap(b, ref rw, ref rh, out string rTag);
                    SetCustomKeyFromVpRect(b, _editResizeAnchorVp.X, _editResizeAnchorVp.Y, rw, rh);
                    Rectangle nr = GetCustomKeyRect(b);
                    _editLiveBadgeAnchor = nr;
                    _editLiveBadgeText = string.IsNullOrEmpty(rTag) ? $"{nr.Width}x{nr.Height}" : $"{nr.Width}x{nr.Height} [{rTag}]";
                }
                else
                {
                    Rectangle curR = GetCustomKeyRect(b);
                    _editRawPosVp = new Vector2(
                        Math.Clamp(_editRawPosVp.X + deltaPx.X, 2f, Math.Max(2f, _vpW - curR.Width - 2f)),
                        Math.Clamp(_editRawPosVp.Y + deltaPx.Y, 2f, Math.Max(2f, _vpH - curR.Height - 2f)));

                    var peers = BuildMagneticPeerRects(EditTarget.CustomKey, b.Id);
                    Vector2 snapped = ApplyMagneticSnapToRect(_editRawPosVp.X, _editRawPosVp.Y, curR.Width, curR.Height, peers, out bool snappedAny);
                    MoveCustomKeyToVpPos(b, snapped.X, snapped.Y);
                    Rectangle nr = GetCustomKeyRect(b);
                    _editLiveBadgeAnchor = nr;
                    _editLiveBadgeText = snappedAny ? $"MAG {nr.X},{nr.Y}" : $"{nr.X},{nr.Y}";
                }
                return;
            }

            if (target == EditTarget.TopBar)
            {
                if (resize)
                {
                    float dScale = (deltaPx.X * 0.35f + deltaPx.Y * 0.95f) / Math.Max(80f, unit * 0.22f);
                    _cfg.HudScale = Math.Clamp(_cfg.HudScale + dScale, 0.65f, 1.50f);
                    _editLiveBadgeAnchor = _topBarGroupRect;
                    _editLiveBadgeText = $"{(int)Math.Round(_cfg.HudScale * 100)}%";
                }
                else
                {
                    _editRawPosVp = new Vector2(
                        Math.Clamp(_editRawPosVp.X + deltaPx.X, 4f, Math.Max(4f, _vpW - _topBarGroupRect.Width - 4f)),
                        Math.Clamp(_editRawPosVp.Y + deltaPx.Y, 4f, Math.Max(4f, _vpH - _topBarGroupRect.Height - 4f)));
                    var peers = BuildMagneticPeerRects(EditTarget.TopBar, -1);
                    Vector2 snapped = ApplyMagneticSnapToRect(_editRawPosVp.X, _editRawPosVp.Y, _topBarGroupRect.Width, _topBarGroupRect.Height, peers, out _);
                    _cfg.TopBarX = Math.Clamp(snapped.X / Math.Max(1f, _vpW), 0.01f, 0.85f);
                    _cfg.TopBarY = Math.Clamp(snapped.Y / Math.Max(1f, _vpH), 0.005f, 0.90f);
                    _editLiveBadgeAnchor = new Rectangle((int)snapped.X, (int)snapped.Y, _topBarGroupRect.Width, _topBarGroupRect.Height);
                    _editLiveBadgeText = $"{(int)snapped.X},{(int)snapped.Y}";
                }
                return;
            }

            // Standard controls (Joy, Tool, Act) — also enjoy magnetic snapping when moving!
            if (resize)
            {
                ApplyStandardControlDelta(target, resize: true, deltaPx);
                Rectangle nr = GetEditRect(target);
                _editLiveBadgeAnchor = nr;
                _editLiveBadgeText = $"{nr.Width}x{nr.Height}";
                return;
            }

            Rectangle curStd = GetEditRect(target);
            _editRawPosVp = new Vector2(
                Math.Clamp(_editRawPosVp.X + deltaPx.X, 2f, Math.Max(2f, _vpW - curStd.Width - 2f)),
                Math.Clamp(_editRawPosVp.Y + deltaPx.Y, 2f, Math.Max(2f, _vpH - curStd.Height - 2f)));
            var stdPeers = BuildMagneticPeerRects(target, -1);
            Vector2 stdSnapped = ApplyMagneticSnapToRect(_editRawPosVp.X, _editRawPosVp.Y, curStd.Width, curStd.Height, stdPeers, out _);

            bool mirrorX = _cfg.LeftHandedMobile;
            bool swap = _cfg.SwapRightButtons;
            EditTarget logical = target;
            if (swap && target == EditTarget.Tool) logical = EditTarget.Act;
            else if (swap && target == EditTarget.Act) logical = EditTarget.Tool;

            if (IsInvisibleBarMode)
            {
                float nx = stdSnapped.X / Math.Max(1f, _vpW);
                float ny = stdSnapped.Y / Math.Max(1f, _vpH);
                if (logical == EditTarget.Joy)
                {
                    _cfg.InvJoyX = Math.Clamp(mirrorX ? (1f - nx - _cfg.InvJoyW) : nx, 0.0f, 0.99f - _cfg.InvJoyW);
                    _cfg.InvJoyY = Math.Clamp(ny, 0.0f, 0.99f - _cfg.InvJoyH);
                }
                else if (logical == EditTarget.Tool)
                {
                    _cfg.InvToolX = Math.Clamp(mirrorX ? (1f - nx - _cfg.InvToolW) : nx, 0.01f, 0.99f - _cfg.InvToolW);
                    _cfg.InvToolY = Math.Clamp(ny, 0.01f, 0.99f - _cfg.InvToolH);
                }
                else if (logical == EditTarget.Act)
                {
                    _cfg.InvActX = Math.Clamp(mirrorX ? (1f - nx - _cfg.InvActW) : nx, 0.01f, 0.99f - _cfg.InvActW);
                    _cfg.InvActY = Math.Clamp(ny, 0.01f, 0.99f - _cfg.InvActH);
                }
            }
            else
            {
                float cxN = (stdSnapped.X + curStd.Width * 0.5f) / Math.Max(1f, _vpW);
                float cyN = (stdSnapped.Y + curStd.Height * 0.5f) / Math.Max(1f, _vpH);
                float storeX = Math.Clamp(mirrorX ? (1f - cxN) : cxN, 0.06f, 0.94f);
                float storeY = Math.Clamp(cyN, 0.10f, 0.92f);
                if (logical == EditTarget.Joy) { _cfg.VisJoyX = storeX; _cfg.VisJoyY = storeY; }
                else if (logical == EditTarget.Tool) { _cfg.VisToolX = storeX; _cfg.VisToolY = storeY; }
                else if (logical == EditTarget.Act) { _cfg.VisActX = storeX; _cfg.VisActY = storeY; }
            }
            _editLiveBadgeAnchor = new Rectangle((int)stdSnapped.X, (int)stdSnapped.Y, curStd.Width, curStd.Height);
            _editLiveBadgeText = $"{(int)stdSnapped.X},{(int)stdSnapped.Y}";
        }

        private void DrawEditLayoutOverlay(SpriteBatch sb)
        {
            // Dim the game while keeping live UI-mod widgets visible for placement.
            sb.Draw(_pixel, new Rectangle(0, 0, _vpW, _vpH), Color.Black * 0.40f);

            // Subtle alignment grid when Magnetic Snap is active
            if (_cfg.LayoutMagnet)
            {
                Color gridCol = Color.White * 0.055f;
                int step = Math.Max(48, _vpH / 12);
                for (int x = step; x < _vpW; x += step)
                    sb.Draw(_pixel, new Rectangle(x, 0, 1, _vpH), gridCol);
                for (int y = step; y < _vpH; y += step)
                    sb.Draw(_pixel, new Rectangle(0, y, _vpW, 1), gridCol);
            }

            // Subtle Safe-Area inset boundary (notch / Dynamic Island / home indicator)
            int sfL = Math.Max(8, _safeLeftPx + 4);
            int sfR = Math.Max(8, _safeRightPx + 4);
            int sfT = Math.Max(6, _safeTopPx + 4);
            int sfB = Math.Max(8, _safeBottomPx + 4);
            if (_vpW - sfL - sfR > 80 && _vpH - sfT - sfB > 80)
            {
                var safeRect = new Rectangle(sfL, sfT, _vpW - sfL - sfR, _vpH - sfT - sfB);
                DrawDashedRectOutline(sb, safeRect, 1, new Color(255, 214, 98) * 0.34f, 10, 8);
            }

            // Faint dashed outlines around live UI-Mod HUD regions (Game1.onScreenMenus) so users can snap beside them!
            for (int i = 0; i < _editUiModRects.Count; i++)
            {
                Rectangle ur = _editUiModRects[i];
                if (ur.Width < 16 || ur.Height < 16) continue;
                DrawDashedRectOutline(sb, ur, 2, new Color(200, 140, 255) * 0.42f, 8, 6);
            }

            // Editable Vertical Toolbar preview
            if (_cfg.VerticalToolbar && _verticalToolbar.Bounds.Width > 0)
            {
                _verticalToolbar.Draw(sb, _pixel, _vpH, _cfg.ToolbarOpacity);
                Rectangle tbR = _verticalToolbar.Bounds;
                bool sel = (_editSelected == EditTarget.Toolbar);
                bool peer = (_snappedPeerTarget == EditTarget.Toolbar);
                Color tbAccent = sel ? new Color(255, 224, 96) : (peer ? new Color(69, 230, 255) : new Color(72, 210, 235) * 0.78f);
                DrawRectOutline(sb, tbR, sel || peer ? 4 : 2, tbAccent);
                string tbTag = $"{_cfg.ToolbarColumns}C {(int)Math.Round(_cfg.ToolbarSize * 100)}%";
                var tagR = new Rectangle(tbR.X, tbR.Y + 4, tbR.Width, Math.Max(22, _vpH / 30));
                sb.Draw(_pixel, tagR, Color.Black * 0.62f);
                _bridge?.DrawCenteredString(sb, _pixel, tbTag, tagR, Color.White, Math.Max(1, _vpH / 320));
                if (sel)
                {
                    int hs = Math.Max(26, _vpH / 32);
                    int hx = _cfg.ToolbarSide == 1 ? tbR.Left : tbR.Right - hs;
                    var hRect = new Rectangle(hx, tbR.Bottom - hs, hs, hs);
                    DrawStardewPixelButton(sb, hRect, "+", new Color(224, 174, 62), new Color(255, 234, 150), new Color(96, 56, 20), Color.White, 1, 2);
                }
            }

            // Standard Mobile controls
            if (_cfg.Mode != MobileControlMode.TapToMove)
            {
                if (IsInvisibleBarMode)
                {
                    DrawEditableRectBox(sb, _invJoyRect, "JOYSTICK", new Color(10, 132, 255), _editSelected == EditTarget.Joy, _snappedPeerTarget == EditTarget.Joy);
                    DrawEditableRectBox(sb, _invToolRect, "USE", new Color(255, 159, 10), _editSelected == EditTarget.Tool, _snappedPeerTarget == EditTarget.Tool);
                    DrawEditableRectBox(sb, _invActRect, "ACT", new Color(48, 209, 88), _editSelected == EditTarget.Act, _snappedPeerTarget == EditTarget.Act);
                }
                else
                {
                    DrawEditableCircleBox(sb, _visJoyCenter, _visJoyRadius, "JOY", new Color(10, 132, 255), _editSelected == EditTarget.Joy, _snappedPeerTarget == EditTarget.Joy);
                    DrawEditableCircleBox(sb, _visToolRect.Center.ToVector2(), _visToolRect.Width * 0.5f, "USE", new Color(255, 159, 10), _editSelected == EditTarget.Tool, _snappedPeerTarget == EditTarget.Tool);
                    DrawEditableCircleBox(sb, _visActRect.Center.ToVector2(), _visActRect.Width * 0.5f, "ACT", new Color(48, 209, 88), _editSelected == EditTarget.Act, _snappedPeerTarget == EditTarget.Act);
                }
            }

            // User Custom PC Key Buttons (WYSIWYG Rect / Square / Circle + Magnetic Peer Glow + Selected-Only Outer Resize Handle!)
            for (int i = 0; i < _cfg.CustomKeys.Count; i++)
            {
                var btn = _cfg.CustomKeys[i];
                bool sel = (_editSelected == EditTarget.CustomKey && _editSelectedCustomId == btn.Id);
                bool peer = _snappedPeerCustomIds.Contains(btn.Id);
                DrawEditableCustomKey(sb, btn, sel, peer);
            }

            // Draggable & resizable top utility bar
            if (_cfg.ShowTopUtility)
            {
                if (!_btnBagRect.IsEmpty)
                    DrawMinimalPill(sb, _btnBagRect, "BAG", false);
                if (!_topBarCollapsed)
                {
                    if (!_btnMapRect.IsEmpty)
                        DrawMinimalPill(sb, _btnMapRect, "MAP", false);
                    if (!_btnQuestRect.IsEmpty)
                        DrawMinimalPill(sb, _btnQuestRect, "QST", false);
                    if (!_btnSaveRect.IsEmpty)
                        DrawMinimalPill(sb, _btnSaveRect, "SAVE", false);
                    if (!_btnKeyRect.IsEmpty)
                        DrawMinimalPill(sb, _btnKeyRect, "KEY", false);
                    if (!_btnEmoteRect.IsEmpty)
                        PixelUi.DrawPixelSmileyButton(sb, _pixel, _btnEmoteRect, false, _vpH);
                    if (!_btnCtlModeRect.IsEmpty)
                        DrawMinimalPill(sb, _btnCtlModeRect, "CTL", false);
                    if (!_btnChatRect.IsEmpty)
                        DrawMinimalPill(sb, _btnChatRect, "CHAT", false);
                    if (!_btnHideGuiRect.IsEmpty)
                        DrawMinimalPill(sb, _btnHideGuiRect, "HIDE", false);
                    if (!_btnEditRect.IsEmpty)
                        DrawMinimalPill(sb, _btnEditRect, "EDIT", false);
                }
                if (!_btnCollapseRect.IsEmpty)
                    DrawMinimalPill(sb, _btnCollapseRect, _topBarCollapsed ? ">" : "<", false);
                bool tbSel = (_editSelected == EditTarget.TopBar);
                bool tbPeer = (_snappedPeerTarget == EditTarget.TopBar);
                Color tbBorder = tbSel ? new Color(255, 224, 110) : (tbPeer ? new Color(69, 230, 255) : new Color(228, 198, 150) * 0.72f);
                PixelUi.DrawPixelTileTarget(sb, _pixel, _topBarGroupRect, tbBorder, 0.05f);
                if (tbSel)
                    DrawOuterResizeHandle(sb, _topBarGroupRect);
            }

            // Glowing Magnetic Snap Guides, Dock Gap Badges & Live Dimensions Pill
            DrawSnapGuides(sb);

            // Movable studio toolbar with clear colors for each action.
            DrawEditStudioPanel(sb, _editToolbarRect);
            float tbScale = Math.Clamp(_vpH / 840f, 0.72f, 1.24f);
            string moveLbl = (_editBarNormY < 0.45f) ? GardenLang.L("Down", "Xuống") : GardenLang.L("Up", "Lên");
            DrawEditStudioButton(sb, _editBarMoveBtnRect, moveLbl, new Color(55, 78, 109), tbScale);
            DrawEditStudioButton(sb, _editAddKeyBtnRect, GardenLang.L("+Key", "+Phím"), new Color(114, 62, 163), tbScale);
            DrawEditStudioButton(sb, _editAutoBtnRect, GardenLang.L("Auto", "Tự xếp"), new Color(65, 105, 225), tbScale);
            DrawEditStudioButton(sb, _editMagnetBtnRect, GardenLang.L("MAG", "Hút"), _cfg.LayoutMagnet ? new Color(21, 115, 128) : new Color(54, 65, 81), tbScale);
            DrawEditStudioButton(sb, _editUndoBtnRect, GardenLang.L("Undo", "Hoàn"), new Color(134, 91, 29), tbScale, _editUndoStack.Count > 0);
            DrawEditStudioButton(sb, _editResetBtnRect, "Reset", new Color(127, 70, 38), tbScale);
            DrawEditStudioButton(sb, _editCancelBtnRect, GardenLang.L("Cancel", "Hủy"), new Color(151, 49, 62), tbScale);
            DrawEditStudioButton(sb, _editSaveBtnRect, GardenLang.L("Save", "Lưu"), new Color(29, 115, 65), tbScale);

            // Contextual Selected-Element Inspector Bar (Micro-Nudge, Size Step, Shape Lock, Match All, Tidy Align, Delete)
            if (_editSelected != EditTarget.None && !_editInspectorRect.IsEmpty)
                DrawEditInspectorBar(sb);

            // Rapid Multi-Add PC Key Picker Modal
            if (_keyPickerOpen)
                DrawKeyPickerModal(sb);
        }

        private void DrawEditableCustomKey(SpriteBatch sb, CustomKeyButton btn, bool selected, bool snappedPeer)
        {
            Rectangle r = GetCustomKeyRect(btn);
            int fontSize = Math.Max(1, Math.Min(r.Height / 18, r.Width / Math.Max(1, btn.Label.Length * 9)));
            fontSize = Math.Clamp(fontSize, 1, Math.Max(2, _vpH / 180));
            PixelUi.DrawCustomKeyButton(sb, _pixel, _bridge, r, btn.Label, btn.Shape, selected, _vpH, fontSize, 1.0f);

            if (snappedPeer && !selected)
            {
                Color glow = new Color(69, 230, 255);
                if (btn.Shape == 2)
                {
                    DrawRing(sb, new Vector2(r.Center.X, r.Center.Y), r.Width * 0.5f + 3f, glow * 0.90f);
                }
                else
                {
                    DrawRectOutline(sb, new Rectangle(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4), 3, glow * 0.90f);
                }
            }

            if (selected)
            {
                Color selGold = new Color(255, 226, 98);
                if (btn.Shape == 2)
                {
                    DrawRing(sb, new Vector2(r.Center.X, r.Center.Y), r.Width * 0.5f + 4f, selGold);
                }
                else
                {
                    var hl = new Rectangle(r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
                    DrawRectOutline(sb, hl, 3, selGold);
                    PixelUi.DrawPixelTileTarget(sb, _pixel, hl, selGold, 0.04f);
                }
                DrawOuterResizeHandle(sb, r);
            }
            else if (!snappedPeer)
            {
                // Subtle frame for unselected keys so every button is clearly identifiable without clutter
                if (btn.Shape == 2)
                    DrawRing(sb, new Vector2(r.Center.X, r.Center.Y), r.Width * 0.5f + 1f, Color.White * 0.28f);
                else
                    DrawRectOutline(sb, r, 1, Color.White * 0.26f);
            }
        }

        private void DrawOuterResizeHandle(SpriteBatch sb, Rectangle r)
        {
            int px = Math.Max(1, PixelUi.Step(_vpH) / 2);
            int g = Math.Clamp(Math.Max(24, _vpH / 30), 22, 34);
            // Centered exactly at (r.Right + 4, r.Bottom + 4) to match HitSelectedResizeHandle!
            int hx = Math.Clamp(r.Right + 4 - g / 2, 2, Math.Max(2, _vpW - g - 2));
            int hy = Math.Clamp(r.Bottom + 4 - g / 2, 2, Math.Max(2, _vpH - g - 2));
            var gripRect = new Rectangle(hx, hy, g, g);
            DrawStardewPixelButton(sb, gripRect, "+", new Color(230, 178, 56), new Color(255, 236, 158), new Color(96, 56, 20), Color.White, Math.Max(1, _vpH / 320), px);
        }

        private void DrawSnapGuides(SpriteBatch sb)
        {
            // 1. Glowing alignment & docking laser guides
            for (int i = 0; i < _activeSnapGuides.Count; i++)
            {
                SnapGuide g = _activeSnapGuides[i];
                Color col = g.Kind switch
                {
                    SnapGuideKind.PeerAlign => new Color(69, 230, 255),
                    SnapGuideKind.PeerDock => new Color(92, 232, 144),
                    SnapGuideKind.UiModEdge => new Color(200, 140, 255),
                    _ => new Color(255, 216, 77)
                };
                if (g.Vertical)
                {
                    int x = (int)Math.Round(g.Pos);
                    int y0 = Math.Clamp((int)Math.Floor(g.SpanStart), 0, _vpH);
                    int y1 = Math.Clamp((int)Math.Ceiling(g.SpanEnd), 0, _vpH);
                    int h = Math.Max(2, y1 - y0);
                    sb.Draw(_pixel, new Rectangle(x - 2, y0, 5, h), col * 0.28f);
                    sb.Draw(_pixel, new Rectangle(x, y0, 2, h), col * 0.96f);
                }
                else
                {
                    int y = (int)Math.Round(g.Pos);
                    int x0 = Math.Clamp((int)Math.Floor(g.SpanStart), 0, _vpW);
                    int x1 = Math.Clamp((int)Math.Ceiling(g.SpanEnd), 0, _vpW);
                    int w = Math.Max(2, x1 - x0);
                    sb.Draw(_pixel, new Rectangle(x0, y - 2, w, 5), col * 0.28f);
                    sb.Draw(_pixel, new Rectangle(x0, y, w, 2), col * 0.96f);
                }
            }

            // 2. Peer-dock distance badges (e.g. "10px")
            Color mint = new Color(92, 232, 144);
            for (int i = 0; i < _activeSnapGaps.Count; i++)
            {
                SnapGapBadge gb = _activeSnapGaps[i];
                Rectangle gr = gb.GapRect;
                if (gb.Horizontal)
                {
                    int cy = gr.Center.Y;
                    sb.Draw(_pixel, new Rectangle(gr.X, cy - 1, Math.Max(2, gr.Width), 2), mint * 0.92f);
                    sb.Draw(_pixel, new Rectangle(gr.X, cy - 6, 2, 12), mint * 0.92f);
                    sb.Draw(_pixel, new Rectangle(gr.Right - 2, cy - 6, 2, 12), mint * 0.92f);
                }
                else
                {
                    int cx = gr.Center.X;
                    sb.Draw(_pixel, new Rectangle(cx - 1, gr.Y, 2, Math.Max(2, gr.Height)), mint * 0.92f);
                    sb.Draw(_pixel, new Rectangle(cx - 6, gr.Y, 12, 2), mint * 0.92f);
                    sb.Draw(_pixel, new Rectangle(cx - 6, gr.Bottom - 2, 12, 2), mint * 0.92f);
                }
                if (!string.IsNullOrEmpty(gb.Text))
                {
                    int bw = Math.Max(34, gb.Text.Length * 9 + 10);
                    int bh = Math.Max(18, _vpH / 44);
                    int bx = Math.Clamp(gr.Center.X - bw / 2, 4, Math.Max(4, _vpW - bw - 4));
                    int by = Math.Clamp(gr.Center.Y - bh / 2, 4, Math.Max(4, _vpH - bh - 4));
                    var pill = new Rectangle(bx, by, bw, bh);
                    sb.Draw(_pixel, pill, new Color(16, 24, 20) * 0.86f);
                    DrawRectOutline(sb, pill, 1, mint * 0.90f);
                    _bridge?.DrawCenteredString(sb, _pixel, gb.Text, pill, mint, 1);
                }
            }

            // 3. Floating live position / size pill above active control while dragging/resizing
            if (!string.IsNullOrEmpty(_editLiveBadgeText) && !_editLiveBadgeAnchor.IsEmpty)
            {
                string badgeTxt = GardenLang.ToAsciiSafe(_editLiveBadgeText);
                int bh = Math.Max(24, _vpH / 34);
                int bw = Math.Max(68, badgeTxt.Length * 10 + 18);
                int bx = GardenLang.ClampInt(_editLiveBadgeAnchor.Center.X - bw / 2, Math.Max(6, _safeLeftPx + 4), Math.Max(6, _vpW - _safeRightPx - bw - 6));
                int by = _editLiveBadgeAnchor.Y - bh - 10;
                if (by < Math.Max(8, _safeTopPx + 6))
                    by = Math.Min(_vpH - bh - 8, _editLiveBadgeAnchor.Bottom + 12);
                var badgeR = new Rectangle(bx, by, bw, bh);
                sb.Draw(_pixel, badgeR, new Color(18, 22, 30) * 0.88f);
                DrawRectOutline(sb, badgeR, 2, new Color(255, 224, 102) * 0.92f);
                _bridge?.DrawCenteredString(sb, _pixel, badgeTxt, badgeR, new Color(255, 246, 210), Math.Max(1, _vpH / 340));
            }
        }

        private void DrawEditInspectorBar(SpriteBatch sb)
        {
            DrawEditStudioPanel(sb, _editInspectorRect);

            float fScale = Math.Clamp(_vpH / 840f, 0.72f, 1.24f);
            int smallFs = Math.Max(1, _vpH / 340);

            // Selected item summary badge
            string selTitle = _editSelected switch
            {
                EditTarget.Joy => "JOY",
                EditTarget.Tool => "USE",
                EditTarget.Act => "ACT",
                EditTarget.TopBar => "HUD",
                EditTarget.Toolbar => "BAR",
                EditTarget.CustomKey => FindCustomKeyById(_editSelectedCustomId)?.Label ?? "KEY",
                _ => ""
            };
            string selDim = "";
            if (_editSelected == EditTarget.CustomKey)
            {
                var cb = FindCustomKeyById(_editSelectedCustomId);
                if (cb != null)
                {
                    Rectangle cr = GetCustomKeyRect(cb);
                    selDim = $"{cr.Width}x{cr.Height}";
                }
            }
            else if (_editSelected == EditTarget.TopBar) selDim = $"{(int)Math.Round(_cfg.HudScale * 100)}%";
            else if (_editSelected == EditTarget.Toolbar) selDim = $"{(int)Math.Round(_cfg.ToolbarSize * 100)}%";
            else
            {
                Rectangle er = GetEditRect(_editSelected);
                if (!er.IsEmpty) selDim = $"{er.Width}x{er.Height}";
            }

            sb.Draw(_pixel, _inspLabelRect, new Color(31, 39, 53));
            DrawRectOutline(sb, _inspLabelRect, 1, new Color(84, 103, 130));
            string fullInfo = string.IsNullOrEmpty(selDim) ? selTitle : $"{selTitle} {selDim}";
            DrawCenteredGameText(sb, _pixel, _bridge, fullInfo, _inspLabelRect, Color.White, fScale * 0.92f, smallFs);

            // Micro-nudge D-pad buttons (< ^ v >) + Size step (- / +)
            Color nudgeTint = new Color(45, 75, 113);
            DrawEditStudioButton(sb, _inspLeftRect, "<", nudgeTint, fScale);
            DrawEditStudioButton(sb, _inspUpRect, "^", nudgeTint, fScale);
            DrawEditStudioButton(sb, _inspDownRect, "v", nudgeTint, fScale);
            DrawEditStudioButton(sb, _inspRightRect, ">", nudgeTint, fScale);

            Color sizeTint = new Color(127, 90, 34);
            DrawEditStudioButton(sb, _inspMinusRect, "-", sizeTint, fScale);
            DrawEditStudioButton(sb, _inspPlusRect, "+", sizeTint, fScale);

            if (_editSelected == EditTarget.CustomKey)
            {
                var cb = FindCustomKeyById(_editSelectedCustomId);
                int sh = cb != null ? cb.Shape : 0;
                string shapeLbl = sh switch
                {
                    1 => GardenLang.L("Sq", "Vuông"),
                    2 => GardenLang.L("Circ", "Tròn"),
                    _ => GardenLang.L("Rect", "CN")
                };
                Color shapeTint = sh == 2 ? new Color(28, 107, 132) : (sh == 1 ? new Color(43, 104, 68) : new Color(102, 63, 144));
                if (!_inspShapeRect.IsEmpty)
                    DrawEditStudioButton(sb, _inspShapeRect, shapeLbl, shapeTint, fScale);

                if (!_inspMatchRect.IsEmpty)
                {
                    string mLbl = _cfg.CustomKeys.Count >= 2 ? GardenLang.L("=ALL", "Đều") : "1:1";
                    DrawEditStudioButton(sb, _inspMatchRect, mLbl, new Color(42, 85, 139), fScale);
                }

                if (!_inspTidyRect.IsEmpty)
                {
                    DrawEditStudioButton(sb, _inspTidyRect, GardenLang.L("Align", "Xếp"), new Color(30, 111, 87), fScale);
                }

                if (!_inspDelRect.IsEmpty)
                {
                    DrawEditStudioButton(sb, _inspDelRect, GardenLang.L("Del", "Xóa"), new Color(151, 49, 62), fScale);
                }
            }
            else if (_editSelected == EditTarget.Toolbar && !_inspFlipSideRect.IsEmpty)
            {
                string sideLbl = _cfg.ToolbarSide == 1 ? GardenLang.L("Left", "Trái") : GardenLang.L("Right", "Phải");
                DrawEditStudioButton(sb, _inspFlipSideRect, sideLbl, new Color(45, 84, 133), fScale);
            }
        }

        private void DrawKeyPickerModal(SpriteBatch sb)
        {
            sb.Draw(_pixel, new Rectangle(0, 0, _vpW, _vpH), Color.Black * 0.46f);
            PixelUi.DrawNativeDialogBox(sb, _pixel, _pickerPanelRect, 1f, drawShadow: true);

            float fBase = Math.Clamp(_vpH / 840f, 0.70f, 1.30f);
            int titleFs = Math.Max(2, _vpH / 260);
            int rightReserve = Math.Max(140, (_pickerPanelRect.Right - _pickerDoneRect.Left) + 18);
            var hdrRect = new Rectangle(_pickerPanelRect.X + 18, _pickerPanelRect.Y + 8, Math.Max(120, _pickerPanelRect.Width - rightReserve - 24), Math.Max(34, _vpH / 16));
            string hdrText = !string.IsNullOrEmpty(_pickerStatusText)
                ? _pickerStatusText
                : GardenLang.L($"Tap PC Keys to Add ({_cfg.CustomKeys.Count}/16)", $"Chạm phím PC để thêm ({_cfg.CustomKeys.Count}/16)");
            DrawCenteredGameText(sb, _pixel, _bridge, hdrText, hdrRect, Game1.textColor, fBase * 0.92f, titleFs);

            PixelUi.DrawNativeButton(sb, _pixel, _bridge, _pickerDoneRect, GardenLang.L("Done", "Xong"), new Color(224, 255, 222), fBase * 0.88f, _vpH, drawShadow: false);
            PixelUi.DrawNativeCloseX(sb, _pickerCloseRect, 1f);

            int cellFs = Math.Max(1, _vpH / 300);
            for (int k = 0; k < PcKeyCatalog.Length; k++)
            {
                Rectangle cell = GetKeyPickerCellRect(k);
                int kc = (int)PcKeyCatalog[k].Key;
                bool alreadyAdded = false;
                for (int j = 0; j < _cfg.CustomKeys.Count; j++)
                {
                    if (_cfg.CustomKeys[j].KeyCode == kc) { alreadyAdded = true; break; }
                }
                PixelUi.DrawPixelPill(sb, _pixel, _bridge, cell, PcKeyCatalog[k].Label,
                    alreadyAdded ? PixelRole.Action : ((k < 12) ? PixelRole.Tool : PixelRole.CustomKey),
                    alreadyAdded, _vpH, cellFs, 0.98f);
                if (alreadyAdded)
                {
                    DrawRectOutline(sb, cell, 2, new Color(92, 232, 144));
                }
            }
        }

        private Rectangle GetKeyPickerCellRect(int index)
        {
            const int cols = 12;
            int rows = (PcKeyCatalog.Length + cols - 1) / cols;
            int padX = Math.Max(14, _pickerPanelRect.Width / 50);
            int topOffset = Math.Max(56, _pickerPanelRect.Height / 8);
            int padB = Math.Max(14, _pickerPanelRect.Height / 28);
            int gap = Math.Max(6, _pickerPanelRect.Width / 120);

            int availW = _pickerPanelRect.Width - padX * 2 - gap * (cols - 1);
            int availH = _pickerPanelRect.Height - topOffset - padB - gap * (rows - 1);
            int cw = Math.Max(24, availW / cols);
            int ch = Math.Max(24, availH / rows);

            int r = index / cols;
            int c = index % cols;
            return new Rectangle(_pickerPanelRect.X + padX + c * (cw + gap), _pickerPanelRect.Y + topOffset + r * (ch + gap), cw, ch);
        }

        private void DrawDashedRectOutline(SpriteBatch sb, Rectangle r, int t, Color c, int dashLen, int gapLen)
        {
            int step = Math.Max(2, dashLen + gapLen);
            for (int x = r.X; x < r.Right; x += step)
            {
                int w = Math.Min(dashLen, r.Right - x);
                sb.Draw(_pixel, new Rectangle(x, r.Y, w, t), c);
                sb.Draw(_pixel, new Rectangle(x, r.Bottom - t, w, t), c);
            }
            for (int y = r.Y; y < r.Bottom; y += step)
            {
                int h = Math.Min(dashLen, r.Bottom - y);
                sb.Draw(_pixel, new Rectangle(r.X, y, t, h), c);
                sb.Draw(_pixel, new Rectangle(r.Right - t, y, t, h), c);
            }
        }

        private void DrawEditableRectBox(SpriteBatch sb, Rectangle r, string label, Color accent, bool selected, bool snappedPeer = false)
        {
            int px = PixelUi.Step(_vpH);
            Color border = selected ? new Color(255, 232, 128) : (snappedPeer ? new Color(69, 230, 255) : accent * 0.88f);
            sb.Draw(_pixel, r, accent * (selected ? 0.26f : 0.14f));
            PixelUi.DrawPixelTileTarget(sb, _pixel, r, border, 0.04f);
            DrawRectOutline(sb, r, selected || snappedPeer ? Math.Max(2, px) : px, border * (selected || snappedPeer ? 0.92f : 0.55f));

            int fs = Math.Max(1, Math.Min(r.Height / 18, Math.Max(2, _vpH / 240)));
            _bridge?.DrawCenteredString(sb, _pixel, label, r, Color.White, fs);

            if (selected)
                DrawOuterResizeHandle(sb, r);
        }

        private void DrawEditableCircleBox(SpriteBatch sb, Vector2 center, float radius, string label, Color accent, bool selected, bool snappedPeer = false)
        {
            int d = (int)(radius * 2f);
            var box = new Rectangle((int)(center.X - radius), (int)(center.Y - radius), d, d);
            PixelUi.DrawPixelMedallion(sb, _pixel, _bridge, box, label, selected ? PixelRole.Active : PixelRole.Neutral, selected, _vpH);
            Color ringCol = selected ? new Color(255, 232, 128) : (snappedPeer ? new Color(69, 230, 255) : accent * 0.85f);
            if (selected || snappedPeer)
                DrawRing(sb, center, radius + 3f, ringCol);
            else
                PixelUi.DrawPixelTileTarget(sb, _pixel, box, ringCol, 0.03f);

            if (selected)
                DrawOuterResizeHandle(sb, box);
        }

        private void DrawEditStudioPanel(SpriteBatch sb, Rectangle r)
        {
            if (r.IsEmpty) return;
            sb.Draw(_pixel, new Rectangle(r.X + 3, r.Y + 4, r.Width, r.Height), Color.Black * 0.55f);
            sb.Draw(_pixel, r, new Color(15, 19, 27) * 0.94f);
            DrawRectOutline(sb, r, 1, new Color(101, 119, 145));
        }

        private void DrawEditStudioButton(SpriteBatch sb, Rectangle r, string text, Color roleColor, float scale, bool enabled = true)
        {
            if (r.IsEmpty) return;
            Color fill = enabled ? roleColor : new Color(43, 49, 61);
            sb.Draw(_pixel, new Rectangle(r.X + 2, r.Y + 3, r.Width, r.Height), Color.Black * 0.55f);
            sb.Draw(_pixel, r, fill);
            DrawRectOutline(sb, r, 1, Color.Lerp(fill, Color.White, enabled ? 0.38f : 0.12f));
            int fs = Math.Max(1, _vpH / 300);
            var shadowText = new Rectangle(r.X + 1, r.Y + 2, r.Width, r.Height);
            DrawCenteredGameText(sb, _pixel, _bridge, text, shadowText, Color.Black * 0.78f, scale, fs);
            DrawCenteredGameText(sb, _pixel, _bridge, text, r, enabled ? Color.White : new Color(151, 161, 177), scale, fs);
        }

        private void DrawToolbarActionButton(SpriteBatch sb, Rectangle r, string text, Color tint, int fontSize)
        {
            int px = PixelUi.Step(_vpH);
            Color hi = new Color(Math.Min(255, tint.R + 42), Math.Min(255, tint.G + 42), Math.Min(255, tint.B + 42));
            Color lo = new Color(Math.Max(0, tint.R - 46), Math.Max(0, tint.G - 46), Math.Max(0, tint.B - 46));
            DrawStardewPixelButton(sb, r, text, tint * 0.92f, hi * 0.90f, lo * 0.90f, Color.White, fontSize, px);
        }

    }
}
