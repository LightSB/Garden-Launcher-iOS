using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;

namespace SDVMobileControls
{
    internal sealed class SaveSlotInfo
    {
        public string SlotId { get; set; }
        public string SaveFolderName { get; set; }
        public string PlayerName { get; set; }
        public string LocationName { get; set; }
        public string Season { get; set; }
        public int DayOfMonth { get; set; }
        public int Year { get; set; }
        public int TimeOfDay { get; set; }
        public int Money { get; set; }
        public int Health { get; set; }
        public int Stamina { get; set; }
        public int MineLevel { get; set; }
        public string SavedAtText { get; set; }
        public string SlotDir { get; set; }
        public bool IsAutoSave { get; set; }

        public string FormatGameTime()
        {
            int hh = (TimeOfDay / 100) % 24;
            int mm = TimeOfDay % 100;
            string ap = hh >= 12 && hh < 24 ? "PM" : "AM";
            int h12 = hh % 12;
            if (h12 == 0) h12 = 12;
            return $"{h12}:{mm:00}{ap}";
        }

        public string FormatHeaderLine()
        {
            string sShort = string.IsNullOrEmpty(Season) ? "SPR" : Season.ToUpperInvariant();
            if (sShort.Length > 3) sShort = sShort.Substring(0, 3);
            string loc = string.IsNullOrEmpty(LocationName) ? "FARM" : LocationName.ToUpperInvariant();
            if (MineLevel > 0 && loc.IndexOf("MINE", StringComparison.OrdinalIgnoreCase) >= 0)
                loc = $"MINE F{MineLevel}";
            if (loc.Length > 15) loc = loc.Substring(0, 15);
            string tag = IsAutoSave ? "[AUTO] " : "";
            return $"{tag}{sShort} {DayOfMonth} Y{Year} {FormatGameTime()} - {loc}";
        }

        public string FormatDetailLine()
        {
            string when = string.IsNullOrEmpty(SavedAtText) ? "" : $" | {SavedAtText}";
            return $"{Money}G | HP {Health} | EN {Stamina}{when}";
        }
    }

    internal sealed class MobileSaveSlotManager
    {
        private readonly IMonitor _monitor;
        private readonly string _slotsRoot;
        private SaveSlotInfo _pendingMeta;
        private string _pendingQuickSaveJsonPath;
        private readonly List<SaveSlotInfo> _cachedSlots = new List<SaveSlotInfo>();
        private string _cachedForSaveFolder;

