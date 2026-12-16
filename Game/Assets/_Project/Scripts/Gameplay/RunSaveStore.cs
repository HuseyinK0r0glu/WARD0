using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    public enum GameDifficulty
    {
        Standard = 0,
        Hardcore = 1
    }

    [Serializable]
    public sealed class RunSaveData
    {
        public int masterSeed;
        public int currentShiftNumber = 1;
        public int processedCountInShift;
        public bool inBreakdown;
        public float permanentSanityBaseline = 100f;
        public int difficulty;
        public int wrongfulBurnCount;
        public string[] verdictCharIds = Array.Empty<string>();
        public int[] verdictValues = Array.Empty<int>();
        public string[] unlockedProtocolIds = Array.Empty<string>();
        public string[] collectedNoteIds = Array.Empty<string>();
    }

    /// <summary>
    /// Lightweight PlayerPrefs-backed run checkpoint and global Settings helper (Graphics Quality + Difficulty).
    /// Checkpoints are automatically saved at the start of each shift and after every miner verdict, and cleared
    /// on NEW GAME, full run completion, death/failure, or RESTART SHIFT.
    /// </summary>
    public static class RunSaveStore
    {
        public const string RunCheckpointKey = "ward0_active_run_v1";
        public const string GraphicsQualityKey = "ward0_graphics_quality";
        public const string DifficultyKey = "ward0_difficulty";

        public static readonly int[] StandardQuotas = { 3, 3, 2 };
        public static readonly int[] HardcoreQuotas = { 2, 2, 1 };

        public const float StandardGasDecayPerSecond = 2.2f;
        public const float HardcoreGasDecayPerSecond = 3.0f;
        public const float StandardWrongfulBurnPenalty = 22f;
        public const float HardcoreWrongfulBurnPenalty = 28f;

        // ------------------------------------------------------------ Checkpoint Persistence

        public static bool HasSave()
        {
            if (!PlayerPrefs.HasKey(RunCheckpointKey)) return false;
            string raw = PlayerPrefs.GetString(RunCheckpointKey, "");
            if (string.IsNullOrWhiteSpace(raw)) return false;
            return TryLoad(out var data) && data != null && data.masterSeed > 0;
        }

        public static bool TryLoad(out RunSaveData data)
        {
            data = null;
            if (!PlayerPrefs.HasKey(RunCheckpointKey)) return false;
            string raw = PlayerPrefs.GetString(RunCheckpointKey, "");
            if (string.IsNullOrWhiteSpace(raw)) return false;
            try
            {
                data = JsonUtility.FromJson<RunSaveData>(raw);
                if (data == null || data.masterSeed <= 0)
                {
                    data = null;
                    return false;
                }
                data.currentShiftNumber = Mathf.Clamp(data.currentShiftNumber, 1, 3);
                data.processedCountInShift = Mathf.Max(0, data.processedCountInShift);
                data.permanentSanityBaseline = Mathf.Clamp(data.permanentSanityBaseline, 0f, 100f);
                if (data.verdictCharIds == null) data.verdictCharIds = Array.Empty<string>();
                if (data.verdictValues == null) data.verdictValues = Array.Empty<int>();
                if (data.unlockedProtocolIds == null) data.unlockedProtocolIds = Array.Empty<string>();
                if (data.collectedNoteIds == null) data.collectedNoteIds = Array.Empty<string>();
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Ward0] RunSaveStore: Failed to parse saved run checkpoint: " + ex.Message);
                data = null;
                return false;
            }
        }

        public static void SaveCurrentRun(
            int masterSeed,
            int currentShiftNumber,
            int processedCountInShift,
            bool inBreakdown,
            float permanentSanityBaseline,
            GameDifficulty difficulty,
            int wrongfulBurnCount,
            IReadOnlyDictionary<string, MinerVerdict> verdictHistory,
            NarrativeLogStore logStore)
        {
            if (masterSeed <= 0) return;

            var charIds = new List<string>(10);
            var verdicts = new List<int>(10);
            if (verdictHistory != null)
            {
                foreach (var kv in verdictHistory)
                {
                    if (string.IsNullOrEmpty(kv.Key) || kv.Value == MinerVerdict.None) continue;
                    charIds.Add(kv.Key);
                    verdicts.Add((int)kv.Value);
                }
            }

            var protocols = new List<string>(10);
            var notes = new List<string>(10);
            if (logStore != null)
            {
                var pList = logStore.UnlockedProtocols;
                for (int i = 0; i < pList.Count; i++)
                    if (pList[i] != null && !string.IsNullOrEmpty(pList[i].BroadcastId))
                        protocols.Add(pList[i].BroadcastId);

                var nList = logStore.CollectedMineNotes;
                for (int i = 0; i < nList.Count; i++)
                    if (nList[i] != null && !string.IsNullOrEmpty(nList[i].id))
                        notes.Add(nList[i].id);
            }

            var data = new RunSaveData
            {
                masterSeed = masterSeed,
                currentShiftNumber = Mathf.Clamp(currentShiftNumber, 1, 3),
                processedCountInShift = Mathf.Max(0, processedCountInShift),
                inBreakdown = inBreakdown,
                permanentSanityBaseline = Mathf.Clamp(permanentSanityBaseline, 0f, 100f),
                difficulty = (int)difficulty,
                wrongfulBurnCount = Mathf.Max(0, wrongfulBurnCount),
                verdictCharIds = charIds.ToArray(),
                verdictValues = verdicts.ToArray(),
                unlockedProtocolIds = protocols.ToArray(),
                collectedNoteIds = notes.ToArray()
            };

            string json = JsonUtility.ToJson(data);
            PlayerPrefs.SetString(RunCheckpointKey, json);
            PlayerPrefs.Save();
        }

        public static void Clear()
        {
            if (PlayerPrefs.HasKey(RunCheckpointKey))
            {
                PlayerPrefs.DeleteKey(RunCheckpointKey);
                PlayerPrefs.Save();
            }
        }

        // ------------------------------------------------------------ Difficulty

        public static GameDifficulty GetDifficulty()
        {
            int raw = PlayerPrefs.GetInt(DifficultyKey, (int)GameDifficulty.Standard);
            return raw == (int)GameDifficulty.Hardcore ? GameDifficulty.Hardcore : GameDifficulty.Standard;
        }

        public static void SetDifficulty(GameDifficulty difficulty)
        {
            PlayerPrefs.SetInt(DifficultyKey, (int)difficulty);
            PlayerPrefs.Save();
            if (SanitySystem.Instance != null) SanitySystem.Instance.ApplyDifficulty(difficulty);
        }

        public static string DifficultyLabel(GameDifficulty difficulty)
        {
            return difficulty == GameDifficulty.Hardcore ? "HARDCORE" : "STANDARD";
        }

        public static int GetQuotaForShift(int shiftNumber, GameDifficulty difficulty)
        {
            int[] table = difficulty == GameDifficulty.Hardcore ? HardcoreQuotas : StandardQuotas;
            int idx = Mathf.Clamp(shiftNumber - 1, 0, table.Length - 1);
            return table[idx];
        }

        public static float GetGasDecayPerSecond(GameDifficulty difficulty)
        {
            return difficulty == GameDifficulty.Hardcore ? HardcoreGasDecayPerSecond : StandardGasDecayPerSecond;
        }

        public static float GetWrongfulBurnPenalty(GameDifficulty difficulty)
        {
            return difficulty == GameDifficulty.Hardcore ? HardcoreWrongfulBurnPenalty : StandardWrongfulBurnPenalty;
        }

        // ------------------------------------------------------------ Graphics Quality

        /// <summary>0 = LOW, 1 = MEDIUM, 2 = HIGH.</summary>
        public static int GetGraphicsQualityIndex()
        {
            if (PlayerPrefs.HasKey(GraphicsQualityKey))
                return Mathf.Clamp(PlayerPrefs.GetInt(GraphicsQualityKey, 1), 0, 2);

            int count = QualitySettings.names != null ? QualitySettings.names.Length : 0;
            if (count <= 1) return 1;
            int cur = QualitySettings.GetQualityLevel();
            float frac = cur / (float)(count - 1);
            return frac < 0.34f ? 0 : (frac < 0.67f ? 1 : 2);
        }

        public static void SetGraphicsQualityIndex(int index)
        {
            int clamped = Mathf.Clamp(index, 0, 2);
            PlayerPrefs.SetInt(GraphicsQualityKey, clamped);
            PlayerPrefs.Save();
            ApplyGraphicsQuality(clamped);
        }

        public static void ApplyGraphicsQuality(int index)
        {
            int count = QualitySettings.names != null ? QualitySettings.names.Length : 0;
            if (count <= 0) return;
            int clamped = Mathf.Clamp(index, 0, 2);
            int targetLevel = clamped == 0 ? 0 : (clamped == 1 ? (count - 1) / 2 : count - 1);
            if (QualitySettings.GetQualityLevel() != targetLevel)
                QualitySettings.SetQualityLevel(targetLevel, true);
        }

        public static string GraphicsQualityLabel(int index)
        {
            switch (Mathf.Clamp(index, 0, 2))
            {
                case 0: return "LOW";
                case 1: return "MEDIUM";
                default: return "HIGH";
            }
        }

        /// <summary>Applies persisted Graphics Quality and Difficulty settings on startup.</summary>
        public static void ApplyStoredSettings(SanitySystem sanity = null)
        {
            if (PlayerPrefs.HasKey(GraphicsQualityKey))
                ApplyGraphicsQuality(GetGraphicsQualityIndex());

            var s = sanity != null ? sanity : SanitySystem.Instance;
            if (s != null) s.ApplyDifficulty(GetDifficulty());
        }
    }
}
