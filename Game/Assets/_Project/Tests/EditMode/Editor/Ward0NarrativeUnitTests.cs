using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Ward0.Gameplay;

namespace Ward0.Tests.EditMode
{
    /// <summary>
    /// Comprehensive EditMode NUnit test suite validating WARD 0's narrative database, MasterSeed derivation,
    /// 3-3-4 pair-splitting roster integrity, zero healthy false-positive collisions, infected syndrome
    /// coverage, asymmetric dialogue selector bounds/history, and 3-3-2 test quota rules across 500 seeds.
    /// </summary>
    [TestFixture]
    public sealed class Ward0NarrativeUnitTests
    {
        private const int SeedCount = 500;
        private NarrativeDatabase _db;

        [OneTimeSetUp]
        public void SetUpOnce()
        {
            _db = NarrativeDatabase.Reload();
            Assert.IsNotNull(_db, "NarrativeDatabase failed to initialize.");
            Assert.AreEqual(10, _db.Characters.Count, "Expected 10 mirrored character JSON profiles in Resources/Narrative/Characters.");
            Assert.IsNotNull(_db.SymptomMatrix, "Expected 02_Symptom_Matrix.json to load.");
            Assert.IsNotNull(_db.DialogueRules, "Expected 03_Dialogue_Probability_Rules.json to load.");
        }

        [Test]
        public void NarrativeDatabase_All10CharactersHave9SlotsIncludingBurnProtestAndScream()
        {
            string[] expectedSlots =
            {
                "Intro_Healthy", "Intro_Infected",
                "Forward_Defend", "Forward_Warn",
                "Backward_PartnerCleared", "Backward_PartnerIncinerated",
                "Test_Reaction", "Burn_Protest", "Burn_Scream"
            };

            Assert.AreEqual(10, _db.Characters.Count);
            Assert.AreEqual(3, _db.SymptomMatrix.syndromes.Length);
            Assert.AreEqual(10, _db.RadioBroadcasts.broadcasts.Length);
            Assert.AreEqual(10, _db.MineNotes.notes.Length);

            for (int i = 0; i < _db.Characters.Count; i++)
            {
                var c = _db.Characters[i];
                Assert.IsNotNull(c.dossier, "Missing dossier on " + c.id);
                Assert.IsNotEmpty(c.dossier.id, "Empty dossier.id on " + c.id);
                Assert.IsNotEmpty(c.voiceDirection, "Empty voiceDirection on " + c.id);
                Assert.AreEqual(9, c.dialogueSlots.Length, "Expected 9 dialogue slots on " + c.id);

                for (int s = 0; s < expectedSlots.Length; s++)
                {
                    var slot = c.GetSlot(expectedSlots[s]);
                    Assert.IsNotNull(slot, "Missing slot " + expectedSlots[s] + " on " + c.id);
                    Assert.IsNotEmpty(slot.text, "Empty text for " + c.id + "/" + expectedSlots[s]);
                    Assert.AreEqual("Resources/NarrativeAudio/Dialogue/" + c.id + "/" + expectedSlots[s] + ".wav", slot.audioPath);
                }
            }
        }