        public MobileSaveSlotManager(string modDir, IMonitor monitor)
        {
            _monitor = monitor;
            // Bug #19: Store SaveSlots outside Mods/ inside Documents/.garden/SaveSlots/
            // so SMAPI does not scan them and deleting/updating SDVMobileControls never wipes 20 save slots!
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            string gardenSlots = !string.IsNullOrEmpty(docs)
                ? Path.Combine(docs, ".garden", "SaveSlots")
                : Path.Combine(modDir, "SaveSlots");
            _slotsRoot = gardenSlots;
            try { Directory.CreateDirectory(_slotsRoot); } catch { }

            string legacySlots = !string.IsNullOrEmpty(modDir) ? Path.Combine(modDir, "SaveSlots") : null;
            if (!string.IsNullOrEmpty(legacySlots) &&
                !string.Equals(Path.GetFullPath(legacySlots), Path.GetFullPath(_slotsRoot), StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(legacySlots))
            {
                try
                {
                    MigrateDirectoryMerge(legacySlots, _slotsRoot);
                    Directory.Delete(legacySlots, recursive: true);
                }
                catch { }
            }
        }

        private static void MigrateDirectoryMerge(string srcDir, string dstDir)
        {
            Directory.CreateDirectory(dstDir);
            foreach (string f in Directory.GetFiles(srcDir))
            {
                string dstFile = Path.Combine(dstDir, Path.GetFileName(f));
                if (!File.Exists(dstFile))
                    File.Copy(f, dstFile, overwrite: false);
            }
            foreach (string sub in Directory.GetDirectories(srcDir))
            {
                MigrateDirectoryMerge(sub, Path.Combine(dstDir, Path.GetFileName(sub)));
            }
        }

        private static int CopyDirectoryRecursive(string srcDir, string dstDir, bool skipTempOld)
        {
            Directory.CreateDirectory(dstDir);
            int copied = 0;
            foreach (string src in Directory.GetFiles(srcDir))
            {
                string fn = Path.GetFileName(src);
                if (skipTempOld && (fn.EndsWith("_old", StringComparison.OrdinalIgnoreCase) ||
                                    fn.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                                    fn.EndsWith(".restore_tmp", StringComparison.OrdinalIgnoreCase)))
                    continue;
                string dst = Path.Combine(dstDir, fn);
                string tmp = dst + ".restore_tmp";
                File.Copy(src, tmp, overwrite: true);
                File.Move(tmp, dst, overwrite: true);
                copied++;
            }
            foreach (string sub in Directory.GetDirectories(srcDir))
            {
                string dn = Path.GetFileName(sub);
                if (string.IsNullOrEmpty(dn) || dn.StartsWith(".", StringComparison.Ordinal))
                    continue;
                copied += CopyDirectoryRecursive(sub, Path.Combine(dstDir, dn), skipTempOld);
            }
            return copied;
        }

        private static void CleanStaleTargetEntries(string snapDir, string targetDir)
        {
            try
            {
                foreach (string f in Directory.GetFiles(targetDir))
                {
                    string fn = Path.GetFileName(f);
                    if (fn.EndsWith("_old", StringComparison.OrdinalIgnoreCase) ||
                        fn.EndsWith("_svbak", StringComparison.OrdinalIgnoreCase) ||
                        fn.StartsWith(".", StringComparison.Ordinal))
                        continue;
                    if (!File.Exists(Path.Combine(snapDir, fn)))
                    {
                        try { File.Delete(f); } catch { }
                    }
                }
                foreach (string sub in Directory.GetDirectories(targetDir))
                {
                    string dn = Path.GetFileName(sub);
                    if (string.IsNullOrEmpty(dn) || dn.StartsWith(".", StringComparison.Ordinal))
                        continue;
                    string snapSub = Path.Combine(snapDir, dn);
                    if (!Directory.Exists(snapSub))
                    {
                        try { Directory.Delete(sub, recursive: true); } catch { }
                    }
                    else
                    {
                        CleanStaleTargetEntries(snapSub, sub);
                    }
                }
            }
            catch { }
        }

        public IReadOnlyList<SaveSlotInfo> GetSlotsForCurrentSave(bool forceRefresh = false)
        {
            string folder = GetCurrentSaveFolderName();
            if (!forceRefresh && folder == _cachedForSaveFolder)
                return _cachedSlots;

            _cachedSlots.Clear();
            _cachedForSaveFolder = folder;
            if (string.IsNullOrEmpty(folder))
                return _cachedSlots;

            string charDir = Path.Combine(_slotsRoot, SanitizeName(folder));
            if (!Directory.Exists(charDir))
                return _cachedSlots;

            try
            {
                string[] dirs = Directory.GetDirectories(charDir);
                Array.Sort(dirs, (a, b) => string.CompareOrdinal(Path.GetFileName(b), Path.GetFileName(a)));
                foreach (string d in dirs)
                {
                    string metaPath = Path.Combine(d, "meta.txt");
                    if (!File.Exists(metaPath))
                        continue;
                    SaveSlotInfo info = ReadMeta(metaPath, d);
                    if (info != null)
                        _cachedSlots.Add(info);
                }
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[SaveSlots] Error listing slots: {ex.Message}", LogLevel.Warn);
            }

            return _cachedSlots;
        }

        private const string AutoSaveSlotId = "99999999_AUTOSAVE";

        public void BeginPendingSnapshot(PadBridge bridge, bool isAutoSave = false)
        {
            string folder = GetCurrentSaveFolderName();
            if (string.IsNullOrEmpty(folder) || Game1.player == null)
                return;

            int mineLvl = 0;
            try
            {
                if (Game1.currentLocation is MineShaft ms)
                    mineLvl = ms.mineLevel;
            }
            catch { }

            string loc = Game1.currentLocation?.DisplayName;
            if (string.IsNullOrEmpty(loc))
                loc = Game1.currentLocation?.Name ?? "Farm";

            DateTime now = DateTime.Now;
            _pendingMeta = new SaveSlotInfo
            {
                SlotId = isAutoSave ? AutoSaveSlotId : now.ToString("yyyyMMdd_HHmmss_fff"),
                SaveFolderName = folder,
                PlayerName = Game1.player.Name ?? "Farmer",
                LocationName = StripNonAsciiForOverlay(loc),
                Season = Game1.currentSeason ?? "spring",
                DayOfMonth = Game1.dayOfMonth,
                Year = Game1.year,
                TimeOfDay = Game1.timeOfDay,
                Money = Game1.player.Money,
                Health = Game1.player.health,
                Stamina = (int)Math.Round(Game1.player.Stamina),
                MineLevel = mineLvl,
                SavedAtText = now.ToString("HH:mm dd/MM"),
                IsAutoSave = isAutoSave
            };
            _pendingQuickSaveJsonPath = bridge?.GetQuickSaveStateFilePath(folder);
        }

        public void CancelPendingSnapshot()
        {
            _pendingMeta = null;
            _pendingQuickSaveJsonPath = null;
        }

        public bool FinalizePendingSnapshot(out string savedSummary)
        {
            savedSummary = null;
            if (_pendingMeta == null)
                return false;

            SaveSlotInfo meta = _pendingMeta;
            string qsPath = _pendingQuickSaveJsonPath;
            _pendingMeta = null;
            _pendingQuickSaveJsonPath = null;

            try
            {
                string saveDir = Constants.CurrentSavePath;
                if (string.IsNullOrEmpty(saveDir) || !Directory.Exists(saveDir))
                    return false;

                string charDir = Path.Combine(_slotsRoot, SanitizeName(meta.SaveFolderName));
                string slotDir = Path.Combine(charDir, meta.SlotId);
                string filesDir = Path.Combine(slotDir, "save_files");
                string stagingDir = Path.Combine(slotDir, "save_files.staging");
                string oldDir = Path.Combine(slotDir, "save_files.old");

                Directory.CreateDirectory(slotDir);
                if (Directory.Exists(stagingDir))
                {
                    try { Directory.Delete(stagingDir, recursive: true); } catch { }
                }
                Directory.CreateDirectory(stagingDir);

                int copied = CopyDirectoryRecursive(saveDir, stagingDir, skipTempOld: true);
                if (copied == 0 || !ValidateSaveSnapshotDir(stagingDir, meta.SaveFolderName))
                {
                    try { Directory.Delete(stagingDir, recursive: true); } catch { }
                    _monitor?.Log($"[SaveSlots] Staging snapshot incomplete for '{meta.SlotId}' (copied={copied}); preserving prior slot.", LogLevel.Warn);
                    return false;
                }

                // Atomic directory swap: save_files -> save_files.old, staging -> save_files, then remove save_files.old
                if (Directory.Exists(oldDir))
                {
                    try { Directory.Delete(oldDir, recursive: true); } catch { }
                }
                bool movedOld = false;
                try
                {
                    if (Directory.Exists(filesDir))
                    {
                        Directory.Move(filesDir, oldDir);
                        movedOld = true;
                    }
                    Directory.Move(stagingDir, filesDir);
                }
                catch
                {
                    if (movedOld && !Directory.Exists(filesDir) && Directory.Exists(oldDir))
                    {
                        try { Directory.Move(oldDir, filesDir); } catch { }
                    }
                    try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true); } catch { }
                    throw;
                }
                if (Directory.Exists(oldDir))
                {
                    try { Directory.Delete(oldDir, recursive: true); } catch { }
                }

                if (!string.IsNullOrEmpty(qsPath) && File.Exists(qsPath))
                {
                    string qsDst = Path.Combine(slotDir, "quicksave.json");
                    string qsTmp = qsDst + ".tmp";
                    File.Copy(qsPath, qsTmp, overwrite: true);
                    if (File.Exists(qsDst)) File.Delete(qsDst);
                    File.Move(qsTmp, qsDst);
                }

                meta.SlotDir = slotDir;
                string metaDst = Path.Combine(slotDir, "meta.txt");
                string metaTmp = metaDst + ".tmp";
                WriteMeta(metaTmp, meta);
                if (File.Exists(metaDst)) File.Delete(metaDst);
                File.Move(metaTmp, metaDst);

                PruneOldSlots(charDir, maxKeep: 20);
                GetSlotsForCurrentSave(forceRefresh: true);

                savedSummary = meta.FormatHeaderLine();
                _monitor?.Log($"[SaveSlots] Saved snapshot '{meta.SlotId}': {savedSummary} ({copied} files)", LogLevel.Info);
                return true;
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[SaveSlots] Failed to finalize snapshot: {ex.Message}", LogLevel.Warn);
                return false;
            }
        }

