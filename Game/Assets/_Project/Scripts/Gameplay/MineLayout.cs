using System;
using System.Collections.Generic;
using UnityEngine;

namespace Ward0.Gameplay
{
    /// <summary>Places eight rooms on a four-by-three grid with a gas swap and a safe cave-in.</summary>
    internal sealed class MineLayout
    {
        internal const int AuthoredRoomCount = 6;
        internal const int RoomCount = 8;
        private const int ConnectionCount = RoomCount + 1;
        private const int Columns = 4;
        private const int Rows = 3;

        [Flags]
        internal enum Mouth { North = 1, East = 2, South = 4, West = 8 }

        // The authored scenes have these tunnel mouths. The elevator doorway and battery spurs
        // are separate from this mask and always stay attached to their rooms.
        internal static readonly (int A, int B)[] AuthoredConnections =
        {
            (1, 0), (0, 4), (0, 3), (1, 2), (4, 5), (2, 3), (3, 5)
        };

        private static readonly Mouth[] AuthoredMouths =
        {
            Mouth.East | Mouth.South | Mouth.West, Mouth.East | Mouth.South, Mouth.North | Mouth.East,
            Mouth.North | Mouth.East | Mouth.West, Mouth.South | Mouth.West, Mouth.North | Mouth.West,
            Mouth.North | Mouth.East | Mouth.West, Mouth.South | Mouth.West
        };

        private sealed class Blueprint
        {
            internal int[] Cells;
            internal (int A, int B)[] Connections;
            internal Mouth[] Mouths;
            internal int Landing;
            internal int Hub;
            internal int ServiceJunction;
            internal int Gas;
            internal int Breaker;
            internal int CaveIn;
            internal int[] GasExits;
        }

        private static readonly Blueprint[] Blueprints = BuildBlueprints();

        internal int[] RoomAt { get; } = new int[RoomCount];
        internal Vector3[] Positions { get; } = new Vector3[RoomCount];
        internal Quaternion[] Rotations { get; } = new Quaternion[RoomCount];
        internal Mouth[] UnusedMouths { get; } = new Mouth[RoomCount];
        internal (int A, int B)[] Connections { get; }
        internal int ReservedConnection { get; }
        internal int CaveInConnection { get; }

        internal MineLayout(int seed)
        {
            var random = new System.Random(seed);
            var plan = Blueprints[random.Next(Blueprints.Length)];
            Connections = plan.Connections;
            ReservedConnection = plan.GasExits[random.Next(plan.GasExits.Length)];
            CaveInConnection = plan.CaveIn;
            RoomAt[plan.Landing] = 0;
            RoomAt[plan.Breaker] = 1;
            RoomAt[plan.Hub] = 3;
            RoomAt[plan.Gas] = 5;
            RoomAt[plan.ServiceJunction] = 6;

            int[] remaining = { 2, 4, 7 };
            for (int i = remaining.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (remaining[i], remaining[j]) = (remaining[j], remaining[i]);
            }

            // Use whole 6 m tunnel sections between the 8 m chamber mouths. A minimum
            // pitch of 26 m also leaves room for spurs pointing towards one another.
            float width = 8f + 6f * random.Next(3, 5);
            float depth = 8f + 6f * random.Next(3, 5);
            int next = 0;
            for (int slot = 0; slot < RoomCount; slot++)
            {
                int cell = plan.Cells[slot];
                Positions[slot] = new Vector3((cell % Columns - plan.Cells[plan.Landing]) * width, 0, -(cell / Columns) * depth);
                if (slot != plan.Landing && RoomAt[slot] == 0)
                    RoomAt[slot] = remaining[next++];

                var available = AuthoredMouths[RoomAt[slot]];
                int turns = slot == plan.Landing ? 0 : FindRotation(available, plan.Mouths[slot]);
                Rotations[slot] = Quaternion.Euler(0, turns * 90f, 0);
                UnusedMouths[slot] = Rotate(available, turns) & ~plan.Mouths[slot];
            }
        }

