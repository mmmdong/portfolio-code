using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Nyangjari.Core;
using UnityEditor.Localization;
using UnityEngine.Localization.Tables;

namespace Nyangjari.Tests
{
    public class SolverTests
    {
        // L5 (PuzzleTests) regions, units: rows 0-4, cols 5-9, regions A..E = 10-14.
        //   r0:  0A  1A  2B  3B  4B
        //   r1:  5A  6A  7B  8B  9C
        //   r2: 10D 11A 12B 13C 14C
        //   r3: 15D 16D 17E 18E 19C
        //   r4: 20D 21E 22E 23E 24E
        static SolverState L5(int[] cats = null, int[] empties = null) => new SolverState(PuzzleTests.L5().Grid, cats, empties);

        // Unique levels found by a throwaway random search, then frozen.
        static Level Logic6() => new Level
        {
            id = "u6", size = 6, k = 1,
            regions = "AAAABB" + "AAAAAC" + "DAAACC" + "DEEECC" + "DDECCC" + "DDFCCC",
            solution = new[] { 4, 7, 17, 21, 24, 32 },
        };

        static Level Logic7() => new Level
        {
            id = "u7", size = 7, k = 1,
            regions = "AABBCCC" + "DBBCCCC" + "DDDDCCC" + "DDDEECE" + "DEEEEEE" + "EEEEEEF" + "GGGGEEF",
            solution = new[] { 0, 9, 19, 22, 32, 41, 45 },
        };

        // T1–T5 get stuck with 15 unknowns; one T6 step unlocks it.
        static Level NeedsT6() => new Level
        {
            id = "t6", size = 5, k = 1,
            regions = "ABBBB" + "AACCC" + "CCCCD" + "EDDDD" + "EEEED",
            solution = new[] { 3, 5, 12, 19, 21 },
        };

        static readonly int[] K2Solution = { 4, 6, 8, 10, 20, 22, 24, 26, 37, 39, 41, 43, 53, 55, 57, 59 };

        static Level K2Logic() => new Level
        {
            id = "k2a", size = 8, k = 2,
            regions = "AABCCCCD" + "AABBECED" + "AABEEEED" + "AABDDDDD" + "AFFFFDDD" + "FFFFFGDD" + "FHHFFGGG" + "HHHHFFGG",
            solution = K2Solution,
        };

        static Level K2NeedsT6() => new Level
        {
            id = "k2b", size = 8, k = 2,
            regions = "AAAABBCC" + "AAAABBCC" + "DAAABBCC" + "DDEEEECC" + "DDDDEEEF" + "GGGDEHFF" + "GGGHHHHF" + "GGGHHHHF",
            solution = K2Solution,
        };

        static void AssertSolvedSoundly(Level l, SolveResult r)
        {
            foreach (var st in r.Steps)
            {
                CollectionAssert.IsEmpty(st.Eliminated.Intersect(l.solution), $"T{st.Technique} eliminated a solution cell");
                CollectionAssert.IsSubsetOf(st.Placed, l.solution, $"T{st.Technique} placed a wrong cat");
            }
            Assert.IsTrue(r.Solved, r.Tech);
            Assert.AreEqual(l.solution, r.State.Cats.ToArray());
            Assert.AreEqual(Enumerable.Range(1, 6).Sum(t => r.Counts[t] * TechniqueSolver.Weights[t]), r.Score);
        }

        // ---- T1..T6 ----

        [Test]
        public void T1_Block_ClearsNeighboursAndFullUnits()
        {
            var st = TechniqueSolver.NextStep(L5(cats: new[] { 0 }), true);
            Assert.AreEqual(1, st.Technique);
            Assert.AreEqual("think_T1", st.ReasonKey);
            Assert.AreEqual(new[] { 1, 2, 3, 4, 5, 6, 10, 11, 15, 20 }, st.Eliminated, "row 0, col 0, region A + neighbours");
            Assert.IsEmpty(st.Placed);
            Assert.AreEqual(new[] { 0 }, st.Highlight);
            Assert.AreEqual(new[] { 0, 5, 10 }, st.Units);
        }