        private static bool ValidateSaveSnapshotDir(string dir, string saveFolderName)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return false;
            string sgi = Path.Combine(dir, "SaveGameInfo");
            if (!File.Exists(sgi) || new FileInfo(sgi).Length <= 0)
                return false;
            if (!string.IsNullOrEmpty(saveFolderName))
            {
                string mainXml = Path.Combine(dir, saveFolderName);
                if (File.Exists(mainXml) && new FileInfo(mainXml).Length > 0)
                    return true;
            }
            // Fallback: verify at least one non-empty non-SaveGameInfo save XML exists
            foreach (string f in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(f);
                if (string.Equals(name, "SaveGameInfo", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.EndsWith("_old", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_STARDEWVALLEYTMP", StringComparison.OrdinalIgnoreCase)) continue;
                if (new FileInfo(f).Length > 0) return true;
            }
            return false;
        }

        public bool RestoreAndLoadSlot(SaveSlotInfo slot, PadBridge bridge, out string message)
        {
            message = GardenLang.L("CANNOT LOAD SAVE", "KHONG THE TAI BAN LUU");
            if (slot == null || string.IsNullOrEmpty(slot.SlotDir) || bridge == null)
                return false;
            if (Game1.IsMultiplayer && !Game1.IsMasterGame)
            {
                message = GardenLang.L("HOST ONLY CAN LOAD", "CHI CHU PHONG MOI TAI DUOC");
                return false;
            }
            if (bridge.IsMiddaySaving() || bridge.IsQuickSaveReloading())
            {
                message = GardenLang.L("SAVE / LOAD IN PROGRESS", "DANG XU LY LUU / TAI");
                return false;
            }

            string restoreBakDir = null;
            string targetSaveDir = Constants.CurrentSavePath;
            try
            {
                string filesDir = Path.Combine(slot.SlotDir, "save_files");
                if (!Directory.Exists(filesDir) || string.IsNullOrEmpty(targetSaveDir) || !Directory.Exists(targetSaveDir))
                {
                    message = GardenLang.L("MISSING SAVE FILES", "THIEU FILE BAN LUU");
                    return false;
                }

                // H22e fix: Validate SaveGameInfo + main XML (>0 bytes) BEFORE touching the live save directory!
                if (!ValidateSaveSnapshotDir(filesDir, slot.SaveFolderName))
                {
                    message = GardenLang.L("CORRUPT SAVE SNAPSHOT", "BAN LUU BI HONG");
                    return false;
                }

                string snapQs = Path.Combine(slot.SlotDir, "quicksave.json");
                string liveQs = bridge.GetQuickSaveStateFilePath(slot.SaveFolderName);
                bool hasSnapQs = File.Exists(snapQs);
                if (!hasSnapQs && string.IsNullOrEmpty(liveQs))
                {
                    message = GardenLang.L("MISSING QUICKSAVE STATE", "THIEU TRANG THAI LUU NHANH");
                    return false;
                }

                // Back up live save directory before mutating so any mid-copy I/O failure rolls back cleanly!
                string cleanTarget = targetSaveDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                restoreBakDir = cleanTarget + ".sdv_restore_bak";
                if (Directory.Exists(restoreBakDir))
                {
                    try { Directory.Delete(restoreBakDir, recursive: true); } catch { }
                }
                Directory.CreateDirectory(restoreBakDir);
                CopyDirectoryRecursive(targetSaveDir, restoreBakDir, skipTempOld: false);

                // 1. Copy snapshot save XMLs & mod subdirectories recursively, and clean stale later-day entries
                CopyDirectoryRecursive(filesDir, targetSaveDir, skipTempOld: false);
                CleanStaleTargetEntries(filesDir, targetSaveDir);

                // 2. Restore snapshot quicksave.json (or synthesize clean morning/slot state and NEVER leave a stale newer liveQs!)
                if (!string.IsNullOrEmpty(liveQs))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(liveQs));
                    if (hasSnapQs)
                    {
                        File.Copy(snapQs, liveQs, overwrite: true);
                    }
                    else
                    {
                        string escFolder = (slot.SaveFolderName ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
                        string escTime = (slot.FormatGameTime() ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
                        string synthJson = $"{{\"SaveFolderName\":\"{escFolder}\",\"TimeOfDay\":{Math.Max(600, slot.TimeOfDay)},\"Health\":{Math.Max(1, slot.Health)},\"Stamina\":{Math.Max(1, slot.Stamina)},\"MineLevel\":{slot.MineLevel},\"TimestampText\":\"{escTime}\"}}";
                        File.WriteAllText(liveQs, synthJson, Encoding.UTF8);
                    }
                    bridge.InvalidateQuickSaveCache();
                }

                // 3. Trigger QuickSaveManager.QuickLoad() BEFORE deleting rollback backup!
                //    If QuickLoad fails, restore targetSaveDir cleanly so live save data is never lost or corrupted.
                bool loaded = bridge.TryQuickLoad(out message);
                if (loaded)
                {
                    try { if (Directory.Exists(restoreBakDir)) Directory.Delete(restoreBakDir, recursive: true); } catch { }
                    restoreBakDir = null;
                    return true;
                }

                if (!string.IsNullOrEmpty(restoreBakDir) && Directory.Exists(restoreBakDir) && !string.IsNullOrEmpty(targetSaveDir))
                {
                    try
                    {
                        CopyDirectoryRecursive(restoreBakDir, targetSaveDir, skipTempOld: false);
                        CleanStaleTargetEntries(restoreBakDir, targetSaveDir);
                        Directory.Delete(restoreBakDir, recursive: true);
                        bridge.InvalidateQuickSaveCache();
                    }
                    catch { }
                    restoreBakDir = null;
                }
                return false;
            }
            catch (Exception ex)
            {
                if (!string.IsNullOrEmpty(restoreBakDir) && Directory.Exists(restoreBakDir) && !string.IsNullOrEmpty(targetSaveDir))
                {
                    try
                    {
                        CopyDirectoryRecursive(restoreBakDir, targetSaveDir, skipTempOld: false);
                        CleanStaleTargetEntries(restoreBakDir, targetSaveDir);
                        Directory.Delete(restoreBakDir, recursive: true);
                    }
                    catch { }
                }
                message = GardenLang.L("LOAD ERROR: ", "LOI TAI: ") + ex.Message;
                _monitor?.Log($"[SaveSlots] RestoreAndLoadSlot error: {ex}", LogLevel.Warn);
                return false;
            }
        }

        public bool DeleteSlot(SaveSlotInfo slot)
        {
            if (slot == null || string.IsNullOrEmpty(slot.SlotDir))
                return false;
            try
            {
                if (Directory.Exists(slot.SlotDir))
                    Directory.Delete(slot.SlotDir, recursive: true);
                GetSlotsForCurrentSave(forceRefresh: true);
                return true;
            }
            catch (Exception ex)
            {
                _monitor?.Log($"[SaveSlots] DeleteSlot error: {ex.Message}", LogLevel.Warn);
                return false;
            }
        }

        private static void PruneOldSlots(string charDir, int maxKeep)
        {
            try
            {
                string[] allDirs = Directory.GetDirectories(charDir);
                var manualDirs = new List<string>(allDirs.Length);
                for (int i = 0; i < allDirs.Length; i++)
                {
                    if (!string.Equals(Path.GetFileName(allDirs[i]), AutoSaveSlotId, StringComparison.OrdinalIgnoreCase))
                        manualDirs.Add(allDirs[i]);
                }
                if (manualDirs.Count <= maxKeep) return;
                manualDirs.Sort((a, b) => string.CompareOrdinal(Path.GetFileName(b), Path.GetFileName(a)));
                for (int i = maxKeep; i < manualDirs.Count; i++)
                {
                    try { Directory.Delete(manualDirs[i], recursive: true); } catch { }
                }
            }
            catch { }
        }

        private static string GetCurrentSaveFolderName()
        {
            if (!string.IsNullOrEmpty(Constants.SaveFolderName))
                return Constants.SaveFolderName;
            if (Game1.player != null && Game1.uniqueIDForThisGame != 0)
                return $"{Game1.player.Name}_{Game1.uniqueIDForThisGame}";
            return null;
        }

        private static string SanitizeName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "default";
            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                    sb.Append(c);
                else
                    sb.Append('_');
            }
            return sb.Length > 0 ? sb.ToString() : "default";
        }

