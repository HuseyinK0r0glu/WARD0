using System;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>A seeded arrangement of the six authored mine chambers and their matching tunnel mouths.</summary>
    internal sealed class MineLayout
    {
        // Landing and hub have three tunnel mouths. Corner rooms have two perpendicular mouths
        // and a dead-end spur, so any corner room fits any corner after a quarter-turn rotation.
        internal static readonly (int A, int B)[] Connections =
        {
            (1, 0), (0, 4), (0, 3), (1, 2), (4, 5), (2, 3), (3, 5)
        };

        private static readonly int[] Corners = { 1, 2, 4, 5 };
        private static readonly Vector2Int[] Slots =
        {
            new Vector2Int(0, 0), new Vector2Int(-1, 0), new Vector2Int(-1, -1),
            new Vector2Int(0, -1), new Vector2Int(1, 0), new Vector2Int(1, -1)
        };

        internal int Seed { get; }
        internal int[] RoomAt { get; } = new[] { 0, 1, 2, 3, 4, 5 };
        internal Vector3[] Positions { get; } = new Vector3[Slots.Length];
        internal Quaternion[] Rotations { get; } = new Quaternion[Slots.Length];
        internal int ReservedConnection { get; }

        internal MineLayout(int seed)
        {
            Seed = seed;
            var random = new System.Random(seed);
            for (int i = Corners.Length - 1; i > 0; i--)
            {
                int a = Corners[i], b = Corners[random.Next(i + 1)];
                (RoomAt[a], RoomAt[b]) = (RoomAt[b], RoomAt[a]);
            }

            // Leave eight metres for the chambers and join their mouths with whole 6 m tunnel modules.
            float left = 8f + 6f * random.Next(3, 5);
            float right = 8f + 6f * random.Next(3, 5);
            float depth = 8f + 6f * random.Next(2, 4);
            int gasSlot = Array.IndexOf(RoomAt, 5);
            for (int slot = 0; slot < Slots.Length; slot++)
            {
                var cell = Slots[slot];
                Positions[slot] = new Vector3(cell.x * (cell.x < 0 ? left : right), 0, cell.y * depth);
                Rotations[slot] = Quaternion.Euler(0, Vector3.SignedAngle(Mouths(RoomAt[slot]), Mouths(slot), Vector3.up), 0);
            }

            int[] gasExits = new int[2];
            int count = 0;
            for (int i = 0; i < Connections.Length; i++)
                if (Connections[i].A == gasSlot || Connections[i].B == gasSlot) gasExits[count++] = i;
            ReservedConnection = gasExits[random.Next(count)];
        }

        private static Vector3 Mouths(int slot)
        {
            var facing = Vector2Int.zero;
            foreach (var (a, b) in Connections)
            {
                if (a == slot) facing += Slots[b] - Slots[a];
                else if (b == slot) facing += Slots[a] - Slots[b];
            }
            return new Vector3(facing.x, 0, facing.y);
        }
    }
}