        [Test]
        public void T1_Block_K2_ClearsUnitOnlyAtTwoCats()
        {
            // L8K2 row 0 = AAABBBBC. Cats at 1 and 3: row 0 is full; col 1 and region A hold one cat each.
            var s = new SolverState(PuzzleTests.L8K2().Grid, cats: new[] { 1, 3 });
            var st = TechniqueSolver.NextStep(s, true);
            Assert.AreEqual(1, st.Technique);
            Assert.AreEqual(new[] { 0, 2, 4, 5, 6, 7, 8, 9, 10 }, st.Eliminated);
            Assert.AreEqual(new[] { 0 }, st.Units);
        }

        [Test]
        public void T2_Single_PlacesLastCandidateOfUnit()
        {
            var st = TechniqueSolver.NextStep(L5(empties: new[] { 9, 13, 19 }), true);
            Assert.AreEqual(2, st.Technique);
            Assert.AreEqual(new[] { 14 }, st.Placed);
            Assert.IsEmpty(st.Eliminated);
            Assert.AreEqual(new[] { 12 }, st.Units, "region C");
            Assert.AreEqual(new[] { 9, 13, 14, 19 }, st.Highlight);
        }

        [Test]
        public void T2_K2_TouchingForcedPair_IsContradiction()
        {
            var s = new SolverState(PuzzleTests.L8K2().Grid, empties: new[] { 2, 3, 4, 5, 6, 7 });
            Assert.IsNull(TechniqueSolver.NextStep(s, true), "row 0 needs both 0 and 1, which touch");
            Assert.IsTrue(s.Broken);
            Assert.AreEqual(0, s.BrokenUnit);
            Assert.IsEmpty(s.Cats, "nothing placed");
        }

        [Test]
        public void T3_Confinement_RegionInOneRow_ClearsRestOfRow()
        {
            // Region B's candidates are 2,3,4: its cat is in row 0, so 0 and 1 are empty.
            var st = TechniqueSolver.NextStep(L5(empties: new[] { 7, 8, 12 }), true);
            Assert.AreEqual(3, st.Technique);
            Assert.AreEqual(new[] { 0, 1 }, st.Eliminated);
            Assert.AreEqual(new[] { 11, 0 }, st.Units, "region B, then row 0");
            Assert.AreEqual(new[] { 2, 3, 4, 7, 8, 12 }, st.Highlight);
        }

        [Test]
        public void T4_Forcing_CatWouldEmptyARegion()
        {
            // Region C's candidates are 13 and 19. A cat at 17 touches 13 and fills row 3 (19): eliminate 17.
            var st = TechniqueSolver.NextStep(L5(empties: new[] { 9, 14 }), true);
            Assert.AreEqual(4, st.Technique);
            Assert.AreEqual(new[] { 17 }, st.Eliminated);
            Assert.AreEqual(new[] { 12 }, st.Units);
            Assert.AreEqual(new[] { 17, 9, 13, 14, 19 }, st.Highlight);
        }

        [Test]
        public void T5_Pigeonhole_TwoRegionsInTwoRows()
        {
            // D = {15,16,20}, E = {17,18,22}: both live in rows 3-4, so those rows' cats are D's and E's; 19 is empty.
            var s = L5(empties: new[] { 10, 21, 23, 24 });
            Assert.IsNull(TechniqueSolver.Find(s, 3), "no single-unit confinement");
            var st = TechniqueSolver.Find(s, 5);
            Assert.AreEqual(5, st.Technique);
            Assert.AreEqual(new[] { 19 }, st.Eliminated);
            Assert.AreEqual(new[] { 13, 14, 3, 4 }, st.Units, "regions D,E then rows 3,4");
        }