        private static string StripNonAsciiForOverlay(string s)
        {
            if (string.IsNullOrEmpty(s)) return "FARM";
            // OverlayFont renders crisp ASCII glyphs; strip diacritics cleanly while keeping readable names
            string norm = s.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(norm.Length);
            for (int i = 0; i < norm.Length; i++)
            {
                char c = norm[i];
                if (c == '\u0111') { sb.Append('d'); continue; }
                if (c == '\u0110') { sb.Append('D'); continue; }
                if (c >= 32 && c <= 126) sb.Append(c);
            }
            string res = sb.ToString().Trim();
            return res.Length > 0 ? res : "FARM";
        }

        private static void WriteMeta(string path, SaveSlotInfo m)
        {
            var sb = new StringBuilder();
            sb.AppendLine("slotId=" + (m.SlotId ?? ""));
            sb.AppendLine("saveFolder=" + (m.SaveFolderName ?? ""));
            sb.AppendLine("player=" + (m.PlayerName ?? ""));
            sb.AppendLine("location=" + (m.LocationName ?? ""));
            sb.AppendLine("season=" + (m.Season ?? "spring"));
            sb.AppendLine("day=" + m.DayOfMonth);
            sb.AppendLine("year=" + m.Year);
            sb.AppendLine("time=" + m.TimeOfDay);
            sb.AppendLine("money=" + m.Money);
            sb.AppendLine("health=" + m.Health);
            sb.AppendLine("stamina=" + m.Stamina);
            sb.AppendLine("mineLevel=" + m.MineLevel);
            sb.AppendLine("savedAt=" + (m.SavedAtText ?? ""));
            sb.AppendLine("isAuto=" + (m.IsAutoSave ? "1" : "0"));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }

