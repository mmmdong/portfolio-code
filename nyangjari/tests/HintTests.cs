using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Nyangjari.Core;

namespace Nyangjari.Tests
{
    public class HintTests
    {
        // ---- Property harness (plan C2-h). The full set (50 per size, 10 for n ≥ 10) is HintSlowTests in Nyangjari.Tests.Reports. ----

        const int QuickSmall = 5, QuickLarge = 1, StatesPerLevel = 6;

        // Generated levels shared by every run in this domain: n ≥ 10 attempts cost seconds.
        static readonly Dictionary<(int n, int k, int i), Level> levels = new Dictionary<(int n, int k, int i), Level>();

        static Level Gen(int n, int k, int i) =>
            levels.TryGetValue((n, k, i), out var l) ? l : levels[(n, k, i)] = GeneratorTests.Gen(n, k, i, k == 2);

        /// <summary>Runs <paramref name="check"/> on random partial player states of perSmall levels per size 5..9 (k=1)
        /// and perLarge each of 10×10, 11×11 and 10×10 k=2.</summary>
        public static void ForEachState(int perSmall, int perLarge, Action<Level, Board> check)
        {
            var sets = Enumerable.Range(5, 5).Select(n => (n, k: 1, count: perSmall))
                .Concat(new[] { (n: 10, k: 1, count: perLarge), (n: 11, k: 1, count: perLarge), (n: 10, k: 2, count: perLarge) });
            foreach (var (n, k, count) in sets)
            for (var i = 0; i < count; i++)
            {
                var l = Gen(n, k, i);
                var rng = new Random(n * 1000 + k * 100 + i);
                for (var s = 0; s < StatesPerLevel; s++) check(l, RandomState(l, rng));
            }
        }

        // Random subset of the solution cats (DoubleTap), sometimes a red X, then correct X's and wrong X's on solution cells (Tap).
        static Board RandomState(Level l, Random rng)
        {
            var b = new Board(l);
            double pCat = rng.NextDouble(), pX = rng.NextDouble() * 0.6, pWrongX = rng.NextDouble() * 0.4;
            foreach (var c in l.solution)
                if (rng.NextDouble() < pCat) b.DoubleTap(c);
            var free = Enumerable.Range(0, l.Grid.Cells).Where(c => b.Marks[c] == Mark.Empty && !l.solution.Contains(c)).ToList();
            if (free.Count > 0 && rng.Next(3) == 0) b.DoubleTap(free[rng.Next(free.Count)]);
            for (var c = 0; c < l.Grid.Cells; c++)
                if (b.Marks[c] == Mark.Empty && rng.NextDouble() < (l.solution.Contains(c) ? pWrongX : pX)) b.Tap(c);
            return b;
        }

        static string Describe(Level l, Board b) => $"{l.size}x{l.size} k={l.k} {l.regions} marks {string.Concat(b.Marks.Select(m => (int)m))}";

        public static void RawNeverMarksSolution(Level l, Board b)
        {
            var raw = Hints.XHintRaw(b, true);
            var why = Describe(l, b);
            CollectionAssert.IsEmpty(raw.Intersect(l.solution), why);
            Assert.IsTrue(raw.All(c => b.Marks[c] == Mark.Empty), why);
        }

        public static void StepsNeverEliminateSolution(Level l, Board b)
        {
            var s = Hints.State(b);
            var why = Describe(l, b);
            for (Step st; (st = TechniqueSolver.NextStep(s, true)) != null; s.Apply(st))
            {
                CollectionAssert.IsEmpty(st.Eliminated.Intersect(l.solution), $"T{st.Technique} eliminated a solution cell: {why}");
                CollectionAssert.IsSubsetOf(st.Placed, l.solution, $"T{st.Technique} placed a wrong cat: {why}");
            }
            Assert.IsFalse(s.Broken, why);
        }

        [Test]
        public void XHintRaw_NeverMarksSolutionCell() => ForEachState(QuickSmall, QuickLarge, RawNeverMarksSolution);

        [Test]
        public void Steps_NeverEliminateSolutionCell() => ForEachState(QuickSmall, QuickLarge, StepsNeverEliminateSolution);

        // ---- Fixtures on PuzzleTests.L5 (solution 0, 7, 14, 16, 23) ----
        //   r0:  0A  1A  2B  3B  4B
        //   r1:  5A  6A  7B  8B  9C
        //   r2: 10D 11A 12B 13C 14C
        //   r3: 15D 16D 17E 18E 19C
        //   r4: 20D 21E 22E 23E 24E

        // Cat 16 blocks its neighbours, row 3, column 1 and region D.
        static readonly int[] BlockedBy16 = { 1, 6, 10, 11, 12, 15, 17, 18, 19, 20, 21, 22 };

