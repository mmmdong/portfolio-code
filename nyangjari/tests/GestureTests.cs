using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Nyangjari.Core;

namespace Nyangjari.Tests
{
    public class GestureTests
    {
        const float Cell = 100f; // gesture coordinates: 100 px per cell on a 5×5 board

        static float X(int cell) => cell % 5 * Cell + Cell / 2;
        static float Y(int cell) => cell / 5 * Cell + Cell / 2;

        static List<string> Record(BoardGesture g)
        {
            var log = new List<string>();
            g.Tap += c => log.Add("Tap " + c);
            g.DoubleTap += c => log.Add("DoubleTap " + c);
            g.DragPreview += cs => log.Add("Preview " + string.Join(",", cs));
            g.DragCommit += cs => log.Add("Commit " + string.Join(",", cs));
            g.DragCancel += () => log.Add("Cancel");
            g.Zoom += (s, x, y) => log.Add($"Zoom {s:0.00} {x:0} {y:0}");
            return log;
        }

        static Board Wire(BoardGesture g)
        {
            var b = new Board(PuzzleTests.L5());
            g.Tap += c => b.Tap(c);
            g.DoubleTap += c => b.DoubleTap(c);
            g.DragCommit += cs => b.DragX(cs);
            return b;
        }

        static void TapAt(BoardGesture g, int cell, double t, int id = 0)
        {
            g.Down(id, X(cell), Y(cell), cell, t);
            g.Up(id, X(cell), Y(cell), cell, t + 0.05);
        }

        [Test]
        public void DoubleTap_SameCellWithinWindow()
        {
            var g = new BoardGesture();
            var log = Record(g);
            TapAt(g, 3, 0);
            g.Down(0, X(3) + 4, Y(3), 3, 0.2);
            g.Move(0, X(3) + 8, Y(3) - 3, 3, 0.22); // jitter inside the slop stays a tap
            g.Up(0, X(3) + 8, Y(3) - 3, 3, 0.25);
            CollectionAssert.AreEqual(new[] { "Tap 3", "DoubleTap 3" }, log);
            TapAt(g, 3, 0.4);
            Assert.AreEqual("Tap 3", log.Last(), "a third tap starts over");
        }

        [Test]
        public void DoubleTap_DifferentCells_IsTwoTaps()
        {
            var g = new BoardGesture();
            var log = Record(g);
            TapAt(g, 3, 0);
            TapAt(g, 4, 0.15);
            CollectionAssert.AreEqual(new[] { "Tap 3", "Tap 4" }, log);
        }

        [Test]
        public void DoubleTap_AfterWindow_IsTwoTaps()
        {
            var g = new BoardGesture();
            var log = Record(g);
            TapAt(g, 3, 0);
            TapAt(g, 3, 0.05 + g.DoubleTapWindow + 0.01);
            CollectionAssert.AreEqual(new[] { "Tap 3", "Tap 3" }, log);
        }

        [Test]
        public void DragThenRelease_NoToggle()
        {
            var g = new BoardGesture();
            var b = Wire(g);
            TapAt(g, 1, 0);
            var log = Record(g);
            g.Down(0, X(0), Y(0), 0, 1);
            g.Move(0, X(1), Y(1), 1, 1.05);
            g.Move(0, X(2), Y(2), 2, 1.1);
            g.Move(0, X(1), Y(1), 1, 1.15); // back over a visited cell
            g.Up(0, X(1), Y(1), 1, 1.2);
            CollectionAssert.AreEqual(new[] { "Preview 0,1", "Preview 0,1,2", "Commit 0,1,2" }, log);
            Assert.AreEqual(Mark.X, b.Marks[0]);
            Assert.AreEqual(Mark.X, b.Marks[1], "existing X is not toggled off by a drag");
            Assert.AreEqual(Mark.X, b.Marks[2]);
            Assert.AreEqual(2, b.UndoCount);

            log.Clear();
            g.Down(0, X(4), Y(4), 4, 2);
            g.Move(0, X(4) + 40, Y(4), 4, 2.05); // past the slop inside one cell
            g.Up(0, X(4) + 40, Y(4), 4, 2.1);
            CollectionAssert.AreEqual(new[] { "Preview 4", "Commit 4" }, log);
        }

        [Test]
        public void SecondPointer_CancelsDragBatch()
        {
            var g = new BoardGesture();
            var b = Wire(g);
            var log = Record(g);
            g.Down(0, X(0), Y(0), 0, 0);
            g.Move(0, X(1), Y(1), 1, 0.05);
            g.Down(1, X(10), Y(10), 10, 0.1);
            g.Up(1, X(10), Y(10), 10, 0.15);
            g.Up(0, X(1), Y(1), 1, 0.2);
            CollectionAssert.AreEqual(new[] { "Preview 0,1", "Cancel" }, log);
            Assert.IsTrue(b.Marks.All(m => m == Mark.Empty));
            Assert.AreEqual(0, b.UndoCount);
        }