        private static SaveSlotInfo ReadMeta(string path, string slotDir)
        {
            try
            {
                var info = new SaveSlotInfo { SlotDir = slotDir, SlotId = Path.GetFileName(slotDir) };
                if (string.Equals(info.SlotId, AutoSaveSlotId, StringComparison.OrdinalIgnoreCase))
                    info.IsAutoSave = true;
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = raw.Substring(0, eq).Trim();
                    string v = raw.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "slotId": info.SlotId = v; break;
                        case "saveFolder": info.SaveFolderName = v; break;
                        case "player": info.PlayerName = v; break;
                        case "location": info.LocationName = v; break;
                        case "season": info.Season = v; break;
                        case "day": int.TryParse(v, out int d); info.DayOfMonth = d; break;
                        case "year": int.TryParse(v, out int y); info.Year = y; break;
                        case "time": int.TryParse(v, out int t); info.TimeOfDay = t; break;
                        case "money": int.TryParse(v, out int mo); info.Money = mo; break;
                        case "health": int.TryParse(v, out int hp); info.Health = hp; break;
                        case "stamina": int.TryParse(v, out int st); info.Stamina = st; break;
                        case "mineLevel": int.TryParse(v, out int ml); info.MineLevel = ml; break;
                        case "savedAt": info.SavedAtText = v; break;
                        case "isAuto": info.IsAutoSave = (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)); break;
                    }
                }
                return info;
            }
            catch
            {
                return null;
            }
        }
    }
}
