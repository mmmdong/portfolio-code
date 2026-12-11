using System.Linq;
using NUnit.Framework;
using Nyangjari.Core;

namespace Nyangjari.Tests
{
    public class PuzzleTests
    {
        // 5×5, k=1. Cats at (r,c) = (0,0) (1,2) (2,4) (3,1) (4,3), one per region A..E.
        internal static Level L5() => new Level
        {
            id = "t5", size = 5, k = 1,
            regions = "AABBB" + "AABBC" + "DABCC" + "DDEEC" + "DEEEE",
            solution = new[] { 0, 7, 14, 16, 23 },
        };

        // 8×8, k=2. Row 4 holds both cats of region E (32, 34).
        internal static Level L8K2() => new Level
        {
            id = "t8k2", size = 8, k = 2,
            regions = "AAABBBBC" + "AADDBBCC" + "EADDDDCC" + "EEEDDDFC" + "EEEDDFFC" + "GGEEFFFF" + "GGGEHHHF" + "GGHHHHHH",
            solution = new[] { 1, 3, 13, 15, 17, 19, 29, 31, 32, 34, 44, 46, 48, 50, 60, 62 },
        };

        // 4×4, k=1, region = row: isolates the column and adjacency rules.
        static Grid RowRegions4() => new Grid(4, 1, new[] { 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3 });

        static int[] Cats(Board b) => Enumerable.Range(0, b.Marks.Count).Where(c => b.Marks[c] == Mark.Cat).ToArray();

        // ---- Rules ----

        [Test]
        public void Rules_FixtureK1_IsValid()
        {
            var l = L5();
            Assert.IsTrue(Rules.IsValidSolution(l.Grid, l.solution));
        }

        [Test]
        public void Rules_FixtureK2_IsValid()
        {
            var l = L8K2();
            Assert.IsTrue(Rules.IsValidSolution(l.Grid, l.solution));
        }

        [Test]
        public void Rules_DiagonalTouch_Invalid()
        {
            var g = RowRegions4();
            Assert.IsTrue(Rules.IsValidSolution(g, new[] { 1, 7, 8, 14 }), "cols 1,3,0,2: nothing touches");
            Assert.IsFalse(Rules.IsValidSolution(g, new[] { 1, 4, 10, 15 }), "cols 1,0,2,3: rows/cols/regions fine, (0,1)-(1,0) touch");
        }

        [Test]
        public void Rules_TwoCatsInRegion_Invalid()
        {
            // cols 1,3,0,2,4: rows, columns and adjacency fine, but region E twice and C empty.
            Assert.IsFalse(Rules.IsValidSolution(L5().Grid, new[] { 1, 8, 10, 17, 24 }));
        }

        [Test]
        public void Rules_MissingOrDuplicateCat_Invalid()
        {
            var l = L5();
            Assert.IsFalse(Rules.IsValidSolution(l.Grid, l.solution.Take(4).ToArray()));
            var k2 = L8K2();
            Assert.IsFalse(Rules.IsValidSolution(k2.Grid, k2.solution.Take(15).Append(1).ToArray()));
        }

        [Test]
        public void Rules_GridHelpers_UnitsAndNeighbours()
        {
            var g = L5().Grid;
            Assert.AreEqual(25, g.Cells);
            Assert.AreEqual(15, g.Units.Length);
            Assert.AreEqual(4, g.Region[24]);
            Assert.AreEqual(new[] { 1, 5 + 2, 10 + 1 }, g.UnitsOf(7).ToArray(), "row 1, col 2, region B");
            Assert.AreEqual(3, g.Neighbours(0).Count());
            Assert.AreEqual(5, g.Neighbours(2).Count());
            Assert.AreEqual(new[] { 6, 7, 8, 11, 13, 16, 17, 18 }, g.Neighbours(12).OrderBy(c => c).ToArray());
            Assert.IsTrue(g.Touching(0, 6));
            Assert.IsFalse(g.Touching(0, 2));
            Assert.IsFalse(g.Touching(4, 5), "row wrap is not adjacency");
        }

        // ---- Board ----

        [Test]
        public void Tap_TogglesX_NoHeartLoss()
        {
            var b = new Board(L5());
            var r = b.Tap(1);
            Assert.AreEqual(Mark.X, b.Marks[1]);
            CollectionAssert.AreEqual(new[] { 1 }, r.Changed);
            Assert.IsFalse(r.HeartLost);
            b.Tap(0); // X on a solution cell is free too
            Assert.AreEqual(Mark.X, b.Marks[0]);
            b.Tap(1);
            Assert.AreEqual(Mark.Empty, b.Marks[1]);
            Assert.AreEqual(3, b.Hearts);
            Assert.AreEqual(0, b.Mistakes);
        }

