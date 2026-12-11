using System;
using System.Collections.Generic;

namespace Nyangjari.Core
{
    /// <summary>
    /// Classifies raw pointer events into board gestures. Pure: time comes in with each event.
    /// Tap fires on release and is instant; a second tap on the same cell whose Down is within
    /// <see cref="DoubleTapWindow"/> of the first tap's Up fires DoubleTap instead (the board reverts the first X).
    /// Moving past <see cref="Slop"/> or into another cell turns the press into a drag (never a tap).
    /// A second pointer cancels the drag and starts a pinch; a finger left down after a pinch is ignored until lifted.
    /// <c>cell</c> is -1 outside the board. Lists passed to DragPreview/DragCommit are only valid during the callback.
    /// </summary>
    public sealed class BoardGesture
    {
        enum Mode { Idle, Press, Drag, Pinch, Dead }

        const int None = int.MinValue; // pointerId -1 is a real id (uGUI mouse)

        public double DoubleTapWindow = 0.30;
        public float Slop = 20f; // same units as x/y (screen px); the view may scale it by dpi

        public event Action<int> Tap, DoubleTap;
        public event Action<IReadOnlyList<int>> DragPreview, DragCommit;
        public event Action DragCancel;
        /// <summary>(scale factor since the previous Zoom, focal x, focal y).</summary>
        public event Action<float, float, float> Zoom;

        Mode mode;
        int p0 = None, p1 = None;
        float x0, y0, x1, y1, startX, startY, pinchDist;
        int startCell, lastTapCell = -1;
        double downTime, lastTapTime;
        readonly List<int> drag = new List<int>();

        public void Down(int pointerId, float x, float y, int cell, double time)
        {
            if (p0 == None)
            {
                p0 = pointerId;
                x0 = startX = x;
                y0 = startY = y;
                startCell = cell;
                downTime = time;
                mode = Mode.Press;
                return;
            }
            if (p1 != None || pointerId == p0) return; // third finger ignored
            if (mode == Mode.Drag) DragCancel?.Invoke();
            p1 = pointerId;
            x1 = x;
            y1 = y;
            pinchDist = PinchDist();
            lastTapCell = -1;
            mode = Mode.Pinch;
        }

        public void Move(int pointerId, float x, float y, int cell, double time)
        {
            if (mode == Mode.Pinch)
            {
                if (pointerId == p0) { x0 = x; y0 = y; }
                else if (pointerId == p1) { x1 = x; y1 = y; }
                else return;
                var d = PinchDist();
                if (pinchDist > 0f && d > 0f) Zoom?.Invoke(d / pinchDist, (x0 + x1) / 2f, (y0 + y1) / 2f);
                pinchDist = d;
                return;
            }
            if (pointerId != p0) return;
            x0 = x;
            y0 = y;
            if (mode == Mode.Press && ((cell >= 0 && cell != startCell) || Hypot(x - startX, y - startY) > Slop))
            {
                mode = Mode.Drag;
                lastTapCell = -1;
                drag.Clear();
                if (startCell >= 0) drag.Add(startCell);
                if (cell >= 0 && !drag.Contains(cell)) drag.Add(cell);
                if (drag.Count > 0) DragPreview?.Invoke(drag);
            }
            else if (mode == Mode.Drag && cell >= 0 && !drag.Contains(cell))
            {
                drag.Add(cell);
                DragPreview?.Invoke(drag);
            }
        }

        public void Up(int pointerId, float x, float y, int cell, double time)
        {
            if (mode == Mode.Pinch)
            {
                if (pointerId == p0) { p0 = p1; x0 = x1; y0 = y1; }
                else if (pointerId != p1) return;
                p1 = None;
                mode = Mode.Dead;
                return;
            }
            if (pointerId != p0) return;
            var m = mode;
            p0 = None;
            mode = Mode.Idle;
            if (m == Mode.Drag)
            {
                if (drag.Count > 0) DragCommit?.Invoke(drag);
            }
            else if (m == Mode.Press && startCell >= 0)
            {
                if (startCell == lastTapCell && downTime - lastTapTime <= DoubleTapWindow)
                {
                    lastTapCell = -1;
                    DoubleTap?.Invoke(startCell);
                }
                else
                {
                    lastTapCell = startCell;
                    lastTapTime = time;
                    Tap?.Invoke(startCell);
                }
            }
        }

        float PinchDist() => Hypot(x1 - x0, y1 - y0);
        static float Hypot(float dx, float dy) => (float)Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// Maps points to cells for a square n×n board rect given by its min corner (x, y) in a y-up space
    /// (Unity local rect, unscaled); row 0 is the top row. Zoom (AC-C4): enabled when n ≥ 9 or a cell is under 44 pt;
    /// max zoom makes a cell 44 pt.
    /// </summary>
    public sealed class BoardLayout
    {
        public const float TouchPt = 44f;

        public readonly int N;
        public readonly float X, Y, Size, PxPerUnit, Dpi;

        public BoardLayout(int n, float x, float y, float size, float pxPerUnit, float dpi)
        {
            N = n;
            X = x;
            Y = y;
            Size = size;
            PxPerUnit = pxPerUnit;
            Dpi = dpi;
        }

        public float CellSize => Size / N;
        /// <summary>Cell size in points (1 pt = 1/160 in) at scale 1. dpi 0 (unknown) counts as 320.</summary>
        public float CellPt => CellSize * PxPerUnit * 160f / (Dpi > 0f ? Dpi : 320f);
        public bool ZoomEnabled => N >= 9 || CellPt < TouchPt;
        public float MaxScale => ZoomEnabled ? Math.Max(1f, TouchPt / CellPt) : 1f;
        public float Scale { get; private set; } = 1f;

        /// <summary>Multiplies the scale by a pinch factor, clamped to [1, MaxScale]. Returns the new scale.</summary>
        public float Zoom(float factor) => Scale = Math.Clamp(Scale * factor, 1f, MaxScale);

        /// <summary>Cell under a point in the rect's (unscaled) space, or -1 outside.</summary>
        public int CellAt(float x, float y)
        {
            int c = (int)Math.Floor((x - X) / CellSize), r = (int)Math.Floor((Y + Size - y) / CellSize);
            return c >= 0 && c < N && r >= 0 && r < N ? r * N + c : -1;
        }
    }
}