        [Test]
        public void T6_ShortContradiction_FiresWhereT1toT5AreStuck()
        {
            var l = NeedsT6();
            var s = TechniqueSolver.SolveLogically(l.Grid, false).State;
            for (var t = 1; t <= 5; t++) Assert.IsNull(TechniqueSolver.Find(s, t), $"T{t}");
            var st = TechniqueSolver.NextStep(s, true);
            Assert.AreEqual(6, st.Technique);
            // Cat at 2 → A keeps only 5 → T2 cat 5 → C keeps only 13 → cat 13 → E keeps only 21 → cat 21 → D has nothing.
            Assert.AreEqual(new[] { 2 }, st.Eliminated);
            CollectionAssert.DoesNotContain(l.solution, st.Eliminated[0]);
            Assert.IsEmpty(st.Placed);
            Assert.AreEqual(1, st.Units.Count, "the unit the hypothetical cat breaks");
            Assert.AreEqual(st.Eliminated[0], st.Highlight[0]);
        }

        // ---- Think banner ----

        [Test]
        public void ThinkReason_NamesItsUnits()
        {
            string Text(string key) => key == "unit_sep" ? "+" : key.StartsWith("unit_") ? key + "({0})" : key;
            var g = PuzzleTests.L5().Grid;
            var t1 = TechniqueSolver.NextStep(L5(cats: new[] { 0 }), true);
            Assert.AreEqual(new object[] { "unit_region(color_c0)" }, Hints.Reason(t1, g, Text, "color_c").args, "T1: the cat's region (A)");
            var t3 = TechniqueSolver.NextStep(L5(empties: new[] { 7, 8, 12 }), true);
            var (key, args) = Hints.Reason(t3, g, Text, "color_n");
            Assert.AreEqual("think_T3", key);
            Assert.AreEqual(new object[] { "unit_region(color_n1)", "unit_row(1)" }, args, "region B, then row 0 (1-based)");
            var t5 = TechniqueSolver.Find(L5(empties: new[] { 10, 21, 23, 24 }), 5);
            Assert.AreEqual(new object[] { "unit_regions(color_n3+color_n4)", "unit_rows(4+5)" }, Hints.Reason(t5, g, Text, "color_n").args);
        }

        [Test]
        public void ThinkReason_EveryTechnique_FormatsInKoEnJa()
        {
            // Every step of the fixture solves, plus L5's T5 (no fixture solve needs one).
            var steps = new[] { Logic6(), Logic7(), NeedsT6(), K2Logic(), K2NeedsT6() }
                .SelectMany(l => TechniqueSolver.SolveLogically(l.Grid, true).Steps.Select(st => (grid: l.Grid, st: st)))
                .Append((grid: PuzzleTests.L5().Grid, st: TechniqueSolver.Find(L5(empties: new[] { 10, 21, 23, 24 }), 5)))
                .ToList();
            CollectionAssert.IsSubsetOf(Enumerable.Range(1, 6), steps.Select(x => x.st.Technique), "every technique covered");

            var collection = LocalizationEditorSettings.GetStringTableCollection("UI");
            foreach (var code in new[] { "ko", "en", "ja" })
            {
                var table = (StringTable)collection.GetTable(code);
                string Text(string key)
                {
                    var entry = table.GetEntry(key);
                    Assert.IsNotNull(entry, $"{code}: {key} missing; run Nyangjari/Localization/Import CSV");
                    return entry.Value;
                }
                foreach (var palette in new[] { "color_n", "color_c" })
                {
                    Assert.AreEqual(11, Enumerable.Range(0, 11).Select(i => Text(palette + i)).Distinct().Count(), $"{code} {palette}: 11 distinct names");
                    foreach (var (grid, st) in steps)
                    {
                        var (key, args) = Hints.Reason(st, grid, Text, palette);
                        var pattern = Text(key);
                        var used = Regex.Matches(pattern, @"\{(\d+)\}").Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToList();
                        CollectionAssert.AreEquivalent(Enumerable.Range(0, args.Length), used, $"{code} {key}: every unit name shown, none missing");
                        StringAssert.DoesNotContain("{", string.Format(pattern, args), $"{code} {key}");
                    }
                }
            }
        }