        [Test]
        public void Tap_OnCatOrWrongX_DoesNothing()
        {
            var b = new Board(L5());
            b.DoubleTap(0);
            b.DoubleTap(1);
            Assert.IsEmpty(b.Tap(0).Changed);
            Assert.IsEmpty(b.Tap(1).Changed);
            Assert.AreEqual(Mark.Cat, b.Marks[0]);
            Assert.AreEqual(Mark.WrongX, b.Marks[1]);
            Assert.AreEqual(0, b.UndoCount);
        }

        [Test]
        public void DoubleTap_PlacesCat_RevertsFirstTapX()
        {
            var b = new Board(L5());
            b.Tap(0);
            Assert.AreEqual(Mark.X, b.Marks[0]);
            var r = b.DoubleTap(0);
            Assert.AreEqual(Mark.Cat, b.Marks[0]);
            CollectionAssert.AreEqual(new[] { 0 }, r.Changed);
            Assert.IsFalse(r.HeartLost);
            Assert.AreEqual(3, b.Hearts);
        }

        [Test]
        public void DoubleTap_LeavesNoUndoEntryForRevertedX()
        {
            var b = new Board(L5());
            b.Tap(1);
            b.Tap(0);
            Assert.AreEqual(2, b.UndoCount);
            b.DoubleTap(0);
            Assert.AreEqual(1, b.UndoCount, "the X reverted by the double tap is gone from the undo stack");
            b.Undo();
            Assert.AreEqual(Mark.Empty, b.Marks[1]);
            Assert.AreEqual(Mark.Cat, b.Marks[0]);
            Assert.AreEqual(0, b.UndoCount);
        }

        [Test]
        public void WrongCat_BecomesRedX_LosesHeart()
        {
            var b = new Board(L5());
            b.Tap(1);
            var r = b.DoubleTap(1);
            Assert.AreEqual(Mark.WrongX, b.Marks[1]);
            Assert.IsTrue(r.HeartLost);
            Assert.IsFalse(r.Failed);
            Assert.AreEqual(2, b.Hearts);
            Assert.AreEqual(1, b.Mistakes);
            b.Undo();
            Assert.AreEqual(Mark.WrongX, b.Marks[1], "mistakes are not undoable");
            Assert.IsEmpty(b.DoubleTap(1).Changed, "red X is persistent");
            Assert.AreEqual(2, b.Hearts);
        }

        [Test]
        public void HeartsZero_StatusFailed()
        {
            var b = new Board(L5());
            Assert.IsFalse(b.DoubleTap(1).Failed);
            Assert.IsFalse(b.DoubleTap(2).Failed);
            var r = b.DoubleTap(3);
            Assert.IsTrue(r.Failed);
            Assert.AreEqual(0, b.Hearts);
            Assert.AreEqual(3, b.Mistakes);
            Assert.AreEqual(BoardStatus.Failed, b.Status);
            Assert.IsEmpty(b.Tap(4).Changed, "input is ignored once failed");
            Assert.IsEmpty(b.DoubleTap(0).Changed);
        }

        [Test]
        public void Revive_AfterFail_OneHeartPlaying_KeepsMarks()
        {
            var b = new Board(L5());
            b.Revive();
            Assert.AreEqual(3, b.Hearts, "no-op while playing");
            b.DoubleTap(1); b.DoubleTap(2); b.DoubleTap(3);
            b.Revive();
            Assert.AreEqual(1, b.Hearts);
            Assert.AreEqual(BoardStatus.Playing, b.Status);
            Assert.AreEqual(3, b.Mistakes);
            Assert.AreEqual(Mark.WrongX, b.Marks[2]);
            b.Tap(4);
            Assert.AreEqual(Mark.X, b.Marks[4], "input works again");
        }

        [Test]
        public void Restart_ResetsMarksHeartsMistakesUndo()
        {
            var b = new Board(L5()) { AutoX = true };
            b.Tap(4);
            b.DoubleTap(0);
            b.DoubleTap(1); b.DoubleTap(2); b.DoubleTap(3);
            b.Restart();
            Assert.IsTrue(b.Marks.All(m => m == Mark.Empty));
            Assert.AreEqual(3, b.Hearts);
            Assert.AreEqual(0, b.Mistakes);
            Assert.AreEqual(BoardStatus.Playing, b.Status);
            Assert.AreEqual(0, b.UndoCount);
            Assert.IsTrue(b.AutoX, "option survives restart");
        }