        [Test]
        public void MasterSeed_Determinism_Across500Seeds()
        {
            for (int i = 0; i < SeedCount; i++)
            {
                int masterSeed = 100001 + i * 7919;

                int c1 = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltCorridor);
                int c2 = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltCorridor);
                int r1 = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltRoster);
                int r2 = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltRoster);
                int s1 = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltSymptom);
                int s2 = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltSymptom);
                int d1 = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltDialogue);
                int d2 = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltDialogue);

                Assert.AreEqual(c1, c2);
                Assert.AreEqual(r1, r2);
                Assert.AreEqual(s1, s2);
                Assert.AreEqual(d1, d2);
                Assert.Greater(c1, 0);
                Assert.Greater(r1, 0);
                Assert.Greater(s1, 0);
                Assert.Greater(d1, 0);

                // Isolated domain sub-seeds must not collide with each other.
                var domainSet = new HashSet<int> { c1, r1, s1, d1 };
                Assert.AreEqual(4, domainSet.Count, "Sub-seed domain collision at MasterSeed " + masterSeed);

                var planA = NarrativeRunDirector.BuildRunSchedule(_db.Characters, r1, s1);
                var planB = NarrativeRunDirector.BuildRunSchedule(_db.Characters, r2, s2);
                var symA = SymptomMatrixEngine.BuildRunAssignments(_db.Characters, _db.SymptomMatrix, planA.InfectionMap, s1);
                var symB = SymptomMatrixEngine.BuildRunAssignments(_db.Characters, _db.SymptomMatrix, planB.InfectionMap, s2);

                for (int sh = 0; sh < 3; sh++)
                {
                    Assert.AreEqual(planA.Shifts[sh].Count, planB.Shifts[sh].Count);
                    for (int k = 0; k < planA.Shifts[sh].Count; k++)
                    {
                        var a = planA.Shifts[sh][k];
                        var b = planB.Shifts[sh][k];
                        Assert.AreEqual(a.Profile.id, b.Profile.id, "Roster order diverged for MasterSeed " + masterSeed);
                        Assert.AreEqual(a.IsInfected, b.IsInfected, "Infection flag diverged for MasterSeed " + masterSeed);

                        var sa = symA[a.Profile.id];
                        var sb = symB[b.Profile.id];
                        Assert.AreEqual(sa.Syndrome, sb.Syndrome);
                        Assert.AreEqual(sa.XRayPositive, sb.XRayPositive);
                        Assert.AreEqual(sa.EcgPositive, sb.EcgPositive);
                        Assert.AreEqual(sa.ThermalState, sb.ThermalState);
                        Assert.AreEqual(sa.BodyTemperatureCelsius, sb.BodyTemperatureCelsius, 0.0001f);
                        Assert.AreEqual(sa.UVAnomalyType, sb.UVAnomalyType);
                        Assert.AreEqual(sa.BloodState, sb.BloodState);
                    }
                }
            }
        }

        [Test]
        public void Roster_3_3_4_Integrity_PairSplitting_AndBalancedInfections_Across500Seeds()
        {
            for (int i = 0; i < SeedCount; i++)
            {
                int masterSeed = 200003 + i * 6151;
                int rosterSeed = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltRoster);
                int symptomSeed = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltSymptom);

                var plan = NarrativeRunDirector.BuildRunSchedule(_db.Characters, rosterSeed, symptomSeed);

                Assert.AreEqual(3, plan.Shifts[0].Count, "Shift 1 must have 3 miners (seed " + masterSeed + ")");
                Assert.AreEqual(3, plan.Shifts[1].Count, "Shift 2 must have 3 miners (seed " + masterSeed + ")");
                Assert.AreEqual(4, plan.Shifts[2].Count, "Shift 3 must have 4 miners (seed " + masterSeed + ")");

                var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int s = 0; s < 3; s++)
                {
                    int infectedInShift = 0;
                    for (int k = 0; k < plan.Shifts[s].Count; k++)
                    {
                        var entry = plan.Shifts[s][k];
                        Assert.IsTrue(seenIds.Add(entry.Profile.id), "Duplicate miner " + entry.Profile.id + " at seed " + masterSeed);
                        if (entry.IsInfected) infectedInShift++;
                    }
                    Assert.GreaterOrEqual(infectedInShift, 1, "Shift " + (s + 1) + " had 0 infected at seed " + masterSeed);
                    Assert.LessOrEqual(infectedInShift, 2, "Shift " + (s + 1) + " had >2 infected at seed " + masterSeed);
                    Assert.Less(infectedInShift, plan.Shifts[s].Count, "Shift " + (s + 1) + " had all infected at seed " + masterSeed);
                }

                Assert.AreEqual(10, seenIds.Count, "Expected exactly 10 unique miners (seed " + masterSeed + ")");
                Assert.GreaterOrEqual(plan.SplitPairCount, 4, "Expected at least 4/5 pairs split across shifts (seed " + masterSeed + ")");
            }
        }

        [Test]
        public void SymptomMatrix_ZeroHealthyFalsePositiveCollisions_Across500Seeds()
        {
            for (int i = 0; i < SeedCount; i++)
            {
                int masterSeed = 300007 + i * 4093;
                int rosterSeed = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltRoster);
                int symptomSeed = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltSymptom);

                var plan = NarrativeRunDirector.BuildRunSchedule(_db.Characters, rosterSeed, symptomSeed);
                var assignments = SymptomMatrixEngine.BuildRunAssignments(_db.Characters, _db.SymptomMatrix, plan.InfectionMap, symptomSeed);

                for (int c = 0; c < _db.Characters.Count; c++)
                {
                    var profile = _db.Characters[c];
                    var a = assignments[profile.id];
                    if (a.IsInfected) continue;

                    Assert.AreEqual(InfectionSyndrome.None, a.Syndrome, "Healthy miner received syndrome: " + profile.id);
                    Assert.IsFalse(SymptomMatrixEngine.MatchesConfirmedInfectionRule(a),
                        "CRITICAL: Healthy miner " + profile.id + " triggered confirmed-infected rule at seed " + masterSeed);
                    Assert.IsFalse(a.ThermalPositive && a.UVPositive, "Healthy Thermal+UV collision on " + profile.id);
                    Assert.IsFalse(a.XRayPositive && a.UVPositive, "Healthy XRay+UV collision on " + profile.id);
                    Assert.IsFalse(a.XRayPositive && a.BloodPositive && a.ThermalPositive, "Healthy XRay+Blood+Thermal collision on " + profile.id);

                    // Verify healthy miner never exhibits infection-only channel states.
                    Assert.AreNotEqual(ThermalState.ZeroCore, a.ThermalState, "Healthy miner had ZeroCore: " + profile.id);
                    Assert.AreNotEqual(UVAnomalyType.NeurotoxicVeins, a.UVAnomalyType, "Healthy miner had NeurotoxicVeins: " + profile.id);
                    Assert.AreNotEqual(UVAnomalyType.SelfScratchMarks, a.UVAnomalyType, "Healthy miner had SelfScratchMarks: " + profile.id);
                    Assert.AreNotEqual(BloodState.NeurotoxinPositive, a.BloodState, "Healthy miner had NeurotoxinPositive: " + profile.id);

                    // Verify active devices match ONLY fixedFalsePositives.
                    var expected = new HashSet<string>(profile.fixedFalsePositives ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
                    Assert.AreEqual(expected.Contains("XRay"), a.XRayPositive, "Unexpected XRay on healthy " + profile.id);
                    Assert.AreEqual(expected.Contains("ECG"), a.EcgPositive, "Unexpected ECG on healthy " + profile.id);
                    Assert.AreEqual(expected.Contains("Thermal"), a.ThermalPositive, "Unexpected Thermal on healthy " + profile.id);
                    Assert.AreEqual(expected.Contains("UV"), a.UVPositive, "Unexpected UV on healthy " + profile.id);
                    Assert.AreEqual(expected.Contains("Blood"), a.BloodPositive, "Unexpected Blood on healthy " + profile.id);
                }
            }
        }

        [Test]
        public void SymptomMatrix_InfectedSyndromeCoverageAndBaselinePreservation_Across500Seeds()
        {
            var syndromeCounts = new Dictionary<InfectionSyndrome, int>
            {
                { InfectionSyndrome.Syndrome_ThermalCollapse, 0 },
                { InfectionSyndrome.Syndrome_RespNeuro, 0 },
                { InfectionSyndrome.Syndrome_Hematologic, 0 }
            };

            for (int i = 0; i < SeedCount; i++)
            {
                int masterSeed = 400009 + i * 3571;
                int rosterSeed = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltRoster);
                int symptomSeed = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltSymptom);

                var plan = NarrativeRunDirector.BuildRunSchedule(_db.Characters, rosterSeed, symptomSeed);
                var assignments = SymptomMatrixEngine.BuildRunAssignments(_db.Characters, _db.SymptomMatrix, plan.InfectionMap, symptomSeed);

                for (int c = 0; c < _db.Characters.Count; c++)
                {
                    var profile = _db.Characters[c];
                    var a = assignments[profile.id];
                    if (!a.IsInfected) continue;

                    Assert.AreNotEqual(InfectionSyndrome.None, a.Syndrome, "Infected miner lacked syndrome: " + profile.id);
                    Assert.IsTrue(SymptomMatrixEngine.MatchesConfirmedInfectionRule(a),
                        "Infected miner " + profile.id + " failed to satisfy any confirmed rule at seed " + masterSeed);

                    syndromeCounts[a.Syndrome]++;

                    // Character baseline false positives must be preserved (union with syndrome).
                    if (profile.fixedFalsePositives != null)
                    {
                        for (int k = 0; k < profile.fixedFalsePositives.Length; k++)
                        {
                            string dev = profile.fixedFalsePositives[k];
                            if (string.Equals(dev, "XRay", StringComparison.OrdinalIgnoreCase)) Assert.IsTrue(a.XRayPositive);
                            else if (string.Equals(dev, "ECG", StringComparison.OrdinalIgnoreCase)) Assert.IsTrue(a.EcgPositive);
                            else if (string.Equals(dev, "Thermal", StringComparison.OrdinalIgnoreCase)) Assert.IsTrue(a.ThermalPositive);
                            else if (string.Equals(dev, "UV", StringComparison.OrdinalIgnoreCase)) Assert.IsTrue(a.UVPositive);
                            else if (string.Equals(dev, "Blood", StringComparison.OrdinalIgnoreCase)) Assert.IsTrue(a.BloodPositive);
                        }
                    }
                }
            }

            Assert.Greater(syndromeCounts[InfectionSyndrome.Syndrome_ThermalCollapse], 100, "Syndrome_ThermalCollapse underrepresented.");
            Assert.Greater(syndromeCounts[InfectionSyndrome.Syndrome_RespNeuro], 100, "Syndrome_RespNeuro underrepresented.");
            Assert.Greater(syndromeCounts[InfectionSyndrome.Syndrome_Hematologic], 100, "Syndrome_Hematologic underrepresented.");
        }

        [Test]
        public void DialogueSelectionEngine_BoundsAndVerdictHistory_Across500Seeds()
        {
            // 1. Verify strict [0.05, 0.95] clamping even under extreme synthetic biases.
            var clampEngine = new DialogueSelectionEngine(777, _db.DialogueRules);
            var extremeWarn = new CharacterProfileDto { relationshipBias = new RelationshipBiasDto { warnBias = 5.0f, defendBias = 0f } };
            var extremeDefend = new CharacterProfileDto { relationshipBias = new RelationshipBiasDto { warnBias = 0f, defendBias = 5.0f } };
            Assert.AreEqual(0.95f, clampEngine.ComputeForwardWarnChance(extremeWarn, false, true), 0.0001f);
            Assert.AreEqual(0.05f, clampEngine.ComputeForwardWarnChance(extremeDefend, false, false), 0.0001f);

            for (int c = 0; c < _db.Characters.Count; c++)
            {
                var p = _db.Characters[c];
                for (int sp = 0; sp <= 1; sp++)
                {
                    for (int pt = 0; pt <= 1; pt++)
                    {
                        float prob = clampEngine.ComputeForwardWarnChance(p, sp == 1, pt == 1);
                        Assert.GreaterOrEqual(prob, 0.05f, "Warn probability dropped below 0.05 on " + p.id);
                        Assert.LessOrEqual(prob, 0.95f, "Warn probability exceeded 0.95 on " + p.id);
                    }
                }
            }

            // 2. Simulate 500 full 10-miner runs verifying Forward vs Backward selection against RunVerdictHistory.
            for (int i = 0; i < SeedCount; i++)
            {
                int masterSeed = 500009 + i * 2971;
                int rosterSeed = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltRoster);
                int symptomSeed = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltSymptom);
                int dialogueSeed = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltDialogue);

                var plan = NarrativeRunDirector.BuildRunSchedule(_db.Characters, rosterSeed, symptomSeed);
                var engine = new DialogueSelectionEngine(dialogueSeed, _db.DialogueRules);

                for (int s = 0; s < 3; s++)
                {
                    for (int k = 0; k < plan.Shifts[s].Count; k++)
                    {
                        var entry = plan.Shifts[s][k];
                        var profile = entry.Profile;
                        bool partnerInf = !string.IsNullOrEmpty(profile.partnerId)
                            && plan.InfectionMap.TryGetValue(profile.partnerId, out bool pi) && pi;
                        MinerVerdict partnerHist = engine.GetVerdict(profile.partnerId);

                        var bundle = engine.PrepareCase(profile, entry.IsInfected, partnerInf);
                        Assert.IsNotNull(bundle);
                        Assert.IsNotNull(bundle.IntroSlot);
                        Assert.IsNotNull(bundle.PairSlot);
                        Assert.IsNotNull(bundle.TestReactionSlot);
                        Assert.IsNotNull(bundle.BurnProtestSlot);
                        Assert.IsNotNull(bundle.BurnScreamSlot);
                        Assert.IsNotNull(bundle.Dossier);

                        Assert.IsTrue(bundle.SelectedIntroSlotName == "Intro_Healthy" || bundle.SelectedIntroSlotName == "Intro_Infected");

                        if (partnerHist == MinerVerdict.None)
                        {
                            Assert.IsFalse(bundle.WasPartnerProcessed);
                            Assert.IsTrue(bundle.SelectedPairSlotName == "Forward_Defend" || bundle.SelectedPairSlotName == "Forward_Warn",
                                "Expected Forward_* before partner processed on " + profile.id);
                        }
                        else if (partnerHist == MinerVerdict.Cleared)
                        {
                            Assert.IsTrue(bundle.WasPartnerProcessed);
                            Assert.AreEqual("Backward_PartnerCleared", bundle.SelectedPairSlotName);
                        }
                        else
                        {
                            Assert.IsTrue(bundle.WasPartnerProcessed);
                            Assert.AreEqual("Backward_PartnerIncinerated", bundle.SelectedPairSlotName);
                        }

                        // Record deterministic verdict (incinerate infected, clear healthy, plus alternate wrongful burn on index 0 of odd seeds).
                        MinerVerdict verdict = (entry.IsInfected || ((i & 1) == 1 && s == 0 && k == 0))
                            ? MinerVerdict.Incinerated
                            : MinerVerdict.Cleared;
                        engine.RecordVerdict(profile.id, verdict);
                    }
                }
            }
        }

        [Test]
        public void DialogueSelectionEngine_SeededBluffProbabilities_Determinism_AndEncounterCaching_Across500Seeds()
        {
            var cfg = new DialogueBluffConfig
            {
                InfectedShowsSuspiciousIntroChance = 0.70f,
                HealthyShowsSuspiciousIntroChance = 0.25f,
                ForwardIntelAccuracyChance = 0.75f,
                ApplyRelationshipBias = false
            };

            int infectedTotal = 0, infectedSuspicious = 0;
            int healthyTotal = 0, healthySuspicious = 0;
            int forwardTotal = 0, forwardAccurate = 0;

            for (int i = 0; i < SeedCount; i++)
            {
                int masterSeed = 600011 + i * 4421;
                int dialogueSeed = RunSeedManager.DeriveSubSeed(masterSeed, RunSeedManager.SaltDialogue);
                var engineA = new DialogueSelectionEngine(dialogueSeed, _db.DialogueRules, cfg);
                var engineB = new DialogueSelectionEngine(dialogueSeed, _db.DialogueRules, cfg);

                for (int c = 0; c < _db.Characters.Count; c++)
                {
                    var profile = _db.Characters[c];
                    bool isInf = ((i + c) & 1) == 0;
                    bool partnerInf = ((i + c * 3) & 1) == 1;
                    int shiftNum = (c % 3) + 1;

                    var b1 = engineA.PrepareCase(profile, isInf, partnerInf, shiftNum);
                    var bCached = engineA.PrepareCase(profile, isInf, partnerInf, shiftNum);
                    var b2 = engineB.PrepareCase(profile, isInf, partnerInf, shiftNum);

                    // Encounter cache returns exact same bundle instance mid-inspection, and independent engine reproduces exact roll.
                    Assert.AreSame(b1, bCached, "Encounter cache failed to return identical bundle on repeated PrepareCase.");
                    Assert.AreEqual(b1.SelectedIntroSlotName, b2.SelectedIntroSlotName);
                    Assert.AreEqual(b1.SelectedPairSlotName, b2.SelectedPairSlotName);
                    Assert.AreEqual(b1.IntroRoll, b2.IntroRoll, 0.000001f);
                    Assert.AreEqual(b1.PairRoll, b2.PairRoll, 0.000001f);

                    if (isInf)
                    {
                        infectedTotal++;
                        if (b1.SelectedIntroSlotName == "Intro_Infected") infectedSuspicious++;
                    }
                    else
                    {
                        healthyTotal++;
                        if (b1.SelectedIntroSlotName == "Intro_Infected") healthySuspicious++;
                    }

                    forwardTotal++;
                    if (b1.IsForwardIntelAccurate) forwardAccurate++;
                }
            }

            float infRate = infectedSuspicious / (float)infectedTotal;
            float hlthRate = healthySuspicious / (float)healthyTotal;
            float fwdRate = forwardAccurate / (float)forwardTotal;

            Assert.AreEqual(0.70f, infRate, 0.045f, "Infected Intro_Infected rate drifted from 0.70 target.");
            Assert.AreEqual(0.25f, hlthRate, 0.045f, "Healthy false-alarm Intro_Infected rate drifted from 0.25 target.");
            Assert.AreEqual(0.75f, fwdRate, 0.045f, "Forward intel accuracy rate drifted from 0.75 target.");
        }

        [Test]
        public void TestQuotaManager_ShiftQuotas_FreeReChecks_AndBlocking()
        {
            Assert.AreEqual(3, NarrativeRunDirector.GetShiftTestQuota(1), "Shift 1 quota must be 3.");
            Assert.AreEqual(3, NarrativeRunDirector.GetShiftTestQuota(2), "Shift 2 quota must be 3.");
            Assert.AreEqual(2, NarrativeRunDirector.GetShiftTestQuota(3), "Shift 3 quota must be 2.");

            var go = new GameObject("TempQuotaTestHost");
            try
            {
                var q = go.AddComponent<TestQuotaManager>();

                // --- Shift 1 / 2 (Quota = 3)
                q.BeginMinerCase("rauf_demir", NarrativeRunDirector.GetShiftTestQuota(1));
                Assert.AreEqual(3, q.MaxQuota);
                Assert.AreEqual(3, q.RemainingQuota);

                Assert.IsTrue(q.TryUseTool(DiagnosticChannel.XRay, false));
                Assert.AreEqual(2, q.RemainingQuota);
                // Free re-check on already unlocked XRay
                Assert.IsTrue(q.TryUseTool(DiagnosticChannel.XRay, false));
                Assert.AreEqual(2, q.RemainingQuota);

                Assert.IsTrue(q.TryUseTool(DiagnosticChannel.Thermal, false));
                Assert.AreEqual(1, q.RemainingQuota);
                Assert.IsTrue(q.TryUseTool(DiagnosticChannel.UV, false));
                Assert.AreEqual(0, q.RemainingQuota);
                Assert.IsTrue(q.IsQuotaDepleted);

                // Re-checking unlocked channels remains free at 0 remaining
                Assert.IsTrue(q.TryUseTool(DiagnosticChannel.Thermal, false));
                Assert.IsTrue(q.TryUseTool(DiagnosticChannel.UV, false));
                Assert.AreEqual(0, q.RemainingQuota);

                // Unused channels are blocked at 0 remaining
                Assert.IsFalse(q.TryUseTool(DiagnosticChannel.ECG, false));
                Assert.IsFalse(q.TryUseTool(DiagnosticChannel.Blood, false));

                // --- Shift 3 (Quota = 2) resets cleanly for next miner
                q.BeginMinerCase("mert_aslan", NarrativeRunDirector.GetShiftTestQuota(3));
                Assert.AreEqual(2, q.MaxQuota);
                Assert.AreEqual(2, q.RemainingQuota);
                Assert.IsFalse(q.HasUsedTool(DiagnosticChannel.XRay));

                Assert.IsTrue(q.TryUseTool(DiagnosticChannel.XRay, false));
                Assert.IsTrue(q.TryUseTool(DiagnosticChannel.Blood, false));
                Assert.AreEqual(0, q.RemainingQuota);

                // Unlocked channels stay free; 3rd unused channel is blocked
                Assert.IsTrue(q.TryUseTool(DiagnosticChannel.Blood, false));
                Assert.IsFalse(q.TryUseTool(DiagnosticChannel.Thermal, false));
                Assert.IsFalse(q.TryUseTool(DiagnosticChannel.UV, false));
                Assert.IsFalse(q.TryUseTool(DiagnosticChannel.ECG, false));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void RunSeedManager_CustomSeedParsing_PendingConsumption_AndRepeatedRunDeterminism()
        {
            RunSeedManager.ClearPendingCustomSeed();
            Assert.IsFalse(RunSeedManager.HasPendingCustomSeed);

            // 1. Numeric seed strings resolve directly to their normalized positive integer value.
            Assert.IsTrue(RunSeedManager.TryParseSeedInput("42074", out int numSeed));
            Assert.AreEqual(42074, numSeed);
            Assert.IsTrue(RunSeedManager.TryParseSeedInput("  740001  ", out int paddedSeed));
            Assert.AreEqual(740001, paddedSeed);
            Assert.IsTrue(RunSeedManager.TryParseSeedInput("0", out int zeroSeed));
            Assert.AreEqual(1, zeroSeed, "Zero seed must normalize to non-zero positive 1.");

            // 2. Arbitrary alphanumeric string seeds hash deterministically via 32-bit FNV-1a.
            Assert.IsTrue(RunSeedManager.TryParseSeedInput("WARD-074-TRIAL", out int strSeedA));
            Assert.IsTrue(RunSeedManager.TryParseSeedInput("WARD-074-TRIAL", out int strSeedB));
            Assert.IsTrue(RunSeedManager.TryParseSeedInput("WARD-075-TRIAL", out int strSeedDifferent));
            Assert.Greater(strSeedA, 0);
            Assert.AreEqual(strSeedA, strSeedB, "String seed FNV-1a hash must be deterministic.");
            Assert.AreNotEqual(strSeedA, strSeedDifferent, "Distinct string seeds must not trivially collide.");

            // Blank input returns false on TryParseSeedInput, while ParseSeedInput falls back to a valid random seed > 0.
            Assert.IsFalse(RunSeedManager.TryParseSeedInput("   ", out _));
            Assert.Greater(RunSeedManager.ParseSeedInput(""), 0);

            // 3. Pending custom seed consumption lifecycle & repeated-run determinism across schedule, symptoms, and dialogue.
            var hostA = new GameObject("TempSeedHostA");
            var hostB = new GameObject("TempSeedHostB");
            try
            {
                RunSeedManager.SetPendingCustomSeed(strSeedA);
                Assert.IsTrue(RunSeedManager.HasPendingCustomSeed);

                var mgrA = hostA.AddComponent<RunSeedManager>();
                mgrA.PrepareFreshRunSeed();
                Assert.IsFalse(RunSeedManager.HasPendingCustomSeed, "Pending custom seed must be consumed after PrepareFreshRunSeed.");
                Assert.AreEqual(strSeedA, mgrA.MasterSeed);

                // Second run restarted with the exact same custom seed string must reproduce 100% identical state.
                int parsedAgain = RunSeedManager.ParseSeedInput("WARD-074-TRIAL");
                RunSeedManager.SetPendingCustomSeed(parsedAgain);
                var mgrB = hostB.AddComponent<RunSeedManager>();
                mgrB.PrepareFreshRunSeed();
                Assert.IsFalse(RunSeedManager.HasPendingCustomSeed);

                Assert.AreEqual(mgrA.MasterSeed, mgrB.MasterSeed);
                Assert.AreEqual(mgrA.CorridorSeed, mgrB.CorridorSeed);
                Assert.AreEqual(mgrA.RosterSeed, mgrB.RosterSeed);
                Assert.AreEqual(mgrA.SymptomSeed, mgrB.SymptomSeed);
                Assert.AreEqual(mgrA.DialogueSeed, mgrB.DialogueSeed);

                var planA = NarrativeRunDirector.BuildRunSchedule(_db.Characters, mgrA.RosterSeed, mgrA.SymptomSeed);
                var planB = NarrativeRunDirector.BuildRunSchedule(_db.Characters, mgrB.RosterSeed, mgrB.SymptomSeed);
                var symA = SymptomMatrixEngine.BuildRunAssignments(_db.Characters, _db.SymptomMatrix, planA.InfectionMap, mgrA.SymptomSeed);
                var symB = SymptomMatrixEngine.BuildRunAssignments(_db.Characters, _db.SymptomMatrix, planB.InfectionMap, mgrB.SymptomSeed);
                var dlgA = new DialogueSelectionEngine(mgrA.DialogueSeed, _db.DialogueRules, DialogueBluffConfig.Default);
                var dlgB = new DialogueSelectionEngine(mgrB.DialogueSeed, _db.DialogueRules, DialogueBluffConfig.Default);

                for (int s = 0; s < 3; s++)
                {
                    Assert.AreEqual(planA.Shifts[s].Count, planB.Shifts[s].Count);
                    for (int k = 0; k < planA.Shifts[s].Count; k++)
                    {
                        var ea = planA.Shifts[s][k];
                        var eb = planB.Shifts[s][k];
                        Assert.AreEqual(ea.Profile.id, eb.Profile.id);
                        Assert.AreEqual(ea.IsInfected, eb.IsInfected);
                        Assert.AreEqual(symA[ea.Profile.id].Syndrome, symB[eb.Profile.id].Syndrome);

                        bool pInfA = !string.IsNullOrEmpty(ea.Profile.partnerId) && planA.InfectionMap[ea.Profile.partnerId];
                        bool pInfB = !string.IsNullOrEmpty(eb.Profile.partnerId) && planB.InfectionMap[eb.Profile.partnerId];
                        var ba = dlgA.PrepareCase(ea.Profile, ea.IsInfected, pInfA, s + 1);
                        var bb = dlgB.PrepareCase(eb.Profile, eb.IsInfected, pInfB, s + 1);
                        Assert.AreEqual(ba.SelectedIntroSlotName, bb.SelectedIntroSlotName);
                        Assert.AreEqual(ba.SelectedPairSlotName, bb.SelectedPairSlotName);
                    }
                }
            }
            finally
            {
                RunSeedManager.ClearPendingCustomSeed();
                UnityEngine.Object.DestroyImmediate(hostA);
                UnityEngine.Object.DestroyImmediate(hostB);
            }
        }
    }
}
