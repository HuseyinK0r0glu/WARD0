using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>A tunnel between two chambers, with a cave-in gate or a solid wall where a passage shifts.</summary>
    public class MineCorridor : MonoBehaviour
    {
        internal const float MouthOffset = 4f;
        internal const float PassageWallDepth = 0.85f;
        private const float FloorHalfWidth = 2.3f;

        public MineNode a, b;
        public GameObject gate;
        public bool Blocked { get; private set; }
        public bool OpensOnRepair { get; private set; }
        public bool ShiftsOnRepair { get; private set; }
        public bool Hidden { get; private set; }

        private readonly Dictionary<MineNode, (GameObject Tunnel, GameObject Wall)> _ends = new();

        public MineNode Other(MineNode n) => n == a ? b : a;
        public Vector3 Midpoint => (a.FloorPoint + b.FloorPoint) * 0.5f;

        internal bool ContainsPassagePosition(Vector3 position)
        {
            Vector3 span = b.FloorPoint - a.FloorPoint;
            Vector3 offset = position - a.FloorPoint;
            span.y = 0f;
            offset.y = 0f;
            Vector3 direction = span.normalized;
            float along = Vector3.Dot(offset, direction);
            float mouth = MouthOffset - PassageWallDepth * 0.5f; // Include the space filled by the new wall.
            Vector3 across = offset - direction * along;
            return along >= mouth && along <= span.magnitude - mouth &&
                across.sqrMagnitude <= FloorHalfWidth * FloorHalfWidth;
        }

        public void Block()
        {
            if (Blocked) return;
            Blocked = true;
            if (gate != null) gate.SetActive(true);
        }

        internal void Reserve()
        {
            OpensOnRepair = true;
            Hide();
        }

        internal void MarkShiftable() => ShiftsOnRepair = true;

        internal void Hide()
        {
            ShiftsOnRepair = true;
            Hidden = true;
            Blocked = true;
            RefreshEnds();
        }

        internal void Open()
        {
            OpensOnRepair = false;
            Hidden = false;
            Blocked = false;
            if (gate != null) gate.SetActive(false);
            RefreshEnds();
        }

        /// <summary>Resets runtime block/shift flags and cached room ends before regenerating a new shift layout.</summary>
        internal void ResetForNewLayout()
        {
            Blocked = false;
            OpensOnRepair = false;
            ShiftsOnRepair = false;
            Hidden = false;
            _ends.Clear();
            if (gate != null) gate.SetActive(false);
        }

        internal void RegisterEnd(MineNode room, GameObject tunnel, GameObject wall)
        {
            _ends[room] = (tunnel, wall);
            tunnel.SetActive(!Hidden);
            wall.SetActive(Hidden);
        }

        internal void UnregisterEnd(MineNode room) => _ends.Remove(room);

        private void RefreshEnds()
        {
            foreach (var (tunnel, wall) in _ends.Values)
            {
                if (tunnel != null) tunnel.SetActive(!Hidden);
                if (wall != null) wall.SetActive(Hidden);
            }
        }
    }
}
