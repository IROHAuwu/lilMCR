using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace lilMCR.BodyStudio
{
    /// <summary>
    /// Project-scoped persistent JSON library for user-saved Body Studio presets stored inside
    /// Assets/!Macaron_edit/UserPresets/BodyStudio so presets live cleanly inside Unity.
    /// </summary>
    internal static class BodyStudioUserPresetStore
    {
        public const string DefaultAssetFolder = "Assets/!Macaron_edit/UserPresets/BodyStudio";

        [Serializable]
        private sealed class UserPresetLibraryFile
        {
            public int version = BodyStudioPreset.CurrentFormatVersion;
            public List<BodyStudioPresetData> presets = new List<BodyStudioPresetData>();
        }

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly Dictionary<string, string> s_idToFilePath = new Dictionary<string, string>(StringComparer.Ordinal);
        private static double nextFsCheck;
        private static List<BodyStudioPresetData> s_cache;
        private static string s_fingerprint;
        private static string s_overrideDirectory;

        internal static void SetOverrideDirectoryForTests(string dirPath)
        {
            s_overrideDirectory = string.IsNullOrWhiteSpace(dirPath) ? null : Path.GetFullPath(dirPath);
            InvalidateCache();
        }

        public static string GetStorageAssetFolder()
        {
            return DefaultAssetFolder;
        }

        public static string GetStorageDirectory()
        {
            if (!string.IsNullOrWhiteSpace(s_overrideDirectory))
                return s_overrideDirectory;

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.GetFullPath(Path.Combine(projectRoot, DefaultAssetFolder));
        }

        public static string GetExistingInitialDirectory()
        {
            string dir = GetStorageDirectory();
            return Directory.Exists(dir) ? dir : Application.dataPath;
        }

        public static string ToAssetPath(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return null;
            string dataFull = Path.GetFullPath(Application.dataPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string targetFull = Path.GetFullPath(fullPath);

            if (string.Equals(targetFull, dataFull, StringComparison.OrdinalIgnoreCase))
                return "Assets";

            string prefix = dataFull + Path.DirectorySeparatorChar;
            if (!targetFull.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return null;

            string rel = targetFull.Substring(prefix.Length).Replace('\\', '/');
            return "Assets/" + rel;
        }

        public static void EnsureStorageFolderExists()
        {
            if (!string.IsNullOrWhiteSpace(s_overrideDirectory))
            {
                Directory.CreateDirectory(s_overrideDirectory);
                return;
            }

            if (!AssetDatabase.IsValidFolder("Assets/!Macaron_edit"))
                AssetDatabase.CreateFolder("Assets", "!Macaron_edit");
            if (!AssetDatabase.IsValidFolder("Assets/!Macaron_edit/UserPresets"))
                AssetDatabase.CreateFolder("Assets/!Macaron_edit", "UserPresets");
            if (!AssetDatabase.IsValidFolder(DefaultAssetFolder))
                AssetDatabase.CreateFolder("Assets/!Macaron_edit/UserPresets", "BodyStudio");
        }

        public static void RevealInUnityProject()
        {
            EnsureStorageFolderExists();
            UnityEngine.Object folderObj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(DefaultAssetFolder);
            if (folderObj != null)
            {
                EditorUtility.FocusProjectWindow();
                Selection.activeObject = folderObj;
                EditorGUIUtility.PingObject(folderObj);
            }
        }

        public static void InvalidateCache()
        {
            nextFsCheck = 0;
            s_cache = null;
            s_fingerprint = null;
            s_idToFilePath.Clear();
        }

        public static IReadOnlyList<BodyStudioPresetData> LoadAll(bool forceReload = false)
        {
            double now = EditorApplication.timeSinceStartup;
            if (!forceReload && s_cache != null &&
                (Event.current == null || Event.current.type != EventType.Layout || now < nextFsCheck))
                return s_cache;
            nextFsCheck = now + 1.0;
            string dir = GetStorageDirectory();
            if (!Directory.Exists(dir))
            {
                s_cache = new List<BodyStudioPresetData>();
                s_fingerprint = "";
                s_idToFilePath.Clear();
                return s_cache;
            }

            string[] files = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            string fp = ComputeDirectoryFingerprint(files);

            if (!forceReload && s_cache != null && string.Equals(fp, s_fingerprint, StringComparison.Ordinal))
                return s_cache;

            var loaded = new List<BodyStudioPresetData>(files.Length);
            var idMap = new Dictionary<string, string>(StringComparer.Ordinal);
            var usedIds = new HashSet<string>(StringComparer.Ordinal);

            for (int f = 0; f < files.Length; f++)
            {
                string filePath = files[f];
                try
                {
                    string json = File.ReadAllText(filePath, Utf8NoBom);
                    if (string.IsNullOrWhiteSpace(json)) continue;

                    if (LooksLikeLibraryBundle(json))
                    {
                        var lib = new UserPresetLibraryFile();
                        JsonUtility.FromJsonOverwrite(json, lib);
                        if (lib.presets != null)
                        {
                            for (int i = 0; i < lib.presets.Count; i++)
                            {
                                BodyStudioPresetData item = NormalizeLoadedEntry(lib.presets[i], filePath, usedIds);
                                if (item == null) continue;
                                loaded.Add(item);
                                idMap[item.id] = filePath;
                            }
                        }
                    }
                    else if (BodyStudioPreset.TryFromJson(json, out BodyStudioPresetData single, out _))
                    {
                        BodyStudioPresetData item = NormalizeLoadedEntry(single, filePath, usedIds);
                        if (item != null)
                        {
                            loaded.Add(item);
                            idMap[item.id] = filePath;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[lilMCR Body Studio] Failed to load preset file '" + Path.GetFileName(filePath) + "': " + ex.Message);
                }
            }

            loaded.Sort((a, b) =>
            {
                int t = string.Compare(b.savedAtUtc ?? "", a.savedAtUtc ?? "", StringComparison.Ordinal);
                if (t != 0) return t;
                return string.Compare(a.name ?? "", b.name ?? "", StringComparison.OrdinalIgnoreCase);
            });

            s_idToFilePath.Clear();
            foreach (var kv in idMap)
                s_idToFilePath[kv.Key] = kv.Value;

            s_cache = loaded;
            s_fingerprint = fp;
            return s_cache;
        }

        public static BodyStudioPresetData SaveNew(string name, string description, BodyStudioDraft draft)
        {
            EnsureStorageFolderExists();
            string dir = GetStorageDirectory();
            string cleanName = string.IsNullOrWhiteSpace(name) ? "Custom Preset" : name.Trim();
            string cleanDesc = description != null ? description.Trim() : "";

            BodyMainParams m = draft != null ? draft.main : BodyMainParams.Default();
            BodyFineParams f = draft != null ? draft.fine : BodyFineParams.Default();
            m.Clamp();
            f.Clamp();

            var entry = new BodyStudioPresetData
            {
                version = BodyStudioPreset.CurrentFormatVersion,
                id = Guid.NewGuid().ToString("N"),
                name = cleanName,
                description = cleanDesc,
                savedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                category = BodyStudioPresetCategory.User,
                targetHeadRatio = 0f,
                main = m,
                fine = f,
            };

            string filePath = BuildUniqueFilePath(dir, cleanName, null);
            if (!WriteSinglePresetFile(filePath, entry)) return null;
            InvalidateCache();
            return entry.Clone();
        }

        public static bool Overwrite(string id, string name, string description, BodyStudioDraft draft)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            if (!s_idToFilePath.TryGetValue(id, out string filePath) || !File.Exists(filePath))
            {
                LoadAll(true);
                if (!s_idToFilePath.TryGetValue(id, out filePath) || !File.Exists(filePath))
                    return false;
            }

            BodyMainParams m = draft != null ? draft.main : BodyMainParams.Default();
            BodyFineParams f = draft != null ? draft.fine : BodyFineParams.Default();
            m.Clamp();
            f.Clamp();

            string json = File.ReadAllText(filePath, Utf8NoBom);
            if (LooksLikeLibraryBundle(json))
            {
                var lib = new UserPresetLibraryFile();
                JsonUtility.FromJsonOverwrite(json, lib);
                if (lib.presets == null) return false;
                bool updated = false;
                for (int i = 0; i < lib.presets.Count; i++)
                {
                    if (!string.Equals(lib.presets[i].id, id, StringComparison.Ordinal)) continue;
                    if (!string.IsNullOrWhiteSpace(name)) lib.presets[i].name = name.Trim();
                    if (description != null) lib.presets[i].description = description.Trim();
                    lib.presets[i].savedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    lib.presets[i].main = m;
                    lib.presets[i].fine = f;
                    updated = true;
                    break;
                }
                if (!updated) return false;
                if (!TryWriteJsonWithLf(filePath, JsonUtility.ToJson(lib, true))) return false;
                ImportAssetIfInsideProject(filePath);
                InvalidateCache();
                return true;
            }

            var entry = new BodyStudioPresetData();
            JsonUtility.FromJsonOverwrite(json, entry);
            entry.id = id;
            entry.version = BodyStudioPreset.CurrentFormatVersion;
            entry.category = BodyStudioPresetCategory.User;
            if (!string.IsNullOrWhiteSpace(name)) entry.name = name.Trim();
            if (description != null) entry.description = description.Trim();
            entry.savedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            entry.main = m;
            entry.fine = f;

            if (!WriteSinglePresetFile(filePath, entry)) return false;
            InvalidateCache();
            return true;
        }

        public static bool Rename(string id, string newName, string newDescription)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(newName)) return false;
            if (!s_idToFilePath.TryGetValue(id, out string filePath) || !File.Exists(filePath))
            {
                LoadAll(true);
                if (!s_idToFilePath.TryGetValue(id, out filePath) || !File.Exists(filePath))
                    return false;
            }

            string cleanName = newName.Trim();
            string json = File.ReadAllText(filePath, Utf8NoBom);
            if (LooksLikeLibraryBundle(json))
            {
                var lib = new UserPresetLibraryFile();
                JsonUtility.FromJsonOverwrite(json, lib);
                if (lib.presets == null) return false;
                bool updated = false;
                for (int i = 0; i < lib.presets.Count; i++)
                {
                    if (!string.Equals(lib.presets[i].id, id, StringComparison.Ordinal)) continue;
                    lib.presets[i].name = cleanName;
                    if (newDescription != null) lib.presets[i].description = newDescription.Trim();
                    updated = true;
                    break;
                }
                if (!updated) return false;
                if (!TryWriteJsonWithLf(filePath, JsonUtility.ToJson(lib, true))) return false;
                ImportAssetIfInsideProject(filePath);
                InvalidateCache();
                return true;
            }

            var entry = new BodyStudioPresetData();
            JsonUtility.FromJsonOverwrite(json, entry);
            entry.id = id;
            entry.version = BodyStudioPreset.CurrentFormatVersion;
            entry.category = BodyStudioPresetCategory.User;
            entry.name = cleanName;
            if (newDescription != null) entry.description = newDescription.Trim();
            if (!WriteSinglePresetFile(filePath, entry)) return false;

            string dir = Path.GetDirectoryName(filePath);
            string desiredBase = SanitizeFileName(cleanName);
            string currentBase = Path.GetFileNameWithoutExtension(filePath);
            if (!string.Equals(desiredBase, currentBase, StringComparison.OrdinalIgnoreCase))
            {
                string desiredPath = BuildUniqueFilePath(dir, cleanName, filePath);
                if (!string.Equals(desiredPath, filePath, StringComparison.OrdinalIgnoreCase))
                {
                    string srcAsset = ToAssetPath(filePath);
                    string dstName = Path.GetFileNameWithoutExtension(desiredPath);
                    if (!string.IsNullOrEmpty(srcAsset))
                    {
                        AssetDatabase.RenameAsset(srcAsset, dstName);
                    }
                    else
                    {
                        File.Move(filePath, desiredPath);
                    }
                }
            }

            InvalidateCache();
            return true;
        }

        public static bool Delete(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            if (!s_idToFilePath.TryGetValue(id, out string filePath) || !File.Exists(filePath))
            {
                LoadAll(true);
                if (!s_idToFilePath.TryGetValue(id, out filePath) || !File.Exists(filePath))
                    return false;
            }

            string json = File.ReadAllText(filePath, Utf8NoBom);
            if (LooksLikeLibraryBundle(json))
            {
                var lib = new UserPresetLibraryFile();
                JsonUtility.FromJsonOverwrite(json, lib);
                if (lib.presets == null) return false;
                int removed = lib.presets.RemoveAll(p => string.Equals(p.id, id, StringComparison.Ordinal));
                if (removed <= 0) return false;
                if (lib.presets.Count == 0)
                    DeletePresetFile(filePath);
                else
                {
                    if (!TryWriteJsonWithLf(filePath, JsonUtility.ToJson(lib, true))) return false;
                    ImportAssetIfInsideProject(filePath);
                }
                InvalidateCache();
                return true;
            }

            DeletePresetFile(filePath);
            InvalidateCache();
            return true;
        }

        public static BodyStudioPresetData ImportPreset(BodyStudioPresetData data)
        {
            if (data == null) return null;
            var draft = new BodyStudioDraft { main = data.main, fine = data.fine };
            return SaveNew(data.name, data.description, draft);
        }

        private static bool LooksLikeLibraryBundle(string json)
        {
            // With the colon only the key matches, not a preset of that name.
            return Regex.IsMatch(json, "\"presets\"\\s*:");
        }

        private static BodyStudioPresetData NormalizeLoadedEntry(BodyStudioPresetData item, string filePath, HashSet<string> usedIds)
        {
            if (item == null) return null;
            item.main.Clamp();
            item.fine.Clamp();
            item.category = BodyStudioPresetCategory.User;
            if (string.IsNullOrWhiteSpace(item.name))
                item.name = Path.GetFileNameWithoutExtension(filePath);
            if (string.IsNullOrWhiteSpace(item.id) || !usedIds.Add(item.id))
            {
                string baseId = string.IsNullOrWhiteSpace(item.id)
                    ? Path.GetFileNameWithoutExtension(filePath)
                    : item.id;
                string candidate = baseId;
                int n = 2;
                while (!usedIds.Add(candidate))
                {
                    candidate = baseId + "_" + n;
                    n++;
                }
                item.id = candidate;
            }
            return item;
        }

        private static string ComputeDirectoryFingerprint(string[] files)
        {
            var sb = new StringBuilder(files.Length * 48);
            for (int i = 0; i < files.Length; i++)
            {
                var info = new FileInfo(files[i]);
                sb.Append(info.Name).Append('|')
                  .Append(info.LastWriteTimeUtc.Ticks).Append('|')
                  .Append(info.Length).Append(';');
            }
            return sb.ToString();
        }

        private static readonly HashSet<string> WindowsReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private static string SanitizeFileName(string rawName)
        {
            string s = string.IsNullOrWhiteSpace(rawName) ? "Custom_Preset" : rawName.Trim();
            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (Array.IndexOf(invalid, ch) >= 0 || ch == '.' && i == 0)
                    sb.Append('_');
                else
                    sb.Append(ch);
            }
            string clean = sb.ToString().Trim().TrimEnd('.');
            if (string.IsNullOrWhiteSpace(clean)) return "Custom_Preset";
            int dot = clean.IndexOf('.');
            string stem = (dot >= 0 ? clean.Substring(0, dot) : clean).Trim();
            if (WindowsReservedNames.Contains(stem)) clean = "_" + clean;
            return clean;
        }

        private static string BuildUniqueFilePath(string dir, string baseName, string excludePath)
        {
            string clean = SanitizeFileName(baseName);
            string candidate = Path.Combine(dir, clean + ".json");
            if ((!File.Exists(candidate)) || (!string.IsNullOrEmpty(excludePath) && string.Equals(candidate, excludePath, StringComparison.OrdinalIgnoreCase)))
                return candidate;

            int suffix = 2;
            while (suffix < 10000)
            {
                candidate = Path.Combine(dir, clean + "_" + suffix + ".json");
                if ((!File.Exists(candidate)) || (!string.IsNullOrEmpty(excludePath) && string.Equals(candidate, excludePath, StringComparison.OrdinalIgnoreCase)))
                    return candidate;
                suffix++;
            }
            return Path.Combine(dir, clean + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json");
        }

        private static bool WriteSinglePresetFile(string filePath, BodyStudioPresetData entry)
        {
            if (!TryWriteJsonWithLf(filePath, JsonUtility.ToJson(entry, true))) return false;
            ImportAssetIfInsideProject(filePath);
            return true;
        }

        private static bool TryWriteJsonWithLf(string filePath, string json)
        {
            string normalized = (json ?? "{}").Replace("\r\n", "\n").Replace("\r", "\n");
            if (!normalized.EndsWith("\n", StringComparison.Ordinal))
                normalized += "\n";

            string tmpPath = filePath + ".tmp";
            try
            {
                File.WriteAllText(tmpPath, normalized, Utf8NoBom);
                File.Copy(tmpPath, filePath, true);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[lilMCR Body Studio] Failed to write preset file '" + filePath + "': " + e.Message);
                return false;
            }
            finally
            {
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            }
        }

        private static void ImportAssetIfInsideProject(string fullPath)
        {
            string assetPath = ToAssetPath(fullPath);
            if (!string.IsNullOrEmpty(assetPath))
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        }

        private static void DeletePresetFile(string filePath)
        {
            string assetPath = ToAssetPath(filePath);
            if (!string.IsNullOrEmpty(assetPath) && AssetDatabase.DeleteAsset(assetPath))
                return;
            if (File.Exists(filePath))
                File.Delete(filePath);
        }
    }
}