        [Test]
        public void Drag_MarksOnlyEmpty()
        {
            var b = new Board(L5());
            b.Tap(1);
            b.DoubleTap(0);
            b.DoubleTap(2);
            var before = b.UndoCount;
            var r = b.DragX(new[] { 0, 1, 2, 3, 4, 3 });
            CollectionAssert.AreEqual(new[] { 3, 4 }, r.Changed);
            Assert.AreEqual(Mark.Cat, b.Marks[0]);
            Assert.AreEqual(Mark.X, b.Marks[1]);
            Assert.AreEqual(Mark.WrongX, b.Marks[2]);
            Assert.AreEqual(before + 1, b.UndoCount, "one batch");
            b.Undo();
            Assert.AreEqual(Mark.Empty, b.Marks[3]);
            Assert.AreEqual(Mark.Empty, b.Marks[4]);
            Assert.AreEqual(Mark.X, b.Marks[1]);
        }

        [Test]
        public void AutoX_K1_MarksRowColRegionAndNeighbours()
        {
            var b = new Board(L5()) { AutoX = true };
            b.DoubleTap(7); // (1,2) region B
            var expected = new[] { 1, 2, 3, 4, 5, 6, 8, 9, 11, 12, 13, 17, 22 };
            for (var c = 0; c < 25; c++)
                Assert.AreEqual(c == 7 ? Mark.Cat : expected.Contains(c) ? Mark.X : Mark.Empty, b.Marks[c], $"cell {c}");
        }

        [Test]
        public void AutoX_K1_OffByDefault_AndOneUndoBatchKeepingCat()
        {
            var off = new Board(L5());
            off.DoubleTap(7);
            Assert.AreEqual(1, off.Marks.Count(m => m != Mark.Empty));

            var b = new Board(L5()) { AutoX = true };
            b.Tap(18);
            b.DoubleTap(1); // wrong cat: no auto-X
            Assert.AreEqual(2, b.Marks.Count(m => m != Mark.Empty));
            b.DoubleTap(7);
            Assert.AreEqual(Mark.X, b.Marks[18], "existing X untouched");
            Assert.AreEqual(Mark.WrongX, b.Marks[1], "red X not overwritten");
            Assert.AreEqual(2, b.UndoCount, "tap 18 + one auto-X batch");
            b.Undo();
            Assert.AreEqual(Mark.Cat, b.Marks[7]);
            Assert.AreEqual(Mark.Empty, b.Marks[9]);
            Assert.AreEqual(Mark.X, b.Marks[18]);
            Assert.AreEqual(Mark.WrongX, b.Marks[1]);
        }

        [Test]
        public void AutoX_K2_UnitXdOnlyWhenItHasKCats()
        {
            var b = new Board(L8K2()) { AutoX = true };
            b.DoubleTap(1); // row 0, col 1, region A
            CollectionAssert.IsSubsetOf(new[] { 0, 2, 8, 9, 10 }, b.Marks.Select((m, c) => (m, c)).Where(t => t.m == Mark.X).Select(t => t.c).ToArray(), "neighbours always");
            Assert.AreEqual(Mark.Empty, b.Marks[5], "row 0 has 1 of 2 cats");
            Assert.AreEqual(Mark.Empty, b.Marks[41], "col 1 has 1 of 2 cats");

            b.DoubleTap(3);
            Assert.AreEqual(Mark.X, b.Marks[5], "row 0 full");
            Assert.AreEqual(Mark.X, b.Marks[7]);
            Assert.AreEqual(Mark.Empty, b.Marks[41]);

            b.DoubleTap(17);
            Assert.AreEqual(Mark.X, b.Marks[41], "col 1 full");

            b.DoubleTap(32); // row 4, region E
            Assert.AreEqual(Mark.Empty, b.Marks[51], "region E has 1 of 2 cats");
            b.DoubleTap(34);
            Assert.AreEqual(Mark.X, b.Marks[51], "region E full");
            Assert.AreEqual(Mark.X, b.Marks[39], "row 4 full");
            Assert.AreEqual(Mark.Empty, b.Marks[59], "col 3 still has 1 of 2 cats");
            Assert.AreEqual(3, b.Hearts);
        }