        private static Blueprint[] BuildBlueprints()
        {
            var results = new List<Blueprint>();
            for (int occupied = 0; occupied < (1 << (Columns * Rows)); occupied++)
            {
                if ((occupied & ((1 << 1) | (1 << 2))) == 0) continue;
                var cells = new List<int>(RoomCount);
                for (int cell = 0; cell < Columns * Rows; cell++)
                    if ((occupied & (1 << cell)) != 0) cells.Add(cell);
                if (cells.Count != RoomCount) continue;

                var links = new List<(int A, int B)>();
                for (int a = 0; a < RoomCount; a++)
                {
                    int cell = cells[a];
                    for (int b = a + 1; b < RoomCount; b++)
                        if (cells[b] == cell + Columns || (cell % Columns < Columns - 1 && cells[b] == cell + 1))
                            links.Add((a, b));
                }

                if (links.Count < ConnectionCount) continue;
                var positions = cells.ToArray();
                var connections = links.ToArray();
                if (links.Count == ConnectionCount)
                {
                    AddBlueprints(positions, connections, results);
                    continue;
                }
                for (int omit = 0; omit < connections.Length; omit++)
                {
                    var variant = new (int A, int B)[connections.Length - 1];
                    Array.Copy(connections, 0, variant, 0, omit);
                    Array.Copy(connections, omit + 1, variant, omit, connections.Length - omit - 1);
                    AddBlueprints(positions, variant, results);
                }
            }
            return results.ToArray();
        }

        private static void AddBlueprints(int[] cells, (int A, int B)[] connections, List<Blueprint> results)
        {
            var mouths = new Mouth[RoomCount];
            foreach (var (a, b) in connections)
            {
                bool horizontal = cells[b] - cells[a] == 1;
                mouths[a] |= horizontal ? Mouth.East : Mouth.South;
                mouths[b] |= horizontal ? Mouth.West : Mouth.North;
            }
            if (!Connected(connections)) return;

            for (int landing = 0; landing < RoomCount && cells[landing] < Columns; landing++)
            {
                if (cells[landing] == 0 || cells[landing] == Columns - 1 ||
                    (mouths[landing] & ~AuthoredMouths[0]) != 0) continue;

                for (int hub = 0; hub < RoomCount; hub++)
                {
                    if (hub == landing || FindRotation(AuthoredMouths[3], mouths[hub]) < 0) continue;
                    for (int junction = hub + 1; junction < RoomCount; junction++)
                    {
                        if (junction == landing || FindRotation(AuthoredMouths[6], mouths[junction]) < 0) continue;
                        bool fits = true;
                        for (int slot = 0; slot < RoomCount; slot++)
                            if (slot != landing && slot != hub && slot != junction &&
                                FindRotation(AuthoredMouths[1], mouths[slot]) < 0) fits = false;
                        if (fits) AddRepairs(cells, connections, mouths, landing, hub, junction, results);
                    }
                }
            }
        }

        private static void AddRepairs(int[] cells, (int A, int B)[] connections, Mouth[] mouths,
            int landing, int hub, int junction, List<Blueprint> results)
        {
            bool HasEquipmentSlot(int slot) => slot != landing && slot != hub && slot != junction;

            for (int gas = 0; gas < RoomCount; gas++)
            {
                if (!HasEquipmentSlot(gas)) continue;
                var exits = new List<int>(2);
                for (int i = 0; i < connections.Length; i++)
                    if (connections[i].A == gas || connections[i].B == gas) exits.Add(i);
                if (exits.Count != 2) continue;

                for (int i = 0; i < connections.Length; i++)
                {
                    if (exits.Contains(i) || !Connected(connections, exits[0], i) ||
                        !Connected(connections, exits[1], i)) continue;
                    var (a, b) = connections[i];
                    int breaker = HasEquipmentSlot(a) && a != gas ? a : b;
                    if (!HasEquipmentSlot(breaker) || breaker == gas) continue;

                    // The breaker can collapse this tunnel before or after either gas exit is sealed.
                    results.Add(new Blueprint
                    {
                        Cells = cells, Connections = connections, Mouths = mouths, Landing = landing,
                        Hub = hub, ServiceJunction = junction, Gas = gas, GasExits = exits.ToArray(),
                        Breaker = breaker, CaveIn = i
                    });
                }
            }
        }

        private static bool Connected((int A, int B)[] connections, int omitted = -1, int alsoOmitted = -1)
        {
            int reached = 1;
            int previous;
            do
            {
                previous = reached;
                for (int i = 0; i < connections.Length; i++)
                {
                    if (i == omitted || i == alsoOmitted) continue;
                    var (a, b) = connections[i];
                    int pair = (1 << a) | (1 << b);
                    if ((reached & pair) != 0) reached |= pair;
                }
            } while (reached != previous);
            return reached == (1 << RoomCount) - 1;
        }

        private static int FindRotation(Mouth available, Mouth required)
        {
            for (int i = 0; i < 4; i++)
                if ((Rotate(available, i) & required) == required) return i;
            return -1;
        }

        private static Mouth Rotate(Mouth mouths, int turns)
        {
            int bits = (int)mouths;
            return (Mouth)(((bits << turns) | (bits >> (4 - turns))) & 15);
        }
    }
}
