using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>
    /// Optional imported character overrides. Empty slots keep the procedural prefabs
    /// (<c>MinerFigure</c>, <c>InfectedPatrol</c>, <c>TechnicianFigure</c>). Lives in Resources so
    /// play mode and <c>Build Game Map</c> see the same asset. <c>Build Characters</c> does not write this file.
    /// </summary>
    [CreateAssetMenu(fileName = "CharacterCatalog", menuName = "Ward0/Character Catalog")]
    public class CharacterCatalog : ScriptableObject
    {
        public const string ResourceName = "CharacterCatalog";
        public const string AssetPath = "Assets/_Project/Resources/CharacterCatalog.asset";

        [SerializeField] private MinerSubject cellMinerPrefab;
        [SerializeField] private PatrolEnemy patrolPrefab;
        [SerializeField] private PatrolEnemy[] patrolPool;
        [SerializeField] private GameObject technicianPrefab;
        [SerializeField] private MinerRosterEntry[] roster;

        public MinerSubject CellMiner => cellMinerPrefab;
        public PatrolEnemy Patrol => patrolPrefab;
        public PatrolEnemy[] PatrolPool => patrolPool;
        public GameObject Technician => technicianPrefab;
        public MinerRosterEntry[] Roster => roster;
    }
}