        [Test]
        public void Undo_RevertsLastXAction_NotMistakes()
        {
            var b = new Board(L5());
            b.Tap(1);
            b.DoubleTap(2);
            b.DragX(new[] { 5, 6 });
            Assert.AreEqual(2, b.UndoCount);

            CollectionAssert.AreEquivalent(new[] { 5, 6 }, b.Undo().Changed);
            Assert.AreEqual(Mark.X, b.Marks[1]);
            CollectionAssert.AreEqual(new[] { 1 }, b.Undo().Changed);
            Assert.IsEmpty(b.Undo().Changed, "nothing left; mistakes are not on the stack");
            Assert.AreEqual(Mark.WrongX, b.Marks[2]);
            Assert.AreEqual(2, b.Hearts);
            Assert.AreEqual(1, b.Mistakes);
        }

        [Test]
        public void Completed_UnitWithKCatsAndNoEmptyCell()
        {
            var b = new Board(L5());
            Assert.IsEmpty(b.DoubleTap(0).Completed, "row 0 still has empty cells");
            Assert.IsEmpty(b.DragX(new[] { 1, 2, 3 }).Completed);
            CollectionAssert.AreEqual(new[] { 0 }, b.Tap(4).Completed, "the last empty cell of row 0");
            b.Tap(4);
            Assert.IsEmpty(b.DoubleTap(4).Completed, "a wrong cat refilling row 0 celebrates nothing");
            Assert.AreEqual(Mark.WrongX, b.Marks[4]);
            Assert.IsEmpty(b.Undo().Completed);
            Assert.IsEmpty(b.DragX(new[] { 10, 11, 12, 13, 14 }).Completed, "row 2 all X but no cat");

            var auto = new Board(L5()) { AutoX = true };
            CollectionAssert.AreEquivalent(new[] { 1, 5 + 2, 10 + 1 }, auto.DoubleTap(7).Completed, "auto-X fills row 1, column 2 and region B");

            var k2 = new Board(L8K2()) { AutoX = true };
            Assert.IsEmpty(k2.DoubleTap(1).Completed, "row 0 has 1 of 2 cats");
            CollectionAssert.AreEqual(new[] { 0 }, k2.DoubleTap(3).Completed, "row 0: 2 cats, the rest X");
        }

        [Test]
        public void Conflict_NamesBrokenRuleAndClashingCats()
        {
            var g = L5().Grid;
            var marks = new Mark[25];
            marks[0] = marks[14] = Mark.Cat; // (0,0) region A, (2,4) region C
            foreach (var (cell, rule, cats) in new[]
            {
                (3, Rule.Line, new[] { 0 }),    // row 0
                (20, Rule.Line, new[] { 0 }),   // column 0
                (6, Rule.Region, new[] { 0 }),  // region A (lines before touch)
                (18, Rule.Touch, new[] { 14 }), // diagonal to (2,4)
                (21, Rule.None, new int[0]),    // breaks nothing, just not the solution
            })
            {
                var c = Rules.Conflict(g, marks, cell);
                Assert.AreEqual(rule, c.rule, $"cell {cell}");
                CollectionAssert.AreEqual(cats, c.cats, $"cell {cell}");
            }

            var g2 = L8K2().Grid;
            var m2 = new Mark[64];
            m2[1] = Mark.Cat;
            Assert.AreEqual(Rule.None, Rules.Conflict(g2, m2, 6).rule, "row 0 has 1 of 2 cats");
            m2[3] = Mark.Cat;
            var full = Rules.Conflict(g2, m2, 6);
            Assert.AreEqual(Rule.Line, full.rule);
            CollectionAssert.AreEqual(new[] { 1, 3 }, full.cats);
        }

        [Test]
        public void AllCatsPlaced_Solved()
        {
            var l = L5();
            var b = new Board(l);
            for (var i = 0; i < 4; i++)
                Assert.IsFalse(b.DoubleTap(l.solution[i]).Solved);
            var r = b.DoubleTap(l.solution[4]);
            Assert.IsTrue(r.Solved);
            Assert.AreEqual(BoardStatus.Solved, b.Status);
            Assert.IsTrue(Rules.IsValidSolution(l.Grid, Cats(b)));
            Assert.IsEmpty(b.Tap(1).Changed, "input is ignored once solved");

            var k2 = L8K2();
            var b2 = new Board(k2) { AutoX = true };
            foreach (var c in k2.solution) b2.DoubleTap(c);
            Assert.AreEqual(BoardStatus.Solved, b2.Status);
            Assert.AreEqual(16, Cats(b2).Length);
        }
    }
}
