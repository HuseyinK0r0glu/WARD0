using System;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>One imported miner in the triage roster. Empty prefab slots are skipped at spawn.</summary>
    [Serializable]
    public class MinerRosterEntry
    {
        [SerializeField] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private string role;
        [SerializeField] private MinerSubject prefab;

        public string Id => id;
        public string DisplayName => displayName;
        public string Role => role;
        public MinerSubject Prefab => prefab;
    }
}