        // ---- Logic solve ----

        [Test]
        public void SolveLogically_Fixtures_NoGuess()
        {
            foreach (var (l, tech) in new[] { (Logic6(), "T1:4|T2:6|T3:4|T4:3"), (Logic7(), "T1:5|T2:7|T3:5|T4:1") })
            {
                var r = TechniqueSolver.SolveLogically(l.Grid, false);
                AssertSolvedSoundly(l, r);
                Assert.AreEqual(0, r.Counts[6]);
                Assert.AreEqual(tech, r.Tech, l.id);
            }
        }

        [Test]
        public void SolveLogically_AllowT6False_StopsWhereT6Needed()
        {
            var l = NeedsT6();
            var stuck = TechniqueSolver.SolveLogically(l.Grid, false);
            Assert.IsFalse(stuck.Solved);
            Assert.IsFalse(stuck.State.Broken, "stuck, not contradictory");
            Assert.AreEqual(15, stuck.State.Unknowns);
            Assert.AreEqual(0, stuck.Counts[6]);
            foreach (var c in stuck.State.Cats) CollectionAssert.Contains(l.solution, c);

            var r = TechniqueSolver.SolveLogically(l.Grid, true);
            AssertSolvedSoundly(l, r);
            Assert.Greater(r.Counts[6], 0);
        }

        [Test]
        public void K2_Fixture_Solves()
        {
            foreach (var l in new[] { K2Logic(), K2NeedsT6() })
            {
                Assert.IsTrue(Rules.IsValidSolution(l.Grid, l.solution), l.id);
                Assert.AreEqual(1, Uniqueness.Count(l.Grid), l.id);
                AssertSolvedSoundly(l, TechniqueSolver.SolveLogically(l.Grid, true));
            }
            Assert.IsTrue(TechniqueSolver.SolveLogically(K2Logic().Grid, false).Solved, "T1–T5 suffice");
            Assert.IsFalse(TechniqueSolver.SolveLogically(K2NeedsT6().Grid, false).Solved, "needs T6");
        }

        // ---- Uniqueness ----

        [Test]
        public void Uniqueness_Unique_Returns1()
        {
            foreach (var l in new[] { NeedsT6(), Logic6(), Logic7() })
            {
                Assert.AreEqual(1, BruteK1(l), "oracle " + l.id);
                Assert.AreEqual(1, Uniqueness.Count(l.Grid), l.id);
                Assert.AreEqual(1, Uniqueness.Count(l.Grid, 100), l.id);
            }
        }

        [Test]
        public void Uniqueness_Ambiguous_Returns2()
        {
            var l5 = PuzzleTests.L5();
            Assert.AreEqual(9, BruteK1(l5), "oracle");
            Assert.AreEqual(2, Uniqueness.Count(l5.Grid));
            Assert.AreEqual(9, Uniqueness.Count(l5.Grid, 100));
            var rows = new Level { size = 5, k = 1, regions = "AAAAABBBBBCCCCCDDDDDEEEEE", solution = new int[0] };
            Assert.AreEqual(14, BruteK1(rows));
            Assert.AreEqual(14, Uniqueness.Count(rows.Grid, 100));
        }

        // Independent oracle: every column permutation checked with Rules (k=1, n ≤ 7).
        static int BruteK1(Level l)
        {
            int n = l.size, count = 0;
            var cols = new int[n];
            void Go(int r, int used)
            {
                if (r == n)
                {
                    if (Rules.IsValidSolution(l.Grid, Enumerable.Range(0, n).Select(i => i * n + cols[i]).ToArray())) count++;
                    return;
                }
                for (var c = 0; c < n; c++)
                    if ((used & 1 << c) == 0)
                    {
                        cols[r] = c;
                        Go(r + 1, used | 1 << c);
                    }
            }
            Go(0, 0);
            return count;
        }
    }
}