        [Test]
        public void Pinch_ScalesAndClamps()
        {
            var g = new BoardGesture();
            var log = Record(g);
            var layout = new BoardLayout(11, 0, 0, 1000, 1, 400); // 90.9 px cell at 400 dpi = 36.4 pt
            g.Zoom += (s, x, y) => layout.Zoom(s);
            Assert.IsTrue(layout.ZoomEnabled);

            g.Down(0, 100, 100, 0, 0);
            g.Down(1, 200, 100, 1, 0.01);
            g.Move(1, 400, 100, 3, 0.05);
            Assert.AreEqual("Zoom 3.00 250 100", log.Last());
            Assert.AreEqual(layout.MaxScale, layout.Scale, 1e-5, "clamped at max");

            g.Move(1, 110, 100, 0, 0.1);
            Assert.AreEqual(1f, layout.Scale, 1e-5, "clamped at 1");

            g.Up(1, 110, 100, 0, 0.15);
            g.Up(0, 100, 100, 0, 0.2);
            Assert.IsTrue(log.All(e => e.StartsWith("Zoom")), "no tap or drag from a pinch");
        }

        [Test]
        public void DoubleTap_OnExistingX_PlacesCat()
        {
            var g = new BoardGesture();
            var b = Wire(g);
            var log = Record(g);
            TapAt(g, 0, 0);
            Assert.AreEqual(Mark.X, b.Marks[0]);
            TapAt(g, 0, 1);
            TapAt(g, 0, 1.2);
            CollectionAssert.AreEqual(new[] { "Tap 0", "Tap 0", "DoubleTap 0" }, log);
            Assert.AreEqual(Mark.Cat, b.Marks[0]);
            Assert.AreEqual(3, b.Hearts);
            b.Undo(); // pops the first X batch; must not remove the cat
            Assert.AreEqual(Mark.Cat, b.Marks[0]);
        }

        [Test]
        public void DoubleTap_OnCat_RemovesCat()
        {
            var g = new BoardGesture();
            var b = Wire(g);
            TapAt(g, 0, 0);
            TapAt(g, 0, 0.2);
            Assert.AreEqual(Mark.Cat, b.Marks[0]);
            TapAt(g, 0, 1);
            Assert.AreEqual(Mark.Cat, b.Marks[0], "single tap leaves the cat");
            TapAt(g, 0, 1.2);
            Assert.AreEqual(Mark.Empty, b.Marks[0]);
            Assert.AreEqual(3, b.Hearts);
            Assert.AreEqual(0, b.UndoCount);
        }

        [Test]
        public void FingerLeftAfterPinch_NoDrag()
        {
            var g = new BoardGesture();
            var b = Wire(g);
            var log = Record(g);
            g.Down(0, X(0), Y(0), 0, 0);
            g.Down(1, X(12), Y(12), 12, 0.01);
            g.Move(1, X(18), Y(18), 18, 0.05);
            g.Up(1, X(18), Y(18), 18, 0.1);
            g.Move(0, X(1), Y(1), 1, 0.15);
            g.Move(0, X(2), Y(2), 2, 0.2);
            g.Up(0, X(2), Y(2), 2, 0.25);
            Assert.IsTrue(log.All(e => e.StartsWith("Zoom")), string.Join(" | ", log));
            Assert.IsTrue(b.Marks.All(m => m == Mark.Empty));

            TapAt(g, 3, 1);
            Assert.AreEqual("Tap 3", log.Last(), "next gesture works normally");
        }

        [Test]
        public void Layout_CellAt_MapsCorners()
        {
            // Rect min corner (x, y) in a y-up space (Unity local rect); row 0 is the top row.
            var l = new BoardLayout(5, -250, -250, 500, 1, 320);
            Assert.AreEqual(0, l.CellAt(-249, 249));
            Assert.AreEqual(4, l.CellAt(249, 249));
            Assert.AreEqual(20, l.CellAt(-249, -249));
            Assert.AreEqual(24, l.CellAt(249, -249));
            Assert.AreEqual(12, l.CellAt(0, 0));
            Assert.AreEqual(-1, l.CellAt(-251, 0));
            Assert.AreEqual(-1, l.CellAt(0, 251));
            Assert.AreEqual(-1, l.CellAt(250, 0));
        }

        [Test]
        public void Layout_ZoomEnabled_When9OrUnder44pt()
        {
            Assert.IsTrue(new BoardLayout(9, 0, 0, 900, 1, 160).ZoomEnabled, "n >= 9 even with 100 pt cells");
            Assert.IsFalse(new BoardLayout(8, 0, 0, 800, 1, 160).ZoomEnabled, "100 pt cells");
            Assert.IsTrue(new BoardLayout(5, 0, 0, 500, 1, 480).ZoomEnabled, "33 pt cells");
            Assert.IsTrue(new BoardLayout(5, 0, 0, 500, 0.4f, 160).ZoomEnabled, "100 units × 0.4 px/unit = 40 pt");
            Assert.IsFalse(new BoardLayout(5, 0, 0, 500, 1, 0).ZoomEnabled, "dpi 0 -> 320: 50 pt");
            Assert.IsTrue(new BoardLayout(5, 0, 0, 400, 1, 0).ZoomEnabled, "dpi 0 -> 320: 40 pt");
            var off = new BoardLayout(5, 0, 0, 500, 1, 160);
            Assert.AreEqual(1f, off.Zoom(3f), "no zoom when disabled");
        }

        [Test]
        public void Layout_MaxZoom_Gives44pt()
        {
            var l = new BoardLayout(11, 0, 0, 1000, 1, 400);
            Assert.Less(l.CellPt, 44f);
            l.Zoom(10f);
            Assert.AreEqual(44f, l.CellPt * l.Scale, 1e-3);
            l.Zoom(0.01f);
            Assert.AreEqual(1f, l.Scale);
        }
    }
}