        [Test]
        public void XHint_IncludesCellsBlockedByCats()
        {
            var b = new Board(PuzzleTests.L5());
            b.Tap(1); // the player's own X: not repeated
            b.Tap(7); // wrong X on a solution cell: ignored
            b.DoubleTap(16);
            var raw = Hints.XHintRaw(b, false);
            CollectionAssert.IsSupersetOf(raw, BlockedBy16.Except(new[] { 1 }));
            CollectionAssert.DoesNotContain(raw, 1);
            CollectionAssert.DoesNotContain(raw, 7);
            Assert.AreEqual(raw, Hints.XHint(b, false, out var dropped));
            Assert.IsFalse(dropped);
        }

        [Test]
        public void XHint_AddsNewCellWhenAvailable()
        {
            // AutoX already marked every cell cat 16 blocks. Row 2's candidates (13, 14) are all region C, so 9 is empty (T3).
            var b = new Board(PuzzleTests.L5()) { AutoX = true };
            b.DoubleTap(16);
            CollectionAssert.IsSubsetOf(BlockedBy16, Enumerable.Range(0, 25).Where(c => b.Marks[c] == Mark.X));
            Assert.AreEqual(new[] { 9 }, Hints.XHint(b, false, out var dropped));
            Assert.IsFalse(dropped);

            // Without AutoX the hint is the blocked cells plus the same new cell.
            var plain = new Board(PuzzleTests.L5());
            plain.DoubleTap(16);
            Assert.AreEqual(BlockedBy16.Append(9).OrderBy(c => c), Hints.XHintRaw(plain, false));

            // The App applies it as one undo batch.
            b.DragX(Hints.XHint(b, false, out _));
            Assert.AreEqual(Mark.X, b.Marks[9]);
            Assert.AreEqual(2, b.UndoCount, "auto-X batch + hint batch");
        }

        [Test]
        public void CatHint_RevealsUnplacedSolutionCat()
        {
            var b = new Board(PuzzleTests.L5());
            Assert.AreEqual(0, Hints.CatHint(b));
            b.DoubleTap(Hints.CatHint(b));
            Assert.AreEqual(Mark.Cat, b.Marks[0]);
            Assert.AreEqual(7, Hints.CatHint(b));

            b.Tap(7); // a wrong X doesn't count as placed, and the cat replaces it
            b.Tap(3);
            Assert.AreEqual(7, Hints.CatHint(b));
            b.DoubleTap(Hints.CatHint(b));
            Assert.AreEqual(Mark.Cat, b.Marks[7]);
            Assert.AreEqual(0, b.Mistakes);

            while (Hints.CatHint(b) >= 0) b.DoubleTap(Hints.CatHint(b));
            Assert.AreEqual(BoardStatus.Solved, b.Status);
            Assert.AreEqual(-1, Hints.CatHint(b));
        }

        [Test]
        public void Think_ReturnsStepWithReasonAndHighlight()
        {
            var b = new Board(PuzzleTests.L5());
            b.DoubleTap(0);
            var st = Hints.Think(b, false);
            Assert.AreEqual(1, st.Technique);
            Assert.AreEqual("think_T1", st.ReasonKey);
            Assert.AreEqual(new[] { 0 }, st.Highlight, "the blocking cat");
            Assert.AreEqual(new[] { 1, 2, 3, 4, 5, 6, 10, 11, 15, 20 }, st.Eliminated);
            Assert.IsEmpty(st.Placed);

            var auto = new Board(PuzzleTests.L5()) { AutoX = true };
            auto.DoubleTap(16);
            st = Hints.Think(auto, false);
            Assert.AreEqual(3, st.Technique);
            Assert.AreEqual("think_T3", st.ReasonKey);
            Assert.AreEqual(new[] { 10, 11, 12, 13, 14 }, st.Highlight, "row 2, confined to region C");
            Assert.AreEqual(new[] { 9 }, st.Eliminated);
        }

        [Test]
        public void Think_IgnoresWrongPlayerX()
        {
            // Region D = 10, 15, 16, 20 (cat 16). With 10 and 15 crossed the next step is T4 on 21.
            var b = new Board(PuzzleTests.L5());
            b.Tap(10);
            b.Tap(15);
            var expected = Hints.Think(b, false);
            Assert.AreEqual(4, expected.Technique);
            Assert.AreEqual(new[] { 21 }, expected.Eliminated);

            b.Tap(16); // wrong: if it counted, region D's last candidate would be 20 (a wrong cat)
            Assert.AreEqual(new[] { 20 }, TechniqueSolver.NextStep(new SolverState(b.Grid, null, new[] { 10, 15, 16 }), false).Placed);
            var st = Hints.Think(b, false);
            Assert.AreEqual(expected.Technique, st.Technique);
            Assert.AreEqual(expected.Eliminated, st.Eliminated);
            Assert.AreEqual(expected.Placed, st.Placed);
            Assert.AreEqual(expected.Highlight, st.Highlight);
            Assert.AreEqual(expected.Units, st.Units);
        }
    }
}
